using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Text.SeStringHandling;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Movement;
using Questionable.Controller.Steps.Shared;
using static Questionable.Controller.Steps.ITaskExecutor;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Questionable.Controller.Steps.Interactions;

internal static class Interact
{
    // Quest pick-ups here wait forever on the marker check; every path had to turn it off.
    private static readonly HashSet<uint> NoOfferMarkerZones =
    [
        212, // The Waking Sands
        351, // The Rising Stones
    ];

    internal static bool SkipsMarkerCheck(QuestStep step) =>
        step.TargetTerritoryId != null ||
        (step.InteractionType == EInteractionType.AcceptQuest && NoOfferMarkerZones.Contains(step.TerritoryId)) ||
        step.SkipConditions is { StepIf.Never: true } || step.InteractionType == EInteractionType.PurchaseItem || step.DataId == 1052475;

    internal static Job SelectQuestJob(IReadOnlyList<Job> acceptableJobs, Configuration configuration,
        EAlliedSociety alliedSociety, bool isCrafter, bool isGatherer)
    {
        Job fallback = acceptableJobs[0];
        if (acceptableJobs.Count == 1)
            return fallback;

        bool namazu = alliedSociety == EAlliedSociety.Namazu;
        bool craft = namazu ? configuration.Advanced.NamazuPreferCraft : isCrafter;
        bool gather = namazu ? !craft : isGatherer;
        Job preferred = craft ? configuration.General.CraftingJob
            : gather ? configuration.General.GatheringJob
            : configuration.General.CombatJob;

        if (acceptableJobs.Contains(preferred))
            return preferred;

        if (preferred == Job.ADV && acceptableJobs.FirstOrDefault(x => craft ? x is >= Job.CRP and <= Job.CUL : !gather || x is Job.MIN or Job.BTN or Job.FSH) is var best &&
            best != Job.ADV)
            return best;

        return fallback;
    }

    internal static Job? SocietyJobSwitch(IReadOnlyList<Job> acceptableJobs, Job current, EAlliedSociety society,
        Job societyJob, bool lowest, Func<Job> combatJob)
    {
        if (society != EAlliedSociety.None)
            return societyJob != Job.ADV && current != societyJob && acceptableJobs.Contains(societyJob) ? societyJob : null;

        if (!acceptableJobs.Contains(current) || !lowest && (societyJob == Job.ADV || current != societyJob))
            return null;

        Job back = combatJob();
        return back != Job.ADV && back != current && acceptableJobs.Contains(back) ? back : null;
    }

    internal static Job? HandJob(IReadOnlyList<Job> questJobs, bool preferCraft, Configuration configuration)
    {
        if (!questJobs.All(x => x is >= Job.CRP and <= Job.FSH))
            return null;

        bool craft = questJobs.Any(x => IsKind(x, crafter: true)) && (preferCraft || !questJobs.Any(x => IsKind(x, crafter: false)));
        return craft ? configuration.General.CraftingJob : configuration.General.GatheringJob;
    }

    // The setting's default reads "Same as preferred combat job".
    internal static Job SocietyJob(bool lowest, Job setting, Func<Job> lowestJob, Func<Job> combatJob) =>
        lowest ? lowestJob() : setting == Job.ADV ? combatJob() : setting;

    // A crafter or gatherer can accept, but the quest's fights then fail.
    internal static bool NeedsCombatJob(Job current, IReadOnlyList<Job> questJobs, EAlliedSociety society) =>
        society == EAlliedSociety.None && current is >= Job.CRP and <= Job.FSH &&
        questJobs.Any(x => x is not (>= Job.CRP and <= Job.FSH or Job.ADV));

    // Namazu takes crafters and gatherers alike, so the job left from the last society would stay.
    internal static bool WrongNamazuKind(Job current, IReadOnlyList<Job> questJobs, EAlliedSociety society,
        bool preferCraft) =>
        society == EAlliedSociety.Namazu && !IsKind(current, preferCraft) && questJobs.Any(x => IsKind(x, preferCraft));

    internal static bool IsKind(Job job, bool crafter) =>
        crafter ? job is >= Job.CRP and <= Job.CUL : job is Job.MIN or Job.BTN or Job.FSH;

    // Clicks that start the event but change nothing in the quest.
    internal sealed class EmptyTries
    {
        internal const int Max = 10;
        private string? _progress;
        private int _count;

        public bool TooMany => _count >= Max;

        public void Add(string? progress)
        {
            _count = progress == _progress ? _count + 1 : 1;
            _progress = progress;
        }
    }

    internal const int MaxUnmountTries = 3;

    internal static bool ShouldUnmount(bool mounted, bool isGatheringPoint, int tries) =>
        mounted && !isGatheringPoint && tries < MaxUnmountTries;

    internal sealed class Factory(AutoSnipe autoSnipe, BossModIpc bossModIpc, Configuration configuration, RedoUtil redoUtil,
        ShopData shopData,
        TomestoneShopData tomestoneShopData) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (FieldZone.IsEntrance(step))
                yield break;

            if (step.InteractionType is EInteractionType.AcceptQuest or EInteractionType.CompleteQuest
                or EInteractionType.SinglePlayerDuty)
            {
                if (step.InteractionType == EInteractionType.SinglePlayerDuty &&
                    bossModIpc.CanRunQuestBattle(quest.Id, step.SinglePlayerDutyOptions))
                    yield return new QuestBattle.LeaveParty();

                if (step.InteractionType is EInteractionType.AcceptQuest && sequence.Sequence > 0 && redoUtil.IsActive())
                {
                    yield break;
                }
                if (step.InteractionType is EInteractionType.CompleteQuest ||
                    (step.InteractionType is EInteractionType.AcceptQuest && quest.GetQuestInfo().CompletesInstantly))
                {
                    if (configuration.Advanced.PreventQuestCompletion)
                    {
                        if (configuration.Advanced.AbandonQuestBeforeCompletion)
                            yield return new AbandonQuest.Task(quest);
                        yield break;
                    }
                }

                if (step.Emote != null)
                    yield break;

                if (step.ChatMessage != null)
                    yield break;

                if (step.ItemId != null)
                    yield break;

                if (step.DataId == null)
                    yield break;
            }
            else if (step.InteractionType == EInteractionType.PurchaseItem)
            {
                if (step.DataId == null || Purchase.IsHandledByKnightshopper(step, shopData, tomestoneShopData))
                    yield break;
            }
            else if (step.InteractionType == EInteractionType.Snipe)
            {
                if (!autoSnipe.IsReady)
                    yield break;
            }
            else if (step.InteractionType == EInteractionType.UnlockTaxiStand)
            {
                if (step.TaxiStandId == null)
                    yield break;
                var skip = false;
                unsafe
                {
                    skip = PlayerState.Instance()->CurrentLevel < 10 || UIState.Instance()->IsChocoboTaxiStandUnlocked(step.TaxiStandId.Value);
                }
                if (skip)
                    yield break;
            }
            else if (step.InteractionType != EInteractionType.Interact)
                yield break;
            if (!step.DataId.HasValue)
                throw new ArgumentException($"{nameof(step.DataId)} is missing", nameof(step));

            if (sequence.Sequence == 0 && sequence.Steps.IndexOf(step) == 0)
                yield return new WaitAtEnd.WaitDelay();

            yield return new Task(
                step.DataId.Value,
                quest,
                step.InteractionType,
                SkipsMarkerCheck(step),
                step.PickUpItemId,
                step.TaxiStandId,
                step.SkipConditions?.StepIf,
                step.CompletionQuestVariablesFlags,
                Travel.Leads(sequence, step) ? step.Position : null,
                CanStartOver: sequence.Steps.IndexOf(step) > 0);
        }
    }

    internal sealed record Task
    (
        uint DataId,
        Quest? Quest,
        EInteractionType InteractionType,
        bool SkipMarkerCheck = false,
        uint? PickUpItemId = null,
        uint? TaxiStandId = null,
        SkipStepConditions? SkipConditions = null,
        IList<QuestWorkValue?>? CompletionFlags = null,
        Vector3? LeadsFrom = null,
        bool WentBack = false,
        bool CanStartOver = false) : ITask
    {
        public IList<QuestWorkValue?> CompletionFlags { get; } = CompletionFlags ?? [];

        public bool HasCompletionFlags { get; } =
            Quest != null &&
            CompletionFlags != null &&
            QuestWorkUtils.HasCompletionFlags(CompletionFlags);

        public bool ShouldRedoOnInterrupt() => true;

        public override string ToString() => $"Interact{(HasCompletionFlags ? "*" : "")}({DataId})";
    }

    internal sealed class Executor
    (
        GameFunctions gameFunctions,
        Configuration configuration,
        IChatGui chatGui,
        ICondition condition,
        IObjectTable objectTable,
        ClassJobUtils classJobUtils,
        ILogger<Executor> logger,
        IQuestGameState gameState,
        TaskToastClassifier toastClassifier,
        IDataManager dataManager,
        IClientState clientState)
        : TaskExecutor<Task>, IConditionChangeAware, IToastAware, IExtraTaskCreator
    {
        private static readonly TimeSpan RefusalWindow = TimeSpan.FromSeconds(2);
        private const int MaxBusyTries = 15;

        private DateTime _continueAt = DateTime.MinValue;
        private DateTime? _triggeredAt;
        private DateTime? _untargetableSince;
        private bool _tooFar;
        private bool _walking;
        private bool _bagsFull;
        private int _busyTries;
        private EmptyTries _emptyTries = new();
        private string? _refused;
        private EInteractionState _interactionState = EInteractionState.None;
        private bool _needsUnmount;
        private int _unmountTries;
        private int _landingTries;
        private bool _reportedStillMounted;
        private string? _loggedAcceptableJobs;
        private bool _reportedWrongJob;
        private SwitchClassJob.Attempt? _jobSwitch;
        private ushort _unequipItem;

        private bool _delayedFinalCheck;

        public Quest? Quest => Task.Quest;
        public EInteractionType InteractionType { get; set; }

        public override ETaskResult Update()
        {
            if (_bagsFull)
                throw new NeedsPlayerException(_LE("Your inventory is full, so the game cancelled the quest event. Make room, then start Questionable again."));

            // The character can run on after the trip, mostly while it dismounts (801).
            if (_tooFar)
                return Task.WentBack
                    ? throw new TaskException(_LE("Too far away to interact with {0}", Task.DataId))
                    : ETaskResult.CreateNewTasks;

            if (_refused != null)
                throw new TaskException(_LE("The game kept refusing to interact with {0}: {1}", Task.DataId, _refused));

            if (DateTime.Now <= _continueAt)
                return ETaskResult.StillRunning;

            UnequipJobStone();
            if (GetEarlyResult() is { } earlyResult)
                return earlyResult;

            IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId);
            if (gameObject == null)
                return ETaskResult.StillRunning;

            if (_walking || HasLeft(Task.LeadsFrom, gameObject.Position))
            {
                logger.LogInformation("{DataId} is already walking", Task.DataId);
                return ETaskResult.TaskComplete;
            }

            if (SwitchToAcceptJob() is { } acceptResult)
                return acceptResult;

            if (SwitchToQuestJob() is { } questJobResult)
                return questJobResult;

            bool isTargetable = gameObject.IsTargetable;
            _untargetableSince = isTargetable ? null : _untargetableSince ?? DateTime.Now;
            if (_untargetableSince is { } since && AttuneNearby.GivesUpOn(Task, DateTime.Now - since))
            {
                logger.LogInformation("Can't talk to {DataId} right now, leaving it for later", Task.DataId);
                AttuneNearby.SkipForNow(Task.DataId);
                return ETaskResult.RetryStep;
            }

            bool hasAnyMarker = HasAnyMarker(gameObject);
            if (!isTargetable || !hasAnyMarker)
            {
                if (EzThrottler.Throttle("skipTarget", miliseconds: 1000))
                    logger.LogDebug("IsTargetable: {IsTargetable} / HasAnyMarker: {HasAnyMarker}", isTargetable, hasAnyMarker);
                return ETaskResult.StillRunning;
            }

            // The game's own dismount can pass for the finished interaction.
            bool mounted = condition[ConditionFlag.Mounted];
            bool isGatheringPoint = gameObject.ObjectKind == ObjectKind.GatheringPoint;
            // While flying, dismount only makes the mount land.
            if (mounted && !isGatheringPoint && condition[ConditionFlag.InFlight])
            {
                if (_landingTries++ >= 20)
                    throw new TaskException(_LE("Couldn't land next to {0}", Task.DataId));

                gameFunctions.Unmount();
                _continueAt = DateTime.Now.AddSeconds(0.5);
                return ETaskResult.StillRunning;
            }

            if (ShouldUnmount(mounted, isGatheringPoint, _unmountTries))
            {
                if (_unmountTries == 0)
                    logger.LogInformation("Unmounting before interacting with {DataId}", Task.DataId);

                _unmountTries++;
                gameFunctions.Unmount();
                _continueAt = DateTime.Now.AddSeconds(1);
                return ETaskResult.StillRunning;
            }

            if (mounted && !isGatheringPoint && !_reportedStillMounted)
            {
                logger.LogWarning("Still mounted after {Tries} tries, interacting with {DataId} anyway",
                    _unmountTries, Task.DataId);
                _reportedStillMounted = true;
            }

            // In the air the game rejects the interaction but reports success.
            if (condition[ConditionFlag.Jumping] || condition[ConditionFlag.Jumping61] || IsFalling())
            {
                _continueAt = DateTime.Now.AddSeconds(0.25);
                return ETaskResult.StillRunning;
            }

            // A status from an earlier step can run out on the way (1262).
            if (Task is { CanStartOver: true, HasCompletionFlags: true } && _emptyTries.TooMany)
            {
                logger.LogWarning("Interacting with {DataId} keeps changing nothing, starting the sequence over", Task.DataId);
                return ETaskResult.RestartSequence;
            }

            TriggerInteraction(gameObject);
            return ETaskResult.StillRunning;
        }

        public IEnumerable<ITask> CreateExtraTasks() => GoBack(Task, clientState.TerritoryType,
            gameFunctions.FindObjectByDataId(Task.DataId)?.Position);

        internal static ITask[] GoBack(Task task, uint territoryId, Vector3? target) =>
            [new Travel.Task(territoryId, target, task.DataId), task with { WentBack = true }];

        // The fall after a mid-air dismount sets neither jumping condition.
        private static unsafe bool IsFalling()
        {
            BattleChara* player = Control.GetLocalPlayer();
            return player != null && player->IsJumping();
        }

        private void UnequipJobStone()
        {
            if (_unequipItem != 0)
            {
                unsafe
                {
                    InventoryManager* inventoryManager = InventoryManager.Instance();
                    var armoryType = InventoryType.ArmorySoulCrystal;
                    ushort srcSlot = 13;
                    // Until the switch is through, this slot still holds the old job's crystal.
                    InventoryItem* crystal = inventoryManager->GetInventorySlot(InventoryType.EquippedItems, srcSlot);
                    if (crystal == null || crystal->ItemId != _unequipItem)
                        return;

                    logger.LogDebug("unequipping item {ItemId}", _unequipItem);
                    InventoryContainer* armoryContainer = inventoryManager->GetInventoryContainer(armoryType);
                    if (EquipmentSlots.TryFindFirstEmptySlot(armoryContainer, out ushort targetSlot))
                    {
                        logger.LogDebug("Moving {ItemId} to {TargetSlot} in soul crystal inv", _unequipItem, targetSlot);
                        _ = inventoryManager->MoveItemSlot(InventoryType.EquippedItems, srcSlot, armoryType, targetSlot, a6: true);
                    }
                    else
                    {
                        logger.LogWarning("Armory container {ArmoryType} is full, cannot unequip item {ItemId}",
                            armoryType, _unequipItem);
                        throw new InvalidOperationException("Unable to unequip gear - armory chest is full.");
                    }
                }
                _unequipItem = 0;
            }
        }

        private ETaskResult? GetEarlyResult()
        {
            if (_needsUnmount)
            {
                if (condition[ConditionFlag.Mounted])
                {
                    gameFunctions.Unmount();
                    _continueAt = DateTime.Now.AddSeconds(1);
                    return ETaskResult.StillRunning;
                }

                _needsUnmount = false;
            }
            else if (Task.PickUpItemId is { } pickUpItemId)
            {
                unsafe
                {
                    InventoryManager* inventoryManager = InventoryManager.Instance();
                    if (inventoryManager->GetInventoryItemCount(pickUpItemId) > 0)
                        return ETaskResult.TaskComplete;
                }
            }
            else if (Task.TaxiStandId is { } taxiStandId)
            {
                unsafe
                {
                    UIState* uiState = UIState.Instance();
                    if (uiState->IsChocoboTaxiStandUnlocked(taxiStandId))
                        return ETaskResult.TaskComplete;
                }
            }
            else if (InteractionType == EInteractionType.Gather && condition[ConditionFlag.Gathering])
                return ETaskResult.TaskComplete;
            else if (Quest != null && Task.HasCompletionFlags)
            {
                QuestProgressInfo? questWork = gameState.GetQuestProgressInfo(Quest.Id);

                if (questWork != null && QuestWorkUtils.Matches(Task.CompletionFlags, questWork))
                    return ETaskResult.TaskComplete;
            }
            else if (ProgressContext != null)
            {
                if (ProgressContext.WasInterrupted())
                    return ETaskResult.StillRunning;

                if (ProgressContext.WasSuccessful() || _interactionState == EInteractionState.Confirmed)
                {
                    if (_delayedFinalCheck)
                    {
                        logger.LogInformation("Interacted with {DataId}: {How}", Task.DataId,
                            _interactionState == EInteractionState.Confirmed ? "the game started the event" : "no event seen, assuming it worked");
                        return ETaskResult.TaskComplete;
                    }

                    _continueAt = DateTime.Now.AddSeconds(0.2);
                    _delayedFinalCheck = true;
                    return ETaskResult.StillRunning;
                }
            }

            return null;
        }

        private ETaskResult? SwitchToAcceptJob()
        {
            if (!_reportedWrongJob &&
                objectTable[0] is IPlayerCharacter player &&
                Task.Quest != null &&
                InteractionType == EInteractionType.AcceptQuest)
            {
                var jobGearSets = classJobUtils.GetJobGearSets(combatOnly: false);
                Job currentJob = (Job)player.ClassJob.Value.RowId;
                List<Job> acceptableJobs = [.. Task.Quest.Info.ClassJobs
                    .Where(x => jobGearSets.Count == 0 || x == currentJob || jobGearSets.Any(v => v.ClassJob.Equals(x)))
                    .OrderByDescending(ClassJobUtils.CanEquip)
                    .ThenByDescending(x => jobGearSets.Where(v => v.ClassJob.Equals(x)).Select(v => (int)v.Level).DefaultIfEmpty().Max())
                    .ThenByDescending(x => jobGearSets.Where(v => v.ClassJob.Equals(x)).Select(v => (int)v.ItemLevel).DefaultIfEmpty().Max())];
                string acceptableJobsText = string.Join(',', acceptableJobs);
                if (!string.Equals(acceptableJobsText, _loggedAcceptableJobs, StringComparison.Ordinal))
                {
                    _loggedAcceptableJobs = acceptableJobsText;
                    logger.LogInformation("{QuestId} acceptableJobs: {AcceptableJobs}", Task.Quest.Id, acceptableJobsText);
                }
                if (acceptableJobs.Count == 0)
                    throw new NeedsPlayerException(_LE("{1} needs a job like {0}, and this character has no gear set for one. Unlock that job and save a gear set for it in the Character window (or equip a missing soul crystal), then restart Questionable.", Task.Quest.Info.ClassJobs[0].ToFriendlyString(), Task.Quest.Info.Name));

                List<Job> levelledJobs = [.. acceptableJobs.Where(x => gameState.GetClassJobLevel(x) >= Task.Quest.Info.Level)];
                if (levelledJobs.Count > 0)
                    acceptableJobs = levelledJobs;

                Job playerJob = (Job)player.ClassJob.Value.RowId;
                bool lowest = configuration.General.SocietyLowestJob;
                bool preferCraft = configuration.Advanced.NamazuPreferCraft;
                Func<Job> combatJob = () => classJobUtils.LookupConfiguredJob(EExtendedClassJob.ConfiguredCombatJob, Task.Quest.Info.Level);
                Job? societySwitch = SocietyJobSwitch(acceptableJobs, playerJob, Task.Quest.Info.AlliedSociety,
                    HandJob(Task.Quest.Info.ClassJobs, preferCraft, configuration) ??
                    SocietyJob(lowest, configuration.General.SocietyCombatJob,
                        () => ClassJobUtils.LowestCombatJob(acceptableJobs, gameState.GetClassJobLevel, ClassJobUtils.CanEquip,
                            configuration.General.SocietyDamageFirst), combatJob),
                    lowest, combatJob);
                bool needsCombat = jobGearSets.Count > 0 &&
                    NeedsCombatJob(playerJob, acceptableJobs, Task.Quest.Info.AlliedSociety);
                bool namazuSwitch = WrongNamazuKind(playerJob, acceptableJobs, Task.Quest.Info.AlliedSociety, preferCraft);
                if (!acceptableJobs.Contains(playerJob) || societySwitch != null || needsCombat || namazuSwitch)
                {
                    if (needsCombat)
                        acceptableJobs = [.. acceptableJobs.Where(x => x is not (>= Job.CRP and <= Job.FSH))];
                    if (namazuSwitch)
                        acceptableJobs = [.. acceptableJobs.Where(x => IsKind(x, preferCraft))];
                    Job firstJob = acceptableJobs[0];
                    Job lowestJob = configuration.General.LowestCombatJob
                        ? ClassJobUtils.LowestQuestJob(acceptableJobs, Task.Quest.Info.Level, gameState.GetClassJobLevel, ClassJobUtils.CanEquip)
                        : Job.ADV;
                    Job candidate = societySwitch ?? (lowestJob != Job.ADV
                        ? lowestJob
                        : SelectQuestJob(acceptableJobs, configuration,
                            Task.Quest.Info.AlliedSociety, firstJob.IsCrafter(), firstJob.IsGatherer()));
                    if (ClassJobUtils.ClassToJobStone(candidate) is (Job job, ushort item))
                    {
                        _unequipItem = item;
                        logger.LogInformation("Current job {ClassJob} is not valid for {QuestId}, changing to {AcceptableJob} via {MiddleJob}",
                            playerJob, Task.Quest.Id, candidate, job);
                        candidate = job;
                    }

                    if (!TrySwitchJob(candidate) && !_reportedWrongJob)
                        throw new NeedsPlayerException(_LE("{1} needs a job like {0}, and this character has no gear set for one. Unlock that job and save a gear set for it in the Character window (or equip a missing soul crystal), then restart Questionable.", candidate.ToFriendlyString(), Task.Quest.Info.Name));
                    logger.LogInformation("Switched from {OldJob} to {NewJob}", playerJob, candidate);

                    _continueAt = DateTime.Now.AddSeconds(0.2);
                    return ETaskResult.StillRunning;
                }
            }

            return null;
        }

        private bool TrySwitchJob(Job job)
        {
            if (_jobSwitch?.Job != job)
                _jobSwitch = new(job, dataManager);
            _jobSwitch.ThrowIfRefused();
            return classJobUtils.SwitchJob(job);
        }

        private ETaskResult? SwitchToQuestJob()
        {
            // Accepted class quests only progress on their original class.
            if (!_reportedWrongJob && Task.Quest != null &&
                InteractionType is EInteractionType.CompleteQuest or EInteractionType.Interact &&
                objectTable[0] is IPlayerCharacter completionPlayer &&
                configuration.General.SameJobThroughoutQuest)
            {
                Job requiredJob = classJobUtils.LookupQuestStartJob(Task.Quest.Id);
                if (requiredJob != Job.ADV && (Job)completionPlayer.ClassJob.Value.RowId != requiredJob &&
                    !NeedsCombatJob(requiredJob, Task.Quest.Info.ClassJobs, Task.Quest.Info.AlliedSociety))
                {
                    logger.LogInformation("Quest {QuestId} should be continued as {RequiredJob}, switching from {CurrentJob}",
                        Task.Quest.Id, requiredJob, (Job)completionPlayer.ClassJob.Value.RowId);
                    if (!TrySwitchJob(requiredJob))
                    {
                        chatGui.Print(_LF(
                            "Quest {0} should be continued as {1}, but you don't have a gear set for that job.",
                            Task.Quest.Info.Name, requiredJob), CommandHandler.MessageTag, CommandHandler.TagColor);
                        _reportedWrongJob = true;
                    }

                    _continueAt = DateTime.Now.AddSeconds(0.2);
                    return ETaskResult.StillRunning;
                }
            }

            return null;
        }

        public void OnConditionChange(ConditionFlag flag, bool value)
        {
            // WasSuccessful can already be true here; returning on it lets a late toast undo a talk that started (3211).
            if (ProgressContext != null && ProgressContext.WasInterrupted())
                return;

            logger.LogDebug("Condition change: {Flag} = {Value}", flag, value);
            if (_interactionState == EInteractionState.Triggered &&
                flag is ConditionFlag.OccupiedInQuestEvent or ConditionFlag.OccupiedInEvent &&
                value)
            {
                logger.LogInformation("Interaction was most likely triggered");
                _interactionState = EInteractionState.Confirmed;
                if (Quest != null)
                    _emptyTries.Add(gameState.GetQuestProgressInfo(Quest.Id)?.ToString());
            }
        }

        // Out of range the call still reports success.
        public bool OnErrorToast(SeString message)
        {
            _bagsFull |= toastClassifier.IsBagsFull(message.TextValue);
            _jobSwitch?.OnErrorToast(message.TextValue);
            if (!IsRefusal(_interactionState == EInteractionState.Triggered, _triggeredAt, DateTime.Now))
                return false;

            if (toastClassifier.IsTooFarAway(message.TextValue))
            {
                logger.LogInformation("Too far away to interact with {DataId}", Task.DataId);
                _tooFar = true;
            }
            else if (Task.LeadsFrom != null && toastClassifier.IsWalking(message.TextValue))
                _walking = true;
            // A refused interaction still reports success, so it passed for done (2902).
            else if (toastClassifier.IsBusy(message.TextValue))
            {
                if (++_busyTries > MaxBusyTries)
                    _refused = message.TextValue;
                else
                    logger.LogInformation("The game refused to interact with {DataId} ({Reason}), trying again",
                        Task.DataId, message.TextValue);
                _continueAt = DateTime.Now.AddSeconds(1);
            }
            else
                return false;

            ProgressContext = null;
            _interactionState = EInteractionState.None;
            _delayedFinalCheck = false;
            return false;
        }

        // Other NPCs can stand up to 9 off their spot (4358, 5199).
        internal static bool HasLeft(Vector3? spot, Vector3 npc) => spot is { } at && Vector3.Distance(at, npc) > 10;

        internal static bool IsRefusal(bool triggered, DateTime? triggeredAt, DateTime now) =>
            triggered && triggeredAt is { } at && now - at <= RefusalWindow;

        public override bool ShouldInterruptOnDamage() => true;

        // A pull does no damage, so no hit starts the fight (848).
        public override bool WasInterrupted() =>
            FightsFirst(_tooFar, condition[ConditionFlag.InCombat]) || base.WasInterrupted();

        internal static bool FightsFirst(bool tooFar, bool inCombat) => tooFar && inCombat;

        protected override bool Start()
        {
            InteractionType = Task.InteractionType;
            _loggedAcceptableJobs = null;
            _unmountTries = 0;
            _busyTries = 0;
            _emptyTries = new();
            _refused = null;
            _walking = false;
            _untargetableSince = null;
            _landingTries = 0;
            _reportedStillMounted = false;

            IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId);
            if (gameObject == null)
            {
                logger.LogWarning("No game object with dataId {DataId}", Task.DataId);
                return false;
            }

            if (!gameObject.IsTargetable && Task.SkipConditions is { Never: false, NotTargetable: true })
            {
                logger.LogInformation("Not interacting with {DataId} because it is not targetable (but skippable)",
                    Task.DataId);
                return false;
            }

            if (!gameObject.IsTargetable && condition[ConditionFlag.Mounted] &&
                gameObject.ObjectKind != ObjectKind.GatheringPoint)
            {
                logger.LogInformation("Preparing interaction for {DataId} by unmounting", Task.DataId);
                _needsUnmount = true;
                gameFunctions.Unmount();
                _continueAt = DateTime.Now.AddSeconds(1);
                return true;
            }

            return true;
        }

        private void TriggerInteraction(IGameObject gameObject)
        {
            ProgressContext =
                InteractionProgressContext.FromActionUseOrDefault(() =>
                {
                    if (gameFunctions.InteractWith(gameObject))
                    {
                        _interactionState = EInteractionState.Triggered;
                        _triggeredAt = DateTime.Now;
                    }
                    else
                        _interactionState = EInteractionState.None;
                    return _interactionState != EInteractionState.None;
                });
            _continueAt = DateTime.Now.AddSeconds(0.5);
        }

        private bool HasAnyMarker(IGameObject gameObject) =>
            Task.SkipMarkerCheck || gameObject.ObjectKind != ObjectKind.EventNpc || GameFunctions.HasIcon(gameObject);

        private enum EInteractionState
        {
            None,
            Triggered,
            Confirmed,
        }
    }
}
