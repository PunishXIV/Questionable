using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Interactions;

[RegisterSingleton]
internal sealed class StoryCatchUp(
    AutoDutyProvider autoDuty,
    TerritoryData territoryData,
    GameFunctions gameFunctions,
    TomestoneShopData tomestoneShopData,
    GearStatsCalculator gearStats,
    ClassJobUtils classJobUtils,
    Configuration configuration,
    IDataManager dataManager,
    IChatGui chatGui,
    ILogger<StoryCatchUp> logger)
{
    private const int MaxRunsWithoutGain = 5;
    private const int EarSlot = 8, NeckSlot = 9, WristSlot = 10, RingSlot = 11, OtherRingSlot = 12;
    private readonly Dictionary<uint, int> _boughtAt = [];
    private readonly Dictionary<uint, (int Runs, int ItemLevel, int Tomestones)> _gearRuns = [];
    private static readonly HashSet<(ulong? Character, ElementId QuestId)> Failed = [];
    private ElementId? _switchedFor;
    private ElementId? _dressedFor;

    public bool Enabled => configuration.Duties.CatchUpForStory && configuration.Duties.RunInstancedContentWithAutoDuty;

    internal static TerritoryData.CfcData? PickDungeon(IEnumerable<TerritoryData.CfcData> duties, int playerLevel,
        Func<uint, bool> hasSupport, Func<uint, bool> hasPath, int? itemLevel = null) =>
        duties
            .Where(x => x.ContentType == EContentType.Dungeons && x.RequiredLevel > 0 && x.RequiredLevel <= playerLevel &&
                        (itemLevel == null || x.RequiredItemLevel <= itemLevel) && hasSupport(x.Id))
            .OrderByDescending(x => x.RequiredLevel)
            .ThenByDescending(x => x.ClassJobLevelSync)
            .FirstOrDefault(x => hasPath(x.Id));

    internal sealed record Accessory(uint ItemId, int Slot, int ItemLevel);

    internal static List<uint> PickAccessories(IEnumerable<Accessory> offered, Func<int, int> wornLevel) =>
        offered.GroupBy(x => x.Slot)
            .Select(x => x.MaxBy(y => y.ItemLevel)!)
            .Where(x => x.ItemLevel > wornLevel(x.Slot))
            .Select(x => x.ItemId)
            .ToList();

    internal static bool Gained(int itemLevel, int lastItemLevel, bool upgradesLeft, int tomestones, int lastTomestones) =>
        itemLevel > lastItemLevel || upgradesLeft && tomestones > lastTomestones;

    internal sealed record Gear(Job? SwitchTo, int Level, int ItemLevel);

    internal Gear? StoryGear(bool canSwitch = true)
    {
        if (canSwitch && classJobUtils.StoryJobToSwitchTo() is { } job)
            return new(job, job.Level(), classJobUtils.GetJobGearSets()
                .Where(x => x.ClassJob == job).Select(x => (int)x.ItemLevel).DefaultIfEmpty().Max());

        return Duty.StartAutoDutyExecutor.GetPlayerLevel() is { } level and > 0 && ItemLevel() is { } itemLevel
            ? new(null, level, itemLevel)
            : null;
    }

    public List<ITask>? CatchUp(TerritoryData.CfcData duty, int level, ITask end)
    {
        if (duty.RequiredLevel > level)
            return LevelRun(_LF("'{0}' needs level {1} (you're level {2})", duty.Name, duty.RequiredLevel, level),
                level) is { } run
                ? [.. run, end]
                : null;

        return ItemLevel() is { } itemLevel && duty.RequiredItemLevel > itemLevel
            ? GearUp(duty, level, itemLevel, end)
            : null;
    }

    public List<ITask>? LevelRun(string reason, int playerLevel)
    {
        if (PickDungeon(territoryData.AllCfcs, playerLevel,
                x => territoryData.HasDutySupport(x) && IsUnlocked(x), autoDuty.HasPath, ItemLevel()) is not { } dungeon)
        {
            logger.LogInformation("No dungeon to level in at level {Level}", playerLevel);
            return null;
        }

        chatGui.Print(_LF("{0}: running '{1}' with AutoDuty to catch up.", reason, dungeon.Name),
            CommandHandler.MessageTag, CommandHandler.TagColor);
        return [new Duty.StartAutoDutyTask(dungeon.Id, Duty.Mode.Support), new EquipRecommended.EquipTask()];
    }

    // AutoDuty keeps clicking forever on a duty that Duty Support doesn't list yet.
    private bool IsUnlocked(uint cfcId) =>
        gameFunctions.CfcToContentId.TryGetValue(cfcId, out uint contentId) && UIState.IsInstanceContentUnlocked(contentId);

    private List<ITask>? GearUp(TerritoryData.CfcData duty, int playerLevel, short itemLevel, ITask end)
    {
        string reason = _LF("'{0}' needs item level {1} (you have {2})", duty.Name, duty.RequiredItemLevel, itemLevel);
        int tomestones = Tomestones();
        List<ITask> buys = AccessoryBuys(playerLevel);
        if (buys.Count > 0 && _boughtAt.GetValueOrDefault(duty.Id, -1) != tomestones)
        {
            _boughtAt[duty.Id] = tomestones;
            chatGui.Print(_LF("{0}: buying {1} accessories with tomestones.", reason, buys.Count),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return [.. buys, new EquipRecommended.EquipTask(), end];
        }

        (int runs, int lastItemLevel, int lastTomestones) = _gearRuns.GetValueOrDefault(duty.Id, (0, itemLevel, tomestones));
        if (Gained(itemLevel, lastItemLevel, buys.Count > 0, tomestones, lastTomestones))
            runs = 0;
        if (runs >= MaxRunsWithoutGain)
            return null;

        if (LevelRun(reason, playerLevel) is not { } run)
            return null;

        _gearRuns[duty.Id] = (runs + 1, itemLevel, tomestones);
        return [.. run, end];
    }

    public short? ItemLevel() => Duty.StartAutoDutyExecutor.GetItemLevel(gearStats);

    private unsafe int Tomestones()
    {
        InventoryManager* inventory = InventoryManager.Instance();
        return inventory == null
            ? 0
            : dataManager.GetExcelSheet<TomestonesItem>()
                .Where(x => x.Item.RowId != 0)
                .Sum(x => inventory->GetInventoryItemCount(x.Item.RowId));
    }

    private unsafe List<ITask> AccessoryBuys(int playerLevel)
    {
        Job job = (Job)PlayerState.Instance()->CurrentClassJobId;
        InventoryContainer* equipped = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        if (equipped == null)
            return [];

        var items = dataManager.GetExcelSheet<Item>();
        List<Accessory> offered = [];
        foreach (uint itemId in tomestoneShopData.Items)
        {
            if (items.GetRowOrDefault(itemId) is not { } item || item.LevelEquip > playerLevel ||
                item.ClassJobCategory.RowId == 0 || !item.ClassJobCategory.Value.IsJobInCategory(job) ||
                AccessorySlot(item) is not { } slot)
                continue;
            offered.Add(new(itemId, slot, (int)item.LevelItem.RowId));
        }

        int WornLevel(int slot)
        {
            int Level(int i) => equipped->Items[i].ItemId is var id and not 0
                ? (int)(items.GetRowOrDefault(id)?.LevelItem.RowId ?? 0)
                : 0;
            return slot == RingSlot ? Math.Min(Level(RingSlot), Level(OtherRingSlot)) : Level(slot);
        }

        return [.. PickAccessories(offered, WornLevel)
            .Select(x => new Purchase.BuyTask(x, 1, EItemQuality.Any, Purchase.Tomestone, Optional: true))];
    }

    private static int? AccessorySlot(Item item) => item.EquipSlotCategory.ValueNullable switch
    {
        { Ears: > 0 } => EarSlot,
        { Neck: > 0 } => NeckSlot,
        { Wrists: > 0 } => WristSlot,
        { FingerL: > 0 } or { FingerR: > 0 } => RingSlot,
        _ => null,
    };

    internal sealed class BeforeAccept(
        StoryCatchUp storyCatchUp,
        AutoDutyProvider autoDuty,
        TerritoryData territoryData,
        QuestFunctions questFunctions,
        GameFunctions gameFunctions,
        ICondition condition,
        QuestPriorityManager priorityManager) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (!storyCatchUp.Enabled || !quest.Info.IsMainScenarioQuest ||
                Failed.Contains((CharacterRun.CurrentId, quest.Id)) ||
                !BetweenQuests.CanDetour(quest, step, questFunctions, condition, gameFunctions, priorityManager) ||
                storyCatchUp.StoryGear(canSwitch: !quest.Id.Equals(storyCatchUp._switchedFor)) is not { } gear)
                return [];

            TerritoryData.CfcData? duty = quest.AllSteps().Select(x => x.Step)
                .Where(x => x is { InteractionType: EInteractionType.Duty, DutyOptions.LowPriority: false } && autoDuty.CanRunDuty(x.DutyOptions))
                .Select(x => territoryData.TryGetCfc(x.DutyOptions!.ContentFinderConditionId, out TerritoryData.CfcData? cfc) ? cfc : null)
                .FirstOrDefault(x => x != null && (x.RequiredLevel > gear.Level || x.RequiredItemLevel > gear.ItemLevel));
            if (duty == null)
                return [];

            // CatchUp counts its runs here, and a job gear or repair trip in the same plan would throw that run away.
            if (gear.SwitchTo != null || !quest.Id.Equals(storyCatchUp._dressedFor))
            {
                return
                [
                    .. gear.SwitchTo is { } job ? new ITask[] { new SwitchClassJob.Task(job), new WaitAtEnd.WaitDelay() } : [],
                    new EquipRecommended.EquipTask(),
                    new Early(quest.Id, quest.Info.Name, Dressed: true),
                ];
            }

            storyCatchUp._dressedFor = null;
            return storyCatchUp.CatchUp(duty, gear.Level, new Early(quest.Id, quest.Info.Name, Dressed: false)) ?? [];
        }
    }

    internal sealed record Early(ElementId QuestId, string Name, bool Dressed) : IOptionalGroupEnd
    {
        public bool RetryStep => true;

        public void OnFailed(Exception exception)
        {
            Failed.Add((CharacterRun.CurrentId, QuestId));
            Svc.Chat.Print(_LF("Couldn't catch up before '{0}': {1}. Carrying on with the quest.", Name,
                exception.Message.TrimEnd('.')), CommandHandler.MessageTag, CommandHandler.TagColor);
        }

        public override string ToString() => $"CatchUpEarly({QuestId})";
    }

    internal sealed class EarlyExecutor(StoryCatchUp storyCatchUp) : TaskExecutor<Early>
    {
        protected override bool Start() => true;

        public override ETaskResult Update()
        {
            // A run can make another job the lowest one, and switching every time resets the count of runs without gain.
            storyCatchUp._switchedFor = Task.QuestId;
            storyCatchUp._dressedFor = Task.Dressed ? Task.QuestId : null;
            return ETaskResult.RetryStep;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed record Replan : ITask
    {
        public override string ToString() => "CatchUpReplan";
    }

    internal sealed class ReplanExecutor : TaskExecutor<Replan>
    {
        protected override bool Start() => true;
        public override ETaskResult Update() => ETaskResult.RetryStep;
        public override bool ShouldInterruptOnDamage() => false;
    }
}
