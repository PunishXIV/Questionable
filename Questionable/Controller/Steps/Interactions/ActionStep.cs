using System.Collections.ObjectModel;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Movement;
using AozAction = Lumina.Excel.Sheets.AozAction;
namespace Questionable.Controller.Steps.Interactions;

internal static class ActionStep
{
    internal sealed class Factory : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.Action)
                return [];
            if (!step.Action.HasValue)
                throw new ArgumentException($"{nameof(step.Action)} is missing", nameof(step));

            ITask task = OnObject(step.DataId, quest, step.Action.Value, step.CompletionQuestVariablesFlags);
            if (step.Action.Value.RequiresMount())
                return [task];

            return [new MountStep.UnmountTask(), task];
        }

        public static ITask OnObject(uint? dataId, Quest quest, EAction action, IList<QuestWorkValue?>? completionFlags)
        {
            if (action is EAction.FumaShuriken or EAction.Katon or EAction.Raiton)
            {
                if (!dataId.HasValue)
                    throw new ArgumentNullException(nameof(dataId));

                return new UseMudraOnObject(dataId.Value, action);
            }

            return new UseOnObject(dataId, quest, action, completionFlags);
        }
    }

    internal sealed record UseOnObject
    (
        uint? DataId,
        Quest? Quest,
        EAction Action,
        IList<QuestWorkValue?>? CompletionFlags,
        bool IgnoreResult = false,
        float Timeout = 0.5f,
        bool MovedCloser = false) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;
        public override string ToString() => $"Action({Action})";
    }

    internal sealed class UseOnObjectExecutor
    (
        GameFunctions gameFunctions,
        InterruptHandler interruptHandler,
        ICondition condition,
        ILogger<UseOnObjectExecutor> logger,
        IQuestGameState gameState,
        IDataManager dataManager,
        IClientState clientState) : TaskExecutor<UseOnObject>, ITaskExecutor.IExtraTaskCreator
    {
        private const int MaxAttempts = 10;
        private const int BlueMageSlots = 24;
        private const uint NotEnoughMana = 568;
        private const uint Transpose = 149;
        private const uint UmbralSoul = 16506;

        private static readonly TimeSpan AcceptedRetryDelay = TimeSpan.FromSeconds(3);
        private const float RetryDistance = 1f;

        private static DateTime _mountRetry = DateTime.MinValue;
        private DateTime _continueAt = DateTime.MinValue;
        private DateTime _retryAt = DateTime.MinValue;
        private int _attempts;
        private int _landings;
        private bool _accepted;
        private DateTime? _outOfManaSince;
        private readonly List<(InterruptHandler.ActionRequest Request, long AfterVersion)> _requests = [];
        private bool _confirmed;
        private float _stopDistance = QuestStep.DefaultStopDistance;

        protected override bool Start()
        {
            _requests.Clear();
            _confirmed = false;
            _stopDistance = QuestStep.DefaultStopDistance;
            _attempts = 0;
            _landings = 0;
            _accepted = false;
            _outOfManaSince = null;
            _continueAt = DateTime.MinValue;
            _retryAt = DateTime.MinValue;
            if (SetBlueMageSpell())
            {
                // The spell can't be used until the server has the new list.
                _continueAt = DateTime.Now.AddSeconds(1);
                return true;
            }

            if (Task.DataId != null)
            {
                IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId.Value);
                if (gameObject == null)
                {
                    logger.LogWarning("No game object with dataId {DataId}", Task.DataId);
                    return false;
                }

                if (gameObject.IsTargetable)
                {
                    if (Task.Action == EAction.Diagnosis)
                    {
                        // Eukrasia changes Diagnosis into a different action.
                        if (gameFunctions.HasStatus(EStatus.Eukrasia))
                        {
                            if (GameFunctions.RemoveStatus(EStatus.Eukrasia))
                            {
                                _continueAt = DateTime.Now.AddSeconds(2);
                                return true;
                            }
                        }
                    }

                    TryUseAction(gameObject);
                    _continueAt = DateTime.Now.AddSeconds(Task.Timeout);
                    return true;
                }
            }
            else
            {
                TryUseAction(null);
                _continueAt = DateTime.Now.AddSeconds(Task.Timeout);
                return true;
            }

            return true;
        }

        public override ETaskResult Update() => Update(CheckCompletionFlags);

        internal ETaskResult Update(Func<ETaskResult> checkCompletionFlags)
        {
            if (DateTime.Now <= _continueAt)
                return ETaskResult.StillRunning;
            if (Task.IgnoreResult)
                return ETaskResult.TaskComplete;

            _confirmed |= _requests.Exists(request => interruptHandler.Confirmations.Contains(request.Request, request.AfterVersion));
            if (_confirmed)
                return checkCompletionFlags();

            if (HasCompletionFlags() && checkCompletionFlags() == ETaskResult.TaskComplete)
                return ETaskResult.TaskComplete;

            if (_attempts >= MaxAttempts)
            {
                if (!_accepted)
                {
                    // The game refuses a battlehorn whose beast is already out (5492).
                    if (BeastOut(Task.Action, ActiveHorn))
                    {
                        logger.LogInformation("{Action} was refused with a beast already out, carrying on", Task.Action);
                        return checkCompletionFlags();
                    }

                    // Right after a sequence change the quest can still refuse its object's action; a second round later works (2915).
                    if (RetriesCloser(Task.DataId, Task.MovedCloser))
                    {
                        logger.LogInformation("{Action} was refused on {DataId}, moving closer and trying again", Task.Action, Task.DataId);
                        _stopDistance = RetryDistance;
                        return ETaskResult.CreateNewTasks;
                    }

                    throw new TaskException(_LE("Unable to use action {0}", Task.Action));
                }

                // Some actions never send an action effect.
                logger.LogWarning("No confirmation for action {Action} after {Attempts} attempts, assuming it was used",
                    Task.Action, _attempts);
                return checkCompletionFlags();
            }

            if (DateTime.Now < _retryAt || condition[ConditionFlag.Casting])
                return ETaskResult.StillRunning;

            // Some society mount actions are refused in the air (3115).
            if (LandsFirst(_accepted, condition[ConditionFlag.Mounted] && condition[ConditionFlag.InFlight], _landings))
            {
                _landings++;
                logger.LogInformation("{Action} was refused in the air, landing first", Task.Action);
                gameFunctions.Unmount();
                _retryAt = DateTime.Now.AddSeconds(1);
                return ETaskResult.StillRunning;
            }

            // Landing just above the ground (3038) or a fight can take the quest mount away.
            if (LostMount(Task.Action, condition[ConditionFlag.Mounted], _accepted) &&
                DateTime.Now - _mountRetry > TimeSpan.FromMinutes(2))
            {
                _mountRetry = DateTime.Now;
                logger.LogWarning("Lost the mount for {Action}, going back for it", Task.Action);
                return ETaskResult.RetryStep;
            }

            if (Task.DataId != null)
            {
                IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId.Value);
                if (gameObject == null || !gameObject.IsTargetable)
                    return ETaskResult.StillRunning;

                if (!WasStarted && !Task.MovedCloser && gameFunctions.IsOutOfSkillRange(gameObject, Task.Action))
                {
                    logger.LogInformation("{Action} can't reach {DataId} from here, moving closer", Task.Action, Task.DataId);
                    return ETaskResult.CreateNewTasks;
                }

                TryUseAction(gameObject);
            }
            else
                TryUseAction(null);

            return ETaskResult.StillRunning;
        }

        public IEnumerable<ITask> CreateExtraTasks() => MoveCloser(
            new Travel.Task(clientState.TerritoryType, gameFunctions.FindObjectByDataId(Task.DataId!.Value)?.Position,
                Task.DataId, _stopDistance),
            Task with { MovedCloser = true });

        internal static bool RetriesCloser(uint? dataId, bool movedCloser) => dataId != null && !movedCloser;

        // The route there can mount and fly, and a grounded skill is then refused in the air (68).
        internal static List<ITask> MoveCloser(Travel.Task travel, UseOnObject retry) =>
            retry.Action.RequiresMount() ? [travel, retry] : [travel, new MountStep.UnmountTask(), retry];

        // Based on WrathCombo's BlueMageService.
        private unsafe bool SetBlueMageSpell()
        {
            uint actionId = (uint)Task.Action & 0xFFFF;
            if ((Job)PlayerState.Instance()->CurrentClassJobId != Job.BLU ||
                !dataManager.GetExcelSheet<AozAction>().Any(x => x.Action.RowId == actionId))
                return false;

            ActionManager* actionManager = ActionManager.Instance();
            uint[] slots = [.. Enumerable.Range(0, BlueMageSlots).Select(i => actionManager->GetActiveBlueMageActionInSlot(i))];
            int? slot = BlueMageSlot(slots, actionId);
            if (slot == null)
                return false;
            if (slot < 0)
                throw new TaskException(_LE("Your Blue Mage action list is full; free a slot for {0}.", Task.Action));

            logger.LogInformation("Putting {Action} in Blue Mage slot {Slot}", Task.Action, slot.Value + 1);
            actionManager->AssignBlueMageActionToSlot(slot.Value, actionId);
            return true;
        }

        private static unsafe byte ActiveHorn() =>
            (Job)PlayerState.Instance()->CurrentClassJobId == Job.BST ? JobGaugeManager.Instance()->Beastmaster.ActiveBattlehorn : (byte)0;

        internal static bool BeastOut(EAction action, Func<byte> activeHorn) =>
            action is EAction.FirstBattlehorn or EAction.SecondBattlehorn or EAction.ThirdBattlehorn && activeHorn() != 0;

        // Longer than this and the stuck check restarts the step.
        internal static bool WaitsForMana(TimeSpan waited) => waited < TimeSpan.FromSeconds(20);

        // A Black Mage gets no MP back in Astral Fire (2589).
        internal static uint? ManaSkill(Job job, int elementStance) => (job, elementStance) switch
        {
            (Job.BLM, > 0) => Transpose,
            (Job.BLM, < 0) => UmbralSoul,
            _ => null,
        };

        private static unsafe void RestoreMana()
        {
            ActionManager* actionManager = ActionManager.Instance();
            if (ManaSkill((Job)PlayerState.Instance()->CurrentClassJobId, JobGaugeManager.Instance()->BlackMage.ElementStance) is { } skill &&
                actionManager->GetActionStatus(ActionType.Action, skill) == 0)
                actionManager->UseAction(ActionType.Action, skill);
        }

        internal static bool LandsFirst(bool accepted, bool flying, int landings) => !accepted && flying && landings < 5;

        internal static bool LostMount(EAction action, bool mounted, bool accepted) =>
            action.RequiresMount() && !mounted && !accepted;

        internal static int? BlueMageSlot(IReadOnlyList<uint> slots, uint actionId) =>
            slots.Contains(actionId) ? null : slots.ToList().IndexOf(0);

        // A queued skill is accepted without a range check.
        internal bool WasStarted => _requests.Exists(x => x.Request.SourceSequence != null);

        private void TryUseAction(IGameObject? gameObject)
        {
            long afterVersion = interruptHandler.Confirmations.Version;
            InterruptHandler.ActionRequest? request;
            bool accepted = gameObject != null
                ? gameFunctions.UseAction(gameObject, Task.Action, out request)
                : gameFunctions.UseAction(Task.Action, out request);

            if (gameObject != null && gameFunctions.RefusalStatus == NotEnoughMana)
            {
                _outOfManaSince ??= DateTime.Now;
                if (WaitsForMana(DateTime.Now - _outOfManaSince.Value))
                {
                    RestoreMana();
                    _retryAt = DateTime.Now.AddSeconds(1);
                    return;
                }
            }

            RecordAttempt(accepted, request, afterVersion);
        }

        internal void RecordAttempt(bool accepted, InterruptHandler.ActionRequest? request, long afterVersion)
        {
            // Hooks can queue a request while returning false.
            if (request != null)
                _requests.Add((accepted ? request : request with { SourceSequence = null }, afterVersion));
            _attempts++;
            _accepted |= accepted;
            _retryAt = DateTime.Now + (accepted ? AcceptedRetryDelay : TimeSpan.FromSeconds(Task.Timeout));
            logger.LogDebug("Action {Action} attempt {Attempt}, accepted: {Accepted}", Task.Action, _attempts,
                accepted);
        }

        private bool HasCompletionFlags() =>
            Task.Quest != null &&
            Task.CompletionFlags != null &&
            QuestWorkUtils.HasCompletionFlags(Task.CompletionFlags);

        private ETaskResult CheckCompletionFlags()
        {
            if (!HasCompletionFlags())
                return ETaskResult.TaskComplete;

            QuestProgressInfo? questWork = gameState.GetQuestProgressInfo(Task.Quest!.Id);
            return questWork != null &&
                   QuestWorkUtils.Matches(Task.CompletionFlags!, questWork)
                ? ETaskResult.TaskComplete
                : ETaskResult.StillRunning;
        }

        public override bool ShouldInterruptOnDamage() => !Task.Action.RequiresMount();
    }

    internal sealed record UseMudraOnObject
    (
        uint DataId,
        EAction Action)
        : ITask
    {
        public override string ToString() => $"Mudra({Action})";
    }

    internal sealed class UseMudraOnObjectExecutor
    (
        GameFunctions gameFunctions,
        ILogger<UseMudraOnObjectExecutor> logger) : TaskExecutor<UseMudraOnObject>
    {
        private static readonly ReadOnlyDictionary<EAction, Dictionary<EAction, EAction>> Combos =
            new Dictionary<EAction, Dictionary<EAction, EAction>>
            {
                { EAction.FumaShuriken, new() { { EAction.Ninjutsu, EAction.Ten } } },
                { EAction.Raiton, new() { { EAction.Ninjutsu, EAction.Ten }, { EAction.FumaShuriken, EAction.Chi } } },
                { EAction.Katon, new() { { EAction.Ninjutsu, EAction.Chi }, { EAction.FumaShuriken, EAction.Ten } } },
            }.AsReadOnly();

        private DateTime _continueAt = DateTime.MinValue;

        protected override bool Start() => true;

        public override unsafe ETaskResult Update()
        {
            if (DateTime.Now < _continueAt)
                return ETaskResult.StillRunning;

            EAction adjustedNinjutsuId = (EAction)ActionManager.Instance()->GetAdjustedActionId((uint)EAction.Ninjutsu);
            if (adjustedNinjutsuId == EAction.RabbitMedium)
            {
                _continueAt = DateTime.Now.AddSeconds(1);
                return ETaskResult.StillRunning;
            }

            IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId);
            if (gameObject == null || !gameObject.IsTargetable)
                return ETaskResult.StillRunning;

            if (adjustedNinjutsuId == Task.Action)
            {
                _continueAt = DateTime.Now.AddSeconds(0.25);
                return gameFunctions.UseAction(gameObject, Task.Action)
                    ? ETaskResult.TaskComplete
                    : ETaskResult.StillRunning;
            }

            if (Combos.TryGetValue(Task.Action, out Dictionary<EAction, EAction>? combo))
            {
                if (combo.TryGetValue(adjustedNinjutsuId, out EAction mudra))
                {
                    _continueAt = DateTime.Now.AddSeconds(0.25);
                    gameFunctions.UseAction(mudra);
                    return ETaskResult.StillRunning;
                }

                _continueAt = DateTime.Now.AddSeconds(0.25);
                return ETaskResult.StillRunning;
            }

            logger.LogError("Unable to find relevant combo for {Action}", Task.Action);
            return ETaskResult.TaskComplete;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
