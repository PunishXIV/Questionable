using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game;
using Questionable.Controller.Steps.Shared;

namespace Questionable.Controller.Steps.Interactions;

internal static class UseItem
{
    internal sealed class Factory(Configuration configuration) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType is EInteractionType.SinglePlayerDuty or EInteractionType.CompleteQuest)
            {
                if (step.ItemId == null || Say.IsPreventedTurnIn(step, configuration))
                    return [];
            }
            else if (step.InteractionType != EInteractionType.UseItem)
                return [];
            if (!step.ItemId.HasValue)
                throw new ArgumentException($"{nameof(step.ItemId)} is missing", nameof(step));

            MountStep.UnmountTask unmount = new();
            if (step.GroundTarget == true)
            {
                ITask task;
                if (step.DataId != null)
                {
                    task = new UseOnGround(quest.Id, step.DataId.Value, step.ItemId.Value,
                        step.CompletionQuestVariablesFlags);
                }
                else
                {
                    if (!step.Position.HasValue)
                        throw new ArgumentException($"{nameof(step.Position)} is missing", nameof(step));

                    task = new UseOnPosition(quest.Id, step.Position.Value, step.ItemId.Value,
                        step.CompletionQuestVariablesFlags);
                }

                return [unmount, new WaitAtEnd.WaitDelay(), task];
            }
            else if (step.DataId != null)
            {
                UseOnObject task = new(quest.Id, step.DataId.Value, step.ItemId.Value,
                    step.CompletionQuestVariablesFlags);
                return [unmount, task];
            }
            else
            {
                UseOnSelf task = new(quest.Id, step.ItemId.Value, step.CompletionQuestVariablesFlags);
                return [unmount, task];
            }
        }

    }

    // The game can still refuse an item up to 2 s after its use.
    internal static TimeSpan UseTime(int castSeconds) => TimeSpan.FromSeconds(Math.Max(castSeconds, 2) + 1);

    internal static bool IsUsedUp(bool sameTask, int countBefore, int count) => sameTask && count < countBefore;

    internal interface IUseTask : ITask
    {
        ElementId? QuestId { get; }
        uint ItemId { get; }
        IList<QuestWorkValue?> CompletionFlags { get; }
        bool StartingCombat { get; }
    }

    internal abstract class ExecutorBase<T>
    (
        ICondition condition,
        ILogger logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        TaskToastClassifier toastClassifier) : TaskExecutor<T>, IToastAware
    where T : class, IUseTask
    {
        private const int MaxRefusals = 3;
        private static readonly TimeSpan RefusalWindow = TimeSpan.FromSeconds(2);

        private static T? _lastTask;
        private static int _lastCount;

        private DateTime _continueAt;
        private bool _usedItem;
        private DateTime? _usedAt;
        private int _refusals;
        private string? _lastRefusal;

        private ElementId? QuestId => Task.QuestId;
        protected uint ItemId => Task.ItemId;
        private IList<QuestWorkValue?> CompletionFlags => Task.CompletionFlags;
        private bool StartingCombat => Task.StartingCombat;

        protected abstract bool Use();


        protected bool IsMounted => condition[ConditionFlag.Mounted];

        protected virtual bool Approaching() => false;


        protected override unsafe bool Start()
        {
            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (inventoryManager == null)
                throw new TaskException(_LE("No InventoryManager"));

            int count = inventoryManager->GetInventoryItemCount(ItemId);
            // A fight can interrupt the use before the game takes the item (1162).
            if (IsUsedUp(ReferenceEquals(Task, _lastTask), _lastCount, count))
            {
                logger.LogInformation("Item {ItemId} was already used before the interruption", ItemId);
                return false;
            }

            if (count == 0)
                throw new NeedsPlayerException(_LE("You don't have any {0} (normal quality) in your inventory.", dataManager.ItemName(ItemId)));

            (_lastTask, _lastCount) = (Task, count);
            UseNow();
            return true;
        }

        private void UseNow()
        {
            ProgressContext = InteractionProgressContext.FromActionUseOrDefault(() => _usedItem = Use());
            _usedAt = DateTime.Now;
            _continueAt = DateTime.Now.Add(UseTime(dataManager.ItemCastSeconds(ItemId)));
        }

        // The game refuses some uses while UseItem still reports success.
        internal static bool IsRefusalOfLastUse(bool usedItem, DateTime? usedAt, DateTime now) =>
            usedItem && usedAt is { } at && now - at <= RefusalWindow;

        public bool OnErrorToast(SeString message)
        {
            if (!IsRefusalOfLastUse(_usedItem, _usedAt, DateTime.Now))
                return false;

            if (toastClassifier.IsTooFarAway(message.TextValue) && Approach(toastClassifier.IsOutOfSight(message.TextValue)))
            {
                _usedItem = false;
                _usedAt = null;
                _continueAt = DateTime.Now.AddSeconds(3);
                return false;
            }

            _usedItem = false;
            _usedAt = null;
            _refusals++;
            _lastRefusal = message.TextValue;
            _continueAt = DateTime.Now.AddSeconds(2);
            logger.LogInformation("The game refused item {ItemId} ({Message}), attempt {Attempt}/{MaxAttempts}",
                ItemId, _lastRefusal, _refusals, MaxRefusals);
            return false;
        }

        public override unsafe ETaskResult Update()
        {
            if (QuestId is QuestId realQuestId && QuestWorkUtils.HasCompletionFlags(CompletionFlags))
            {
                QuestProgressInfo? questWork = gameState.GetQuestProgressInfo(realQuestId);
                if (questWork != null &&
                    QuestWorkUtils.Matches(CompletionFlags, questWork))
                    return ETaskResult.TaskComplete;
            }

            if (DateTime.Now <= _continueAt || Approaching())
                return ETaskResult.StillRunning;

            if (_refusals >= MaxRefusals)
                throw new TaskException(_LE("The game refused to use {0}: {1}", dataManager.ItemName(ItemId), _lastRefusal ?? ""));

            if (StartingCombat && condition[ConditionFlag.InCombat])
                return ETaskResult.TaskComplete;

            if (!_usedItem)
            {
                // A rotation casting in a fight makes the game refuse the item (1001).
                if (condition[ConditionFlag.Casting])
                    return ETaskResult.StillRunning;
                UseNow();
                return ETaskResult.StillRunning;
            }

            return ETaskResult.TaskComplete;
        }

        protected virtual bool Approach(bool outOfSight) => false;

        public override bool ShouldInterruptOnDamage() => true;
    }

    internal sealed record UseOnGround
    (
        ElementId? QuestId,
        uint DataId,
        uint ItemId,
        IList<QuestWorkValue?> CompletionFlags,
        bool StartingCombat = false) : IUseTask
    {
        public override string ToString() => $"UseItem({ItemId} on ground at {DataId})";
    }

    internal sealed class UseOnGroundExecutor
    (
        GameFunctions gameFunctions,
        ICondition condition,
        ILogger<UseOnGroundExecutor> logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        TaskToastClassifier toastClassifier)
        : ExecutorBase<UseOnGround>(condition, logger, gameState, dataManager, toastClassifier)
    {
        protected override bool Use() => gameFunctions.UseItemOnGround(Task.DataId, ItemId);
    }

    internal sealed record UseOnPosition
    (
        ElementId? QuestId,
        Vector3 Position,
        uint ItemId,
        IList<QuestWorkValue?> CompletionFlags,
        bool StartingCombat = false) : IUseTask
    {
        public override string ToString() => $"UseItem({ItemId} on ground at {Position.ToString("G5", CultureInfo.InvariantCulture)})";
    }

    internal sealed class UseOnPositionExecutor
    (
        GameFunctions gameFunctions,
        ICondition condition,
        ILogger<UseOnPositionExecutor> logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        TaskToastClassifier toastClassifier)
        : ExecutorBase<UseOnPosition>(condition, logger, gameState, dataManager, toastClassifier)
    {
        protected override bool Use() => gameFunctions.UseItemOnPosition(Task.Position, ItemId);
    }

    internal sealed record UseOnObject
    (
        ElementId? QuestId,
        uint DataId,
        uint ItemId,
        IList<QuestWorkValue?> CompletionFlags,
        bool StartingCombat = false) : IUseTask
    {
        public override string ToString() => $"UseItem({ItemId} on {DataId})";
    }

    internal sealed class UseOnObjectExecutor
    (
        GameFunctions gameFunctions,
        MovementController movementController,
        MappingTheRealmIpc mappingTheRealm,
        IObjectTable objectTable,
        ICondition condition,
        ILogger<UseOnObjectExecutor> logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        TaskToastClassifier toastClassifier)
        : ExecutorBase<UseOnObject>(condition, logger, gameState, dataManager, toastClassifier), IWalkFailureAware
    {
        private const int MaxApproaches = 5;
        private const float SightRange = 3.5f;
        private int _approaches;
        private bool _walkFailed;

        public void OnWalkFailed() => _walkFailed = true;

        protected override bool Use() => gameFunctions.UseItem(Task.DataId, ItemId);

        protected override bool Approach(bool outOfSight)
        {
            if (!CanApproach(_approaches, _walkFailed) || gameFunctions.FindObjectByDataId(Task.DataId) is not { } target)
                return false;

            if (outOfSight)
                return ApproachInSight(target.Position);

            _approaches++;
            logger.LogInformation("Too far away to use item {ItemId} on {DataId}, moving closer ({Attempt}/{Max})",
                ItemId, Task.DataId, _approaches, MaxApproaches);
            // MappingTheRealm finds no way to an object well above the ground (1257).
            movementController.NavigateTo(EMovementType.Quest, null, target.Position,
                new() { StopDistance = ApproachRange(_approaches), VerticalStopDistance = float.MaxValue });
            return true;
        }

        // Closer to the object can be under the ledge that blocks the view (153, 1322).
        private bool ApproachInSight(Vector3 target)
        {
            if (objectTable[0]?.Position is not { } here ||
                StandingSpot.Around(target, here, StandingSpot.Others(objectTable, here), mappingTheRealm.GetFloor,
                    spot => StandingSpot.Sees(spot, target), spot => StandingSpot.CanLand(spot, here), SightRange, below: SightRange) is not [var inSight, ..])
                return false;

            _approaches++;
            logger.LogInformation("No line of sight to use item {ItemId} on {DataId}, going to {Spot} ({Attempt}/{Max})",
                ItemId, Task.DataId, inSight.ToString("G5", CultureInfo.InvariantCulture), _approaches, MaxApproaches);
            movementController.NavigateTo(EMovementType.Quest, null, inSight, new() { StopDistance = StandingSpot.Reach });
            return true;
        }

        internal static float ApproachRange(int attempt) => Math.Max(4.75f - attempt, 0.5f);

        internal static bool CanApproach(int approaches, bool walkFailed) => !walkFailed && approaches < MaxApproaches;

        // The game refuses items while mounted.
        internal static bool WaitsForApproach(int approaches, bool walking, bool mounted) =>
            approaches > 0 && (walking || mounted);

        protected override bool Approaching()
        {
            if (!WaitsForApproach(_approaches, movementController.IsPathRunning, IsMounted))
                return false;

            if (!movementController.IsPathRunning)
                gameFunctions.Unmount();
            return true;
        }
    }

    internal sealed record UseOnSelf
    (
        ElementId? QuestId,
        uint ItemId,
        IList<QuestWorkValue?> CompletionFlags,
        bool StartingCombat = false) : IUseTask
    {
        public override string ToString() => $"UseItem({ItemId})";
    }

    internal sealed class UseOnSelfExecutor
    (
        GameFunctions gameFunctions,
        ICondition condition,
        ILogger<UseOnSelfExecutor> logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        TaskToastClassifier toastClassifier)
        : ExecutorBase<UseOnSelf>(condition, logger, gameState, dataManager, toastClassifier)
    {
        protected override bool Use() => gameFunctions.UseItem(ItemId);
    }
}
