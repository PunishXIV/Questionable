using Dalamud.Memory;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;
using Achievement = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;

namespace Questionable.Functions;

[RegisterSingleton<IQuestGameState, GameQuestState>]
internal sealed unsafe class GameQuestState(
    AetheryteFunctions aetheryteFunctions,
    AetheryteData aetheryteData,
    AlliedSocietyQuestFunctions alliedSocietyQuests,
    IClientState clientState,
    IObjectTable objectTable,
    IDataManager dataManager,
    GameGuiAdapter gameGui,
    GameFunctions gameFunctions,
    QuestGameData questGameData,
    ClassJobUtils classJobUtils) : IQuestGameState
{
    private const int TurnInIcon = 71025;

    public bool HasQuestManager => QuestManager.Instance() != null;
    public bool IsQuestAccepted(ushort questId) => QuestManager.Instance()->IsQuestAccepted(questId);
    public bool IsQuestComplete(ushort questId) => QuestManager.IsQuestComplete(questId);
    public byte GetQuestSequence(ushort questId) => QuestManager.GetQuestSequence(questId);

    public QuestProgressInfo? GetQuestProgress(ushort questId)
    {
        QuestWork* questWork = QuestManager.Instance()->GetQuestById(questId);
        return questWork != null ? new QuestProgressInfo(*questWork) : null;
    }

    public bool IsDailyQuestCompleted(ushort questId) => QuestManager.Instance()->IsDailyQuestCompleted(questId);
    public uint SocietyAllowances => QuestManager.Instance()->GetBeastTribeAllowance();

    private CacheUtils.CachedValue<IReadOnlyList<(ushort Id, ushort Phase)>> _festivals = new(ttlSeconds: 1);

    private IReadOnlyList<(ushort Id, ushort Phase)> _lastFestivals = [];

    public IReadOnlyList<(ushort Id, ushort Phase)> ActiveFestivals => _festivals.Get(ReadFestivals);

    // Indoor zones report no festivals even while an event runs.
    private IReadOnlyList<(ushort Id, ushort Phase)> ReadFestivals()
    {
        GameMain* gameMain = GameMain.Instance();
        if (gameMain == null)
            return _lastFestivals;
        List<(ushort, ushort)> festivals = [];
        foreach (GameMain.Festival festival in gameMain->ActiveFestivals)
        {
            if (festival.Id != 0)
                festivals.Add((festival.Id, festival.Phase));
        }

        if (festivals.Count == 0)
            return _lastFestivals;
        return _lastFestivals = festivals;
    }

    public IReadOnlyList<ushort> TrackedQuestIds
    {
        get
        {
            QuestManager* questManager = QuestManager.Instance();
            if (questManager == null)
                return [];

            List<ushort> tracked = [];
            for (int i = questManager->TrackedQuests.Length - 1; i >= 0; --i)
            {
                TrackingWork trackedQuest = questManager->TrackedQuests[i];
                if (trackedQuest.QuestType == 1)
                    tracked.Add(questManager->NormalQuests[trackedQuest.Index].QuestId);
            }

            return tracked;
        }
    }

    public IReadOnlyList<(ushort QuestId, byte Sequence, bool IsHidden)> NormalQuests
    {
        get
        {
            QuestManager* questManager = QuestManager.Instance();
            if (questManager == null)
                return [];

            List<(ushort, byte, bool)> quests = [];
            foreach (QuestWork questWork in questManager->NormalQuests)
            {
                if (questWork.QuestId != 0)
                    quests.Add((questWork.QuestId, questWork.Sequence, questWork.IsHidden));
            }

            return quests;
        }
    }

    private readonly Dictionary<ushort, uint> _questIcons = [];

    public bool IsReadyToTurnIn(ushort questId)
    {
        // The game rebuilds this list after every quest change; an icon is 0 until that's done.
        foreach (ref readonly QuestTodoList.TrackedQuest quest in UIState.Instance()->QuestTodoList.Todo.TrackedQuests.AsSpan())
        {
            _questIcons[quest.QuestId] = LastIcon(_questIcons.GetValueOrDefault(quest.QuestId), quest.IconId);
        }

        return _questIcons.GetValueOrDefault(questId) == TurnInIcon;
    }

    // On a job that can't do the quest the icon is 7103x, finished or not (1494, 1495).
    internal static uint LastIcon(uint known, uint current) => current is 0 or >= 71030 and < 71040 ? known : current;

    private readonly Dictionary<ushort, IReadOnlyList<(uint ItemId, uint Count)>> _collectGoals = [];

    public IReadOnlyList<(uint ItemId, uint Count)> CollectGoals(ushort questId)
    {
        if (_collectGoals.TryGetValue(questId, out var goals))
            return goals;

        goals = questGameData.FindByQuestId(questId) is { } quest && questGameData.LoadScript(quest, out _) is { } script
            ? [.. CollectGoal.Read(script)
                .Select(x => (ItemId: QuestSymbols.From(quest).Value(x.Item) ?? 0, x.Count))
                .Where(x => x.ItemId != 0)]
            : [];
        _collectGoals[questId] = goals;
        return goals;
    }

    public int ItemCount(uint itemId) => Inventory.Count(itemId);

    public bool HasCraftMaterials(uint itemId)
    {
        if (dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup)
            return false;

        foreach (RowRef<Recipe> recipeRef in lookup.ByCrafter())
        {
            if (recipeRef.RowId == 0 || recipeRef.ValueNullable is not { } recipe)
                continue;

            // The first six slots are items; the last two are crystals.
            if (HasAllIngredients(
                    Enumerable.Range(0, 6).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i])),
                    x => Inventory.Count(x, equipped: true)))
                return true;
        }

        return false;
    }

    internal static bool HasAllIngredients(IEnumerable<(uint Item, int Amount)> ingredients, Func<uint, int> owned)
    {
        List<(uint Item, int Amount)> needed = [.. ingredients.Where(x => x.Item != 0 && x.Amount > 0)];
        return needed.Count > 0 && needed.TrueForAll(x => owned(x.Item) >= x.Amount);
    }

    public short CurrentLevel => PlayerState.Instance()->CurrentLevel;
    public short StoryLevel => classJobUtils.StoryJobToSwitchTo()?.Level() ?? CurrentLevel;
    public short MaxLevel => PlayerState.Instance()->MaxLevel;
    public byte CurrentClassJobId => PlayerState.Instance()->CurrentClassJobId;
    public IReadOnlyList<short> ClassJobLevels =>
        PlayerState.Instance() is var playerState && playerState != null ? playerState->ClassJobLevels.ToArray() : [];

    public short GetClassJobLevel(Job classJob) => classJob.Level();

    public byte MaxExpansion => PlayerState.Instance()->MaxExpansion;
    public byte FirstClass => PlayerState.Instance()->FirstClass;
    public byte GrandCompany => PlayerState.Instance()->GrandCompany;
    public byte GrandCompanyRank => PlayerState.Instance()->GetGrandCompanyRank();
    public byte DeliveryLevel => PlayerState.Instance()->DeliveryLevel;
    public byte GetAlliedSocietyRank(byte alliedSociety) => PlayerState.Instance()->GetBeastTribeRank(alliedSociety);
    public ushort GetReputation(byte alliedSociety) => PlayerState.Instance()->GetBeastTribeCurrentReputation(alliedSociety);
    public ushort GetNeededReputation(byte alliedSociety) => PlayerState.Instance()->GetBeastTribeNeededReputation(alliedSociety);

    public IReadOnlyCollection<QuestId> GetAvailableSocietyQuests(EAlliedSociety alliedSociety) =>
        alliedSocietyQuests.GetAvailableQuests(alliedSociety);

    public bool HasRetainers => RetainerManager.Instance()->MaxRetainerEntitlement != 0;
    public bool IsInstanceContentCompleted(ushort instanceContentId) => UIState.IsInstanceContentCompleted(instanceContentId);

    public bool IsFestivalActive(ushort festivalId, ushort? phase) =>
        ActiveFestivals.Any(x => x.Id == festivalId && (phase == null || x.Phase == phase));

    public bool IsAetheryteUnlocked(EAetheryteLocation aetheryte) => aetheryteFunctions.IsAetheryteUnlocked(aetheryte);
    public bool IsTeleportUnlocked => aetheryteFunctions.IsTeleportUnlocked();
    public int Gil => InventoryManager.Instance()->GetItemCountInContainer(1, InventoryType.Currency);
    public int CompanySeals => (int)InventoryManager.Instance()->GetCompanySeals(PlayerState.Instance()->GrandCompany);

    public IReadOnlyDictionary<uint, uint>? TeleportCosts
    {
        get
        {
            Telepo* telepo = Telepo.Instance();
            if (telepo == null)
                return null;

            Dictionary<uint, uint> costs = [];
            foreach (TeleportInfo info in telepo->TeleportList)
                costs.TryAdd(info.AetheryteId, info.GilCost);
            return costs;
        }
    }

    public IReadOnlyList<EAetheryteLocation> AetherytesIn(uint territoryId) => _aetherytesByTerritory.Value[territoryId].ToList();

    private readonly Lazy<ILookup<uint, EAetheryteLocation>> _aetherytesByTerritory = new(() => aetheryteData.TerritoryIds
        .Where(x => !x.Key.IsAethernetShard())
        .ToLookup(x => x.Value, x => x.Key));

    public uint RegionOf(uint territoryId) =>
        dataManager.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(territoryId)?.PlaceNameRegion.RowId is { } region and > 0
            ? region
            : territoryId;

    public uint TerritoryType => clientState.TerritoryType;
    public bool HasPlayer => objectTable[0] != null;

    public bool IsCarrying => gameFunctions.IsMountOrSprintBlocked();

    public ushort CurrentMountId
    {
        get
        {
            BattleChara* battleChara = (BattleChara*)(objectTable[0]?.Address ?? 0);
            return battleChara != null ? battleChara->Mount.MountId : (ushort)0;
        }
    }

    public ScenarioGuide ReadScenarioGuide()
    {
        AgentScenarioTree* scenarioTree = AgentScenarioTree.Instance();
        if (scenarioTree == null)
            return new(EScenarioGuideState.Missing);
        if (scenarioTree->Data == null)
            return new(EScenarioGuideState.Loading);
        return new(EScenarioGuideState.Ready, scenarioTree->Data->MainScenarioQuestIds[0]);
    }

    public ushort? NewGamePlusQuestId => ReadRedoHud(gameGui, 46);

    // redoHud+44 is the chapter, +46 the quest.
    internal static ushort? ReadRedoHud(GameGuiAdapter gameGui, int offset)
    {
        AgentInterface* questRedoHud = AgentModule.Instance()->GetAgentByInternalId(AgentId.QuestRedoHud);
        if (questRedoHud == null || !questRedoHud->IsAgentActive())
            return null;

        if (gameGui.TryGetAddonByName<AtkUnitBase>("QuestRedoHud", out AtkUnitBase* addon) &&
            addon->AtkValuesCount == 4 &&
            // 0 active, 1 paused, 2 before e.g. 'Alzadaal's Legacy', 3 /ng+ open, 4 suspended or just turned in.
            addon->AtkValues[0].UInt is 0 or 2 or 3 or 4)
            return MemoryHelper.Read<ushort>((nint)questRedoHud + offset);

        return null;
    }

    public byte ChocoboRacingRank
    {
        get
        {
            // The game only loads the rank for the Gold Saucer window and racing NPCs; until then it reads 0 (576).
            RaceChocoboManager* manager = RaceChocoboManager.Instance();
            if (HasPlayer && manager->State == RaceChocoboManager.RaceChocoboState.Invalid)
                manager->RequestParameters();

            return manager->Rank;
        }
    }

    // Retiring takes rank 40 and leaves no chocobo to read it from; 9579-9596 are the retired registration forms.
    public bool HasRetiredChocobo => Enumerable.Range(9579, 18).Any(x => Inventory.Count((uint)x) > 0);

    public byte? DomanEnclaveMilestone
    {
        get
        {
            DomanEnclaveManager* enclave = DomanEnclaveManager.Instance();
            return enclave->IsLoaded ? enclave->State.CurrentMilestone : null;
        }
    }

    public uint GetCurrencyCount(uint itemId) => CurrencyManager.Instance()->GetItemCount(itemId);

    public byte GetDeliveryRank(byte npcRowId)
    {
        Span<byte> ranks = SatisfactionSupplyManager.Instance()->SatisfactionRanks;
        return npcRowId >= 1 && npcRowId <= ranks.Length ? ranks[npcRowId - 1] : (byte)0;
    }

    public bool IsAchievementComplete(int[] achievementIds)
    {
        if (HasPlayer && Achievement.Instance()->State == Achievement.AchievementState.Invalid)
            Achievement.Instance()->RequestCompletedAchievements();

        return achievementIds.All(x => Achievement.Instance()->IsComplete(x));
    }

    public bool IsMountUnlocked(ushort mountId) => PlayerState.Instance()->IsMountUnlocked(mountId);
    public bool IsUnlockLinkUnlocked(ushort unlockLinkId) => UIState.Instance()->IsUnlockLinkUnlocked(unlockLinkId);
    public bool IsAetherCurrentUnlocked(uint aetherCurrentId) => PlayerState.Instance()->IsAetherCurrentUnlocked(aetherCurrentId);
    public string AchievementName(int achievementId) => _T<Lumina.Excel.Sheets.Achievement>((uint)achievementId);
    public string MountName(ushort mountId) => _T<Mount>(mountId);
    public string QuestName(ushort questId) => _T<Lumina.Excel.Sheets.Quest>(questId + 65536u);
}
