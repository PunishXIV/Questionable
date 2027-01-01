using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class QuestLookAhead(
    QuestController questController,
    QuestFunctions questFunctions,
    GameFunctions gameFunctions,
    IQuestCatalog catalog,
    IQuestGameState gameState,
    ClassJobUtils classJobUtils,
    StoryCatchUp storyCatchUp,
    TerritoryData territoryData,
    ShopData shopData,
    TomestoneShopData tomestoneShopData,
    AutoDutyProvider autoDuty,
    AutoDutyIpc autoDutyIpc,
    ArtisanIpc artisanIpc,
    FeeshIpc feeshIpc,
    GatherChillIpc gatherChillIpc,
    KnightshopperIpc knightshopperIpc,
    Configuration configuration,
    IChatGui chatGui)
{
    internal enum EGap { Level, ItemLevel, Job, Plugin, Duty, Items, Bags, Journal }

    internal sealed record Gap(EGap Kind, string Key, string Text, bool Fixable = false);

    internal const int MaxQuests = 10;
    private const long CheckEveryMs = 5000;
    private readonly HashSet<(ulong? Character, EGap Kind, string Key)> _told = [];
    private ILookup<ElementId, QuestInfo>? _storyAfter;
    private long _nextCheck;

    public IReadOnlyList<Gap> Gaps { get; private set; } = [];
    public bool IsActive => questController.AutomationType != QuestController.EAutomationType.Manual;

    public void Update()
    {
        if (Environment.TickCount64 < _nextCheck)
            return;
        _nextCheck = Environment.TickCount64 + CheckEveryMs;

        if (questController.IsDailiesRun)
        {
            Gaps = [];
            return;
        }

        if (!gameState.HasPlayer || storyCatchUp.StoryGear() is not { } gear)
            return;

        List<Quest> coming = ComingQuests(gear);
        List<Gap> gaps = FindGaps(coming, TooLowQuest(coming, gear), gear);
        // A plugin that is reloading doesn't answer either, so only a gap seen twice is told.
        foreach (Gap gap in gaps.Where(x => IsActive && x.Kind is EGap.Job or EGap.Plugin or EGap.Duty &&
                                            Gaps.Any(y => y.Kind == x.Kind && string.Equals(y.Key, x.Key, StringComparison.Ordinal))))
        {
            if (_told.Add((CharacterRun.CurrentId, gap.Kind, gap.Key)))
                chatGui.Print(gap.Text, CommandHandler.MessageTag, CommandHandler.TagColor);
        }

        Gaps = gaps;
    }

    private IEnumerable<Quest> ListedQuests() => questController.PriorityManager.Quests.Where(x =>
        !questController.PriorityManager.IsAcceptOnly(x.Id) && !SetAsideQuests.All.ContainsKey(x.Id));

    internal static int LevelFor(IQuestInfo info, int storyLevel, IQuestGameState state) =>
        info.IsMainScenarioQuest ? storyLevel : info.ClassJobs.Select(state.GetClassJobLevel).DefaultIfEmpty(state.CurrentLevel).Max();

    private bool CanStart(Quest quest, ElementId? after, int level) =>
        questFunctions.IsQuestAccepted(quest.Id) ||
        (after == null
            ? questFunctions.IsReadyToAcceptQuest(quest.Id)
            : level >= quest.Info.Level && !questFunctions.IsQuestLocked(quest.Id, after).isLocked);

    // The story levels its own job on the way, other jobs stay too low until the player levels them.
    private Quest? TooLowQuest(List<Quest> coming, StoryCatchUp.Gear gear) =>
        questController.PriorityManager.IsSingleRun
            ? null
            : ListedQuests().FirstOrDefault(x => x.Info.ClassJobs.Count > 0 &&
                                                 !x.Info.ClassJobs.Contains(gear.SwitchTo ?? (Job)gameState.CurrentClassJobId) &&
                                                 !coming.Contains(x) && !questFunctions.IsPriorityQuestDone(x.Id) &&
                                                 LevelFor(x.Info, gear.Level, gameState) < x.Info.Level);

    private List<Quest> ComingQuests(StoryCatchUp.Gear gear)
    {
        Quest? started = questController.StartedQuest?.Quest;
        if (questController.PriorityManager.IsSingleRun)
            return started == null ? [] : [started];

        _storyAfter ??= StoryAfter(catalog.MainScenarioQuests);
        Configuration.StopConfiguration stop = configuration.Stop;
        return Coming(started, ListedQuests(), (quest, after) => CanStart(quest, after, LevelFor(quest.Info, gear.Level, gameState)),
            StoryQuest(), _storyAfter,
            id => !SetAsideQuests.All.ContainsKey(id) && !questFunctions.IsQuestUnobtainable(id) &&
                  catalog.TryGetQuest(id, out Quest? quest) ? quest : null,
            questFunctions.IsPriorityQuestDone,
            id => stop.Enabled && (stop.QuestsToStopAfter.Contains(id) || stop.QuestsToStopWhenAccepted.Contains(id)),
            quest => StepsLeft(quest).Any(x => x.InteractionType == EInteractionType.Duty));
    }

    private ElementId? StoryQuest() =>
        questFunctions.GetMainScenarioQuestId().Item1.CurrentQuest is QuestId { Value: not 0 } id
            ? id
            : questFunctions.GetMainScenarioQuest().Item1.CurrentQuest;

    internal static ILookup<ElementId, QuestInfo> StoryAfter(IEnumerable<QuestInfo> story) =>
        story.SelectMany(x => x.PreviousQuests.Select(y => (Previous: (ElementId)y.QuestId, Next: x)))
            .ToLookup(x => x.Previous, x => x.Next);

    internal static List<Quest> Coming(Quest? started, IEnumerable<Quest> priority, Func<Quest, ElementId?, bool> canStart, ElementId? story,
        ILookup<ElementId, QuestInfo> storyAfter, Func<ElementId, Quest?> find, Func<ElementId, bool> isDone,
        Func<ElementId, bool> isStop, Func<Quest, bool> hasDuty)
    {
        List<Quest> coming = [];

        bool Take(Quest quest)
        {
            if (!coming.Contains(quest))
                coming.Add(quest);
            return coming.Count < MaxQuests && !isStop(quest.Id);
        }

        bool IsMet(PreviousQuestInfo previous) =>
            isDone(previous.QuestId) || coming.Exists(x => x.Id.Equals(previous.QuestId));

        if (started != null && !Take(started))
            return coming;

        foreach (Quest quest in priority.Where(x => !isDone(x.Id)))
        {
            ElementId? after = coming.Find(x => quest.Info.PreviousQuests.Exists(y => x.Id.Equals(y.QuestId)))?.Id;
            if (canStart(quest, after) && !Take(quest))
                return coming;
        }

        Queue<ElementId> queue = new(story == null ? [] : [story]);
        HashSet<ElementId> queued = [.. queue];
        while (queue.TryDequeue(out ElementId? id))
        {
            if (!isDone(id) && (find(id) is not { } quest || !Take(quest) || hasDuty(quest)))
                return coming;

            foreach (QuestInfo next in storyAfter[id])
            {
                bool met = next.PreviousQuestJoin == EQuestJoin.All
                    ? next.PreviousQuests.TrueForAll(IsMet)
                    : next.PreviousQuests.Exists(IsMet);
                if (met && !isDone(next.QuestId) && queued.Add(next.QuestId))
                    queue.Enqueue(next.QuestId);
            }
        }

        return coming;
    }

    private IEnumerable<QuestStep> StepsLeft(Quest quest)
    {
        byte sequence = questFunctions.IsQuestAccepted(quest.Id) ? questFunctions.GetQuestSequence(quest.Id) : (byte)0;
        return quest.AllSequences().Where(x => x.Sequence >= sequence).SelectMany(x => x.Steps).Where(x => !x.Disabled);
    }

    private List<Gap> FindGaps(List<Quest> coming, Quest? tooLow, StoryCatchUp.Gear gear)
    {
        List<Gap> gaps = [];

        void Add(EGap kind, string key, int away, string text, bool fixable = false)
        {
            if (gaps.Exists(x => x.Kind == kind && string.Equals(x.Key, key, StringComparison.Ordinal)))
                return;
            gaps.Add(new(kind, key, away switch
            {
                0 => text,
                1 => _LF("Next quest: {0}", text),
                _ => _LF("In {0} quests: {1}", away, text),
            }, fixable));
        }

        if (coming.Count > 0 && !questFunctions.IsQuestAccepted(coming[0].Id) && IsJournalFull())
            Add(EGap.Journal, "", 0, _L("Your quest journal is full, so you can't take on the next quest"));
        int freeSlots = Inventory.FreeSlots();
        if (coming.Count(x => gameFunctions.GivesItems(x.Id)) > freeSlots)
            Add(EGap.Bags, "", 0, _LF("Free bag slots: {0}. The next quests hand out more items than that", freeSlots));

        var gearSets = classJobUtils.GetJobGearSets(combatOnly: false);
        // Levels come in on the way, so only the first quest to accept is checked for its level.
        bool levelCounts = true;
        List<Quest> quests = tooLow == null ? coming : [.. coming, tooLow];
        for (int i = 0; i < quests.Count; i++)
        {
            Quest quest = quests[i];
            int away = i == coming.Count ? 0 : i;
            levelCounts |= i == coming.Count;
            IQuestInfo info = quest.Info;
            string id = quest.Id.ToString();
            if (!questFunctions.IsQuestAccepted(quest.Id))
            {
                if (info.ClassJobs.Count > 0 && gearSets.Count > 0 && !info.ClassJobs.Contains((Job)gameState.CurrentClassJobId) &&
                    !gearSets.Any(x => info.ClassJobs.Contains(x.ClassJob)))
                    Add(EGap.Job, id, away, _LF("'{0}' needs a job like {1}, and you have no gear set for one", info.Name, info.ClassJobs[0].ToFriendlyString()));
                else if (levelCounts && LevelFor(info, gear.Level, gameState) is var level && info.Level > level)
                    Add(EGap.Level, id, away, _LF("'{0}' needs level {1} (you're level {2})", info.Name, info.Level, level),
                        storyCatchUp.Enabled && info.IsMainScenarioQuest);
            }

            foreach (QuestStep step in StepsLeft(quest))
            {
                if (MissingPlugin(step) is { } plugin)
                    Add(EGap.Plugin, plugin, away, _LF("{0} is needed for '{1}', and it isn't answering", plugin, info.Name));
                else if (step is { InteractionType: EInteractionType.Duty, DutyOptions: { LowPriority: false } options } &&
                         territoryData.TryGetCfc(options.ContentFinderConditionId, out TerritoryData.CfcData? duty) &&
                         CheckDuty(duty, IsByHand(options) || CanRunAlone(quest, duty, options, gear), levelCounts, gear) is { } kind)
                {
                    Add(kind, duty.Id.ToString(CultureInfo.InvariantCulture), away, kind switch
                    {
                        EGap.Duty => _LF("AutoDuty can't run '{0}', so you'll have to queue for it yourself", duty.Name),
                        EGap.Level => _LF("'{0}' needs level {1} (you're level {2})", duty.Name, duty.RequiredLevel, gear.Level),
                        _ => _LF("'{0}' needs item level {1} (you have {2})", duty.Name, duty.RequiredItemLevel, gear.ItemLevel),
                    }, kind != EGap.Duty && storyCatchUp.Enabled && autoDuty.CanRunDuty(options));
                }
            }

            if (gameFunctions.MissingItems(quest.Id) is { Length: > 0 } items)
                Add(EGap.Items, id, away, _LF("'{0}' still needs: {1}", info.Name, items));

            levelCounts &= questFunctions.IsQuestAccepted(quest.Id);
        }

        return gaps;
    }

    internal static EGap? CheckDuty(TerritoryData.CfcData duty, bool canRun, bool levelCounts, StoryCatchUp.Gear gear) =>
        !canRun ? EGap.Duty
        : levelCounts && duty.RequiredLevel > gear.Level ? EGap.Level
        : duty.RequiredItemLevel > gear.ItemLevel ? EGap.ItemLevel
        : null;

    private bool IsByHand(DutyOptions options) =>
        !configuration.Duties.RunInstancedContentWithAutoDuty ||
        configuration.Duties.BlacklistedDutyCfcIds.Contains(options.ContentFinderConditionId);

    private bool CanRunAlone(Quest quest, TerritoryData.CfcData duty, DutyOptions options, StoryCatchUp.Gear gear) =>
        autoDuty.CanRunDuty(options) &&
        (territoryData.HasDutySupport(duty.Id) || duty.ContentType == EContentType.Variant ||
         configuration.Duties.RunUnsynced && options.CanUnsync is not false &&
         Duty.RunsUnsynced(quest.Id, duty, configuration.Duties.UnsyncLevelGap, gear.Level, gear.ItemLevel));

    private string? MissingPlugin(QuestStep step)
    {
        if (step.RequiredCurrentJob.Count > 0 || step.RequiredQuestAcceptedJob.Count > 0)
            return null;

        return step.InteractionType switch
        {
            EInteractionType.Craft when IsItemMissing(step) && artisanIpc.GetStatus() == ArtisanStatus.Unavailable => "Artisan",
            EInteractionType.PurchaseItem when IsItemMissing(step) && !knightshopperIpc.IsReady() &&
                                               Purchase.IsHandledByKnightshopper(step, shopData, tomestoneShopData) => "Knightshopper",
            EInteractionType.Fish when IsGatherMissing(step) && !feeshIpc.IsAvailable() => "Feesh (WahTools)",
            EInteractionType.Gather when IsGatherMissing(step) && !gatherChillIpc.IsAvailable() => "Gather & Chill",
            EInteractionType.Duty when step.DutyOptions is { LowPriority: false } options && !IsByHand(options) &&
                                       !autoDutyIpc.IsAvailable() => "AutoDuty",
            _ => null,
        };
    }

    private static bool IsItemMissing(QuestStep step) =>
        step.ItemId is not { } itemId || Inventory.Count(itemId, step.ItemQuality) < (step.ItemCount ?? 1);

    private static bool IsGatherMissing(QuestStep step) =>
        step.ItemsToGather.Any(x => Inventory.Count(x.ItemId, collectables: true) < x.ItemCount);

    private static unsafe bool IsJournalFull()
    {
        QuestManager* questManager = QuestManager.Instance();
        if (questManager == null)
            return false;

        foreach (ref readonly var quest in questManager->NormalQuests)
        {
            if (quest.QuestId == 0)
                return false;
        }

        return true;
    }
}
