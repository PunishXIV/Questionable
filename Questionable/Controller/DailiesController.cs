using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class DailiesController(
    Configuration configuration,
    QuestFunctions questFunctions,
    QuestData questData,
    QuestRegistry questRegistry,
    QuestController questController,
    QuestStarter questStarter,
    IClientState clientState,
    IQuestGameState gameState,
    IObjectTable objectTable,
    BossModIpc bossMod,
    AlliedSocietyQuestFunctions societyQuests,
    IChatGui chatGui,
    ILogger<DailiesController> logger)
    : IDailiesRun
{
    // Ixal "Deliverance" isn't a daily.
    private const ushort IxalDelivery = 1569;
    private DailiesPlan? _plan;
    private EAlliedSociety[] _societies = [];
    private readonly Dictionary<EAlliedSociety, string> _societyReasons = [];

    public string? StopReason => _plan?.StopReason;

    public bool CanStart => clientState.IsLoggedIn && !questController.IsRunning;

    public void Start()
    {
        if (!CanStart)
        {
            chatGui.Print(_L("Log in and stop the current run before starting dailies."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return;
        }

        if (configuration.Dailies.Societies.Count == 0)
        {
            chatGui.PrintError(_L("Tick the societies for Do dailies on the Allied Societies page in Journal Progress first."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return;
        }

        Start(configuration.Dailies.Societies);
    }

    public bool Start(IReadOnlyList<EAlliedSociety> societies)
    {
        if (!CanStart || societies.Count == 0 || !questStarter.CanStartQuest(_L("Do dailies")))
            return false;

        _societies = [.. societies.Distinct()];
        _societyReasons.Clear();
        LastResult = "";
        _plan = new(_societies, configuration.Dailies.ArrLimits, DoneToday);
        if (!questController.BeginDailies(this))
        {
            _plan = null;
            return false;
        }
        chatGui.Print(_L("Do dailies: checking unlocks and rank-ups, then running selected societies in travel order."),
            CommandHandler.MessageTag, CommandHandler.TagColor);
        questStarter.Start(_L("Do dailies"));
        if (questController.IsDailiesRun && questController.AutomationType != QuestController.EAutomationType.Automatic)
        {
            questController.Stop("Dailies start blocked");
            return false;
        }

        return true;
    }

    public Quest? Choose(QuestController.QuestProgress? current)
    {
        if (_plan == null)
            return null;
        List<DailiesPlan.Entry> entries = Entries(_societies, current, _societyReasons);
        DailiesPlan.Entry? next = _plan.Choose(entries, (int)questFunctions.SocietyAllowances,
            gameState.TerritoryType, objectTable.LocalPlayer?.Position, current?.Quest.Id, RepRoom(_societies));
        if (next == null && _plan.StopReason is { } reason)
            chatGui.Print(reason, CommandHandler.MessageTag, CommandHandler.TagColor);
        return next != null && questRegistry.TryGetQuest(next.Id, out Quest? chosen) ? chosen : null;
    }

    private List<DailiesPlan.Entry> Entries(IEnumerable<EAlliedSociety> societies, QuestController.QuestProgress? current,
        Dictionary<EAlliedSociety, string> societyReasons)
    {
        List<DailiesPlan.Entry> entries = [];
        foreach (EAlliedSociety society in societies)
        {
            societyReasons.Remove(society);
            ushort unlock = AlliedSocietyQuestFunctions.UnlockQuests.GetValueOrDefault(society);
            bool locked = questFunctions.GetRankAndReputation(society).Item1 == EAlliedSocietyRank.None;
            if (locked && (unlock == 0 || questFunctions.IsQuestComplete(new QuestId(unlock))))
            {
                societyReasons[society] = _L("Society is not unlocked.");
                continue;
            }

            List<QuestInfo> quests;
            string unlockName = unlock != 0 ? questData.GetQuestInfo(new QuestId(unlock)).Name : "";
            if (locked)
            {
                (List<QuestId> chain, QuestId? story) = QuestChain.Before(new QuestId(unlock),
                    x => questData.TryGetQuestInfo(x, out IQuestInfo? y) ? y : null, questFunctions.IsPreviousQuestMet);
                QuestId? noPath = chain.FirstOrDefault(x => !questRegistry.TryGetQuest(x, out Quest? path) || path.Root.Disabled);
                string? chainBlock = story != null
                    ? _LF("Not unlocked yet (unlock quest: {0}). Do the main story quest {1} first.", unlockName, questData.GetQuestInfo(story).Name)
                    : noPath != null
                        ? _LF("Not unlocked yet (unlock quest: {0}). {1} has no quest path; do it manually.", unlockName, questData.GetQuestInfo(noPath).Name)
                        : null;
                if (chainBlock != null)
                {
                    societyReasons[society] = chainBlock;
                    continue;
                }

                quests = [.. chain.Select(x => (QuestInfo)questData.GetQuestInfo(x))];
            }
            else
                quests = questData.GetAllByAlliedSociety(society);

            int added = entries.Count;
            string? lockedReason = null;
            bool byHand = configuration.Stop is { Enabled: true, BeforeRankUpQuests: true };
            EAlliedSocietyRank? newRank = locked ? null : societyQuests.NewRankToday(society);
            foreach (QuestInfo info in quests)
            {
                QuestId id = (QuestId)info.QuestId;
                if (id.Value == IxalDelivery || (!locked && unlock == id.Value))
                    continue;
                bool accepted = questFunctions.IsQuestAccepted(id);
                questRegistry.TryGetQuest(id, out Quest? quest);
                bool ready = questFunctions.IsReadyToAcceptQuest(id, ignoreLevel: true);
                if (locked && !accepted && !ready)
                {
                    string[]? reasons = questFunctions.IsQuestLocked(id).reasons;
                    lockedReason ??= UnlockReason(unlockName,
                        id.Value == unlock || reasons is not { Length: > 0 } ? reasons : [$"{info.Name}: {string.Join(". ", reasons)}"]);
                    continue;
                }

                string? unavailable = !accepted && !ready ? questFunctions.GetDailyBlock(id) : null;
                if (!accepted && !ready && unavailable == null)
                    continue;
                byte sequence = accepted ? gameState.GetQuestSequence(id.Value) : (byte)0;
                QuestSequence? stage = quest?.FindSequence(sequence);
                QuestStep? target = stage?.Steps.FirstOrDefault(x => x.Position != null) ?? stage?.Steps.FirstOrDefault();
                bool craftReady = accepted && sequence == 255 && stage?.Steps.Any(x =>
                    x.InteractionType == EInteractionType.Craft && x.ItemId is { } itemId &&
                    questFunctions.HasCraftMaterials(itemId)) == true;
                bool hasJob = questFunctions.HasClassJobAtQuestLevel(id);
                bool turnInReady = accepted && quest != null && questFunctions.OnlyTurnInLeft(quest, sequence);
                // Some dailies gather or fish in their last stage (Qitari 3827).
                bool workLeft = accepted && sequence == 255 && !gameState.IsReadyToTurnIn(id.Value) &&
                                stage?.Steps.Any(x => x.InteractionType != EInteractionType.CompleteQuest) == true;
                string? blocked = unavailable ?? (turnInReady ? null : GetBlockReason(quest, info, accepted, hasJob,
                    quest != null && questFunctions.NeedsPlayer(quest)));
                bool manualBattle = !info.IsRepeatable && quest != null && quest.AllSteps().Any(x =>
                    x.Sequence.Sequence >= sequence && x.Step.InteractionType == EInteractionType.SinglePlayerDuty &&
                    !bossMod.CanRunQuestBattle(id, x.Step.SinglePlayerDutyOptions));
                if (locked && !accepted && (blocked != null || manualBattle))
                {
                    lockedReason ??= _LF("Not unlocked yet (unlock quest: {0}). {1}", unlockName,
                        manualBattle ? _LF("{0} has a quest battle that can't run automatically; do it manually.", info.Name) : blocked!);
                    continue;
                }

                if (manualBattle)
                    blocked = _LF("Do dailies stopped: the rank-up quest {0} has a quest battle that cannot run automatically. Complete it manually, then start dailies again.", info.Name);
                if (blocked == null && StopsBeforeStory(byHand, info.IsRepeatable, accepted || (ready && hasJob)))
                    blocked = _LF("Do dailies stopped before {0}: unlock and rank-up quests are set to be played by hand on the Stopping page. Play it yourself, then start dailies again.", info.Name);
                entries.Add(new(id, society, info.IsRepeatable, accepted, ready && hasJob, info.AlliedSocietyRank,
                    sequence, target?.TerritoryId ?? 0, target?.Position, craftReady, blocked,
                    current?.Quest.Id == id && accepted && quest != null && questFunctions.KeepDaily(quest, sequence),
                    info.IsRepeatable && info.AlliedSocietyRank == newRank, workLeft));
            }

            if (locked && entries.Count == added && lockedReason != null)
                societyReasons[society] = lockedReason;
        }

        return entries;
    }

    private int DoneToday(EAlliedSociety society) => questData.GetAllByAlliedSociety(society)
        .Count(x => x.QuestId is QuestId id && questFunctions.IsDailyAlliedSocietyQuest(id) && questFunctions.IsPriorityQuestDone(id));

    public DailiesPlan.Outlook? Preview(IReadOnlyList<EAlliedSociety> societies, Dictionary<EAlliedSociety, string> societyReasons)
    {
        if (!clientState.IsLoggedIn || societies.Count == 0)
            return null;

        List<EAlliedSociety> distinct = [.. societies.Distinct()];
        return new DailiesPlan(distinct, configuration.Dailies.ArrLimits, DoneToday)
            .Preview(Entries(distinct, null, societyReasons), (int)questFunctions.SocietyAllowances, RepRoom(distinct));
    }

    // Past the rank's reputation cap a daily gives nothing until the rank-up quest is done.
    private Dictionary<EAlliedSociety, int> RepRoom(IEnumerable<EAlliedSociety> societies)
    {
        Dictionary<EAlliedSociety, int> room = [];
        foreach (EAlliedSociety society in societies.Distinct())
        {
            List<QuestInfo> quests = questData.GetAllByAlliedSociety(society);
            if (quests.Where(x => !x.IsRepeatable).All(x => questFunctions.IsQuestComplete(x.QuestId)))
                continue;

            (_, ushort current, ushort needed) = questFunctions.GetRankAndReputation(society);
            List<QuestInfo> dailies = [.. quests.Where(x => x.IsRepeatable)];
            int pending = dailies.Where(x => questFunctions.IsQuestAccepted(x.QuestId)).Sum(x => x.SocietyRepValue);
            int perDaily = dailies.Where(x => questFunctions.IsReadyToAcceptQuest(x.QuestId, ignoreLevel: true))
                .Select(x => (int)x.SocietyRepValue).DefaultIfEmpty(0).Max();
            room[society] = DailiesNeeded(needed, current, pending, perDaily);
        }

        return room;
    }

    internal static int DailiesNeeded(int needed, int current, int pending, int perDaily) =>
        needed == 0 || perDaily == 0 ? int.MaxValue : Math.Max(0, needed - current - pending + perDaily - 1) / perDaily;

    public string LastResult { get; private set; } = "";

    public void Accepted(ElementId id) => _plan?.Accepted(id);
    public void Completed(ElementId id) => _plan?.Complete(id);

    internal static string UnlockReason(string name, IReadOnlyCollection<string>? missing) =>
        missing is { Count: > 0 }
            ? _LF("Not unlocked yet (unlock quest: {0}). {1}", name, string.Join(". ", missing))
            : _LF("Not unlocked yet (unlock quest: {0}); it can't be accepted yet.", name);

    internal static string? GetBlockReason(Quest? quest, QuestInfo info, bool accepted, bool hasJob,
        bool needsPlayer = false) =>
        quest == null ? _LF("No quest path for {0}.", info.Name) :
        quest.Root.Disabled ? _LF("{0} has a disabled quest path; complete it manually.", info.Name) :
        needsPlayer ? _LF("{0} has a step Questionable can't do on its own; complete it manually.", info.Name) :
        !accepted && !hasJob ? _LF("No suitable job at level {0} for {1}.", info.Level, info.Name) : null;

    public EDailiesFailure Fail(ElementId id, string reason)
    {
        EDailiesFailure result = _plan?.Fail(id, reason) ?? EDailiesFailure.Stop;
        string name = questData.GetQuestInfo(id).Name;
        if (result == EDailiesFailure.Retry)
            chatGui.Print(_LF("Do dailies: retrying {0} once. {1}", name, reason), CommandHandler.MessageTag, CommandHandler.TagColor);
        else if (result == EDailiesFailure.Skip)
            chatGui.Print(_plan?.WasAccepted(id) == true
                ? _LF("Do dailies: leaving {0} unfinished and continuing. {1}", name, reason)
                : _LF("Do dailies: skipping {0} before accepting it. {1}", name, reason),
                CommandHandler.MessageTag, CommandHandler.TagColor);
        return result;
    }

    public void Finish(bool completed)
    {
        DailiesPlan? plan = _plan;
        _plan = null;
        if (plan == null)
            return;
        LastResult = plan.Result(completed, _societyReasons);
        string status = completed ? _L("finished") : _L("stopped");
        chatGui.Print(_LF("Do dailies {0}: {1} dailies and {2} unlock or rank-up quests completed; {3} left unfinished; {4} not accepted.",
            status, plan.FinishedDailies, plan.FinishedStories, plan.Unfinished, plan.Blocked.Count),
            CommandHandler.MessageTag, CommandHandler.TagColor);
        foreach ((QuestId id, string reason) in plan.Skipped)
            chatGui.Print(_LF("{0}: {1}", questData.GetQuestInfo(id).Name, reason), CommandHandler.MessageTag, CommandHandler.TagColor);
        foreach ((QuestId id, string reason) in plan.Blocked)
            chatGui.Print(_LF("Not accepted - {0}: {1}", questData.GetQuestInfo(id).Name, reason),
                CommandHandler.MessageTag, CommandHandler.TagColor);
        foreach ((EAlliedSociety society, string reason) in _societyReasons)
            chatGui.Print(_LF("{0}: {1}", society, reason), CommandHandler.MessageTag, CommandHandler.TagColor);
        logger.LogInformation("Dailies {Status}: {Dailies} dailies, {Stories} rank-ups, {Skipped} skipped, {Blocked} not accepted",
            status, plan.FinishedDailies, plan.FinishedStories, plan.Skipped.Count, plan.Blocked.Count);
    }

    internal static bool StopsBeforeStory(bool byHand, bool daily, bool next) => byHand && !daily && next;

    // Without a cap one A Realm Reborn society takes all 12 allowances.
    internal const int ArrDailies = 3;

    internal static bool IsArr(EAlliedSociety society) => society is >= EAlliedSociety.Amaljaa and <= EAlliedSociety.Ixal;

    internal static int Room(EAlliedSociety society, int accepted, IReadOnlyDictionary<EAlliedSociety, int>? limits = null) =>
        IsArr(society) ? Math.Max(0, (limits?.GetValueOrDefault(society, ArrDailies) ?? ArrDailies) - accepted) : int.MaxValue;

    internal static List<QuestId> Plan(IReadOnlyList<EAlliedSociety> societies,
        Func<EAlliedSociety, IEnumerable<(QuestId Id, EAlliedSocietyRank Rank)>> dailies,
        Func<QuestId, bool> canAccept, int allowances, Func<EAlliedSociety, int>? room = null)
    {
        List<QuestId> picked = [];
        foreach (EAlliedSociety society in societies.Distinct())
        {
            int left = room?.Invoke(society) ?? int.MaxValue;
            foreach ((QuestId id, _) in dailies(society).OrderByDescending(x => x.Rank))
            {
                if (picked.Count >= allowances)
                    return picked;
                if (left <= 0)
                    break;
                if (!picked.Contains(id) && canAccept(id))
                {
                    picked.Add(id);
                    left--;
                }
            }
        }

        return picked;
    }

}
