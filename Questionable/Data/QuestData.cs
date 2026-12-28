using System.Collections.Concurrent;
using System.Collections.Immutable;
using ECommons.ExcelServices;
using Lumina.Excel.Sheets;
using Quest = Lumina.Excel.Sheets.Quest;

namespace Questionable.Data;

[RegisterSingleton]
internal sealed class QuestData
{
    public static readonly IReadOnlyList<QuestId> HardModePrimals = [new(1048), new(1157), new(1158)];

    public static readonly ImmutableDictionary<ushort, QuestPrerequisite> SpecialPrerequisites =
        new Dictionary<ushort, QuestPrerequisite>
        {
            [432] = new MountsPrerequisite(28, 29, 30, 31, 40, 43),
            [1550] = new MountsPrerequisite(75, 76, 77, 78, 90, 98, 104),
            [3200] = new MountsPrerequisite(115, 116, 133, 144, 158, 172, 182),
            [4057] = new MountsPrerequisite(189, 192, 205, 217, 226, 238, 249),
            [4795] = new MountsPrerequisite(261, 262, 293, 306, 315, 325, 332),
            [5469] = new MountsPrerequisite(345, 346, 363, 389, 407, 422, 444),
            [576] = new ChocoboRankPrerequisite(40),
            [4081] = new AchievementPrerequisite(2819),
            [3195] = new UnlockLinkPrerequisite(113),
            [2387] = new AchievementPrerequisite(1580),
            [1557] = new AchievementPrerequisite(1580),
            [3131] = new AchievementPrerequisite(1580),
            [5459] = new AchievementPrerequisite(3892, 3893, 3894),
            [3153] = new DomanEnclavePrerequisite(75),
            [4044] = new KomraProgressPrerequisite(10),
            [4045] = new KomraProgressPrerequisite(20),
            [4046] = new KomraProgressPrerequisite(30),
            [4047] = new KomraProgressPrerequisite(40),
            [4048] = new KomraProgressPrerequisite(50),
            [4049] = new KomraProgressPrerequisite(60),
            [4050] = new KomraRepeatablePrerequisite(4044, 20),
            [4051] = new KomraRepeatablePrerequisite(4046, 40),
            [4052] = new KomraRepeatablePrerequisite(4048, 60),
            [5323] = new UnlockLinkPrerequisite(541),
            [5411] = new UnlockLinkPrerequisite(540),
            [5412] = new UnlockLinkPrerequisite(540),
            [5413] = new UnlockLinkPrerequisite(540),
            [5450] = new UnlockLinkPrerequisite(595),
            [5451] = new UnlockLinkPrerequisite(595),
            [5453] = new UnlockLinkPrerequisite(595),
            [5486] = new UnlockLinkPrerequisite(636),
            [5488] = new UnlockLinkPrerequisite(636),
            [5489] = new UnlockLinkPrerequisite(636),
        }.ToImmutableDictionary();

    public static readonly IReadOnlyList<QuestId> BasicUnlocks =
    [
        new(699), // Color Your World
        new(3017), // If I Had a Glamour
        new(1431), // Rising to the Challenge
        new(1463), // Marvelously Mutable Materia
    ];

    public static readonly IReadOnlyList<QuestId> CrystalTowerQuests =
        [new(1709), new(1200), new(1201), new(1202), new(1203), new(1474), new(494), new(495)];

    internal static readonly ImmutableDictionary<Job, ImmutableList<uint>> JobToClassQuestChapterIds = new Dictionary<Job, ImmutableList<uint>>()
    {
        { Job.ADV, [] },
        { Job.GLA, [63] },
        { Job.PLD, [72, 73, 74, 75] },
        { Job.MRD, [64] },
        { Job.WAR, [76, 77, 78, 79] },
        { Job.CNJ, [65] },
        { Job.WHM, [86, 87, 88, 89] },
        { Job.ACN, [66] },
        { Job.SMN, [127, 128, 129, 130] },
        { Job.SCH, [90, 91, 92, 93] },
        { Job.PGL, [67] },
        { Job.MNK, [98, 99, 100, 101] },
        { Job.LNC, [68] },
        { Job.DRG, [102, 103, 104, 105] },
        { Job.ROG, [69] },
        { Job.NIN, [106, 107, 108, 109] },
        { Job.ARC, [70] },
        { Job.BRD, [113, 114, 115, 116] },
        { Job.THM, [71] },
        { Job.BLM, [123, 124, 125, 126] },
        { Job.DRK, [80, 81, 82, 83] },
        { Job.AST, [94, 95, 96, 97] },
        { Job.MCH, [117, 118, 119, 120] },
        { Job.SAM, [110, 111, 112] },
        { Job.RDM, [131, 132, 133] },
        { Job.BLU, [134, 135, 146, 170] },
        { Job.GNB, [84, 85] },
        { Job.DNC, [121, 122] },
        { Job.SGE, [152] },
        { Job.RPR, [153] },
        { Job.VPR, [176] },
        { Job.PCT, [177] },
        { Job.BST, [206] },
        { Job.ALC, [48, 49, 50] },
        { Job.ARM, [36, 37, 38] },
        { Job.BSM, [33, 34, 35] },
        { Job.CRP, [30, 31, 32] },
        { Job.CUL, [51, 52, 53] },
        { Job.GSM, [39, 40, 41] },
        { Job.LTW, [42, 43, 44] },
        { Job.WVR, [45, 46, 47] },
        { Job.MIN, [54, 55, 56] },
        { Job.BTN, [57, 58, 59] },
        { Job.FSH, [60, 61, 62] },
    }.ToImmutableDictionary();

    public static readonly IReadOnlyList<ElementId> DeliveryMoogleQuests = (
        (ushort[])[
            1481, 1483, 1482, 1484, 1531, 1532, 1533, 1485, 33, 1571, 36, 1573, 1570, 1576, 1577, 241, 242, 1574, 1572, 1575, 243, 244, 240, 496, 362,
            804, 805, 807,
            1210,
            1204,
        ]).FromNumericListOfQuests();

    public ImmutableDictionary<uint, ImmutableList<QuestId>> AetherCurrentQuestsByTerritory { get; }

    internal static readonly IReadOnlyDictionary<ushort, ushort[]> AetherCurrentZoneQuests = new Dictionary<ushort, ushort[]>
    {
        [397] = [1604, 1606, 1608],
        [398] = [1609, 1610, 1615, 1617],
        [399] = [1655, 1659],
        [400] = [1622, 1626, 1627, 1628],
        [401] = [1644, 1645, 1646, 1647],
        [612] = [2447, 2531, 2532],
        [613] = [2478, 2480, 2482, 2488],
        [614] = [2494, 2497, 2935],
        [620] = [2456, 2458, 2536, 2546],
        [621] = [2550, 2551, 2552],
        [622] = [2504, 2509, 2514, 2630],
        [813] = [3300, 3304],
        [814] = [3283, 3285, 3639, 3642],
        [815] = [3291, 3295, 3611, 3613, 3620],
        [816] = [3312, 3316, 3318, 3320],
        [817] = [3324, 3329, 3333, 3340],
        [818] = [3648, 3649, 3651, 3652],
        [956] = [4362, 4364, 4447],
        [957] = [4371, 4375, 4413, 4414],
        [958] = [4384, 4385, 4390, 4395],
        [959] = [4402, 4406],
        [960] = [4456, 4458, 4459],
        [961] = [4425, 4427, 4433],
        [1187] = [4873, 4874, 4875, 4876, 4890, 4891, 4894],
        [1188] = [4868, 4869, 4880, 4881, 4887],
        [1189] = [4897, 4899, 4902, 4904, 4905, 4906],
        [1190] = [4912, 4914, 4924],
        [1191] = [4927, 4930, 4931, 4938, 4939, 4940],
        [1192] = [4950, 4951, 4952, 4953, 4955, 4957, 4958],
    };

    private static readonly IReadOnlyList<uint> TankRoleQuestChapters = [136, 154, 178];
    private static readonly IReadOnlyList<uint> HealerRoleQuestChapters = [137, 155, 179];
    private static readonly IReadOnlyList<uint> MeleeRoleQuestChapters = [138, 156, 180];
    private static readonly IReadOnlyList<uint> RangedRoleQuestChapters = [138, 157, 181];
    private static readonly IReadOnlyList<uint> CasterRoleQuestChapters = [139, 158, 182];

    public static readonly IReadOnlyList<IReadOnlyList<uint>> AllRoleQuestChapters =
    [
        TankRoleQuestChapters,
        HealerRoleQuestChapters,
        MeleeRoleQuestChapters,
        RangedRoleQuestChapters,
        CasterRoleQuestChapters,
    ];

    public static readonly IReadOnlyList<QuestId> FinalShadowbringersRoleQuests =
        [new(3248), new(3272), new(3278), new(3628)];
    private readonly IPluginLog? _pluginLog;
    private readonly IServiceProvider _serviceProvider;

    private readonly Dictionary<ElementId, IQuestInfo> _quests;
    private readonly HashSet<uint> _issuers;
    private readonly ConcurrentDictionary<Job, HashSet<ElementId>> _lockedClassQuests = [];

    public QuestData(IServiceProvider serviceProvider, IDataManager dataManager, ClassJobUtils classJobUtils, IPluginLog? pluginLog = null)
    {
        _pluginLog = pluginLog;
        _serviceProvider = serviceProvider;
        Stopwatch clock = Stopwatch.StartNew();
        List<string> stages = [];
        void Stage(string name)
        {
            stages.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {clock.ElapsedMilliseconds} ms"));
            clock.Restart();
        }

        JournalGenreOverrides journalGenreOverrides = new()
        {
            ARelicRebornQuests = dataManager.GetExcelSheet<Quest>().GetRow(65742).JournalGenre.RowId,
            RadzAtHanSideQuests = dataManager.GetExcelSheet<Quest>().GetRow(69805).JournalGenre.RowId,
            ThavnairSideQuests = dataManager.GetExcelSheet<Quest>().GetRow(70025).JournalGenre.RowId,
        };

        Dictionary<uint, uint> questChapters =
            dataManager.GetExcelSheet<QuestChapter>()
                .Where(x => x.RowId > 0 && x.Quest.RowId > 0)
                .ToDictionary(x => x.Quest.RowId, x => x.Redo.RowId);

        Stage("chapters");
        ILookup<uint, Item> cardItemsByQuest = CreateCardRewardLookup(
            dataManager.GetExcelSheet<TripleTriadCardResident>(), dataManager.GetExcelSheet<Item>());
        ExcelSheet<ParamGrow> paramGrow = dataManager.GetExcelSheet<ParamGrow>();
        Stage("card rewards");

        List<IQuestInfo> quests =
        [
            ..dataManager.GetExcelSheet<Quest>()
                .Where(x => x.RowId > 0 && x.IssuerLocation.RowId > 0)
                .Select(x => new QuestInfo(x, questChapters.GetValueOrDefault(x.RowId),
                    journalGenreOverrides, cardItemsByQuest[x.RowId],
                    paramGrow.GetRowOrDefault(x.ClassJobLevel[0]) is { } grow
                        ? QuestInfo.ScaleExperience(x.ExpFactor, grow.ScaledQuestXP, grow.QuestExpModifier)
                        : 0)),
        ];
        Stage("quests");

        quests.AddRange(
            dataManager.GetExcelSheet<BeastTribe>()
                .Where(x => x.RowId > 0 && !x.Name.IsEmpty)
                .SelectMany(x =>
                {
                    if (x.RowId < 5)
                    {
                        return ((IEnumerable<byte>)
                            [
                                0,
                                ..quests.Where(y => y.AlliedSociety == (EAlliedSociety)x.RowId && y.IsRepeatable)
                                    .Cast<QuestInfo>()
                                    .Select(y => (byte)y.AlliedSocietyRank).Distinct(),
                            ])
                            .Select(rank => new AlliedSocietyDailyInfo(x, rank, classJobUtils));
                    }

                    return [new(x, 0, classJobUtils)];
                }));
        Stage("allied societies");

        quests.Add(new UnlockLinkQuestInfo(new(506), _L("Patch 7.2 Fantasia"), issuerDataId: 1052475));
        quests.Add(new UnlockLinkQuestInfo(new(568), _L("Patch 7.3 Fantasia"), issuerDataId: 1052475));
        quests.AddRange(dataManager.GetExcelSheet<AetherCurrentCompFlgSet>()
            .Where(x => x.Territory.IsValid && AetherCurrentZoneQuests.ContainsKey((ushort)x.Territory.RowId))
            .Select(x => new AetherCurrentZoneInfo(
                new AetherCurrentId((ushort)x.Territory.RowId),
                string.Create(CultureInfo.CurrentCulture, $"{_T<Addon>(2445)}: {x.Territory.Value.PlaceName.Value.Name}"),
                (EExpansionVersion)x.Territory.Value.ExVersion.RowId,
                [.. x.AetherCurrents.Where(y => y.RowId > 0 && y.Value.Quest.RowId == 0).Select(y => y.RowId)],
                [.. AetherCurrentZoneQuests[(ushort)x.Territory.RowId].Select(q => new PreviousQuestInfo(new QuestId(q)))])));

        _quests = quests.ToDictionary(x => x.QuestId, x => x);
        AetherCurrentQuestsByTerritory = dataManager.GetExcelSheet<AetherCurrentCompFlgSet>()
            .Where(x => x.Territory.RowId != 0)
            .GroupBy(x => x.Territory.RowId)
            .ToImmutableDictionary(x => x.Key, x => x
                .SelectMany(y => y.AetherCurrents)
                .Where(y => y.RowId != 0 && y.Value.Quest.RowId != 0)
                .SelectMany(y => WithSideLeadIns(QuestId.FromRowId(y.Value.Quest.RowId)))
                .Distinct()
                .ToImmutableList());
        AetherCurrentQuests = AetherCurrentQuestsByTerritory.Values.SelectMany(x => x).ToImmutableHashSet();
        Stage("aether currents");

        AddExtraConditions(dataManager.GetExcelSheet<QuestAcceptAdditionCondition>());
        AddDyeQuestCondition(dataManager.GetExcelSheet<ClassJob>());
        AddPreviousQuest(new(5008), new(4933));

        // "In order to undertake this quest" [...]
        const int mountaintopDiplomacy = 1619;
        const int inscrutableTastes = 2095;
        const int tideGoesIn = 2490;
        const int firstOfMany = 2534;
        const int achtIaOrmhInn = 3320;
        AddPreviousQuest(new(2898), new(2922));
        AddPreviousQuest(new(1480), new(2373));
        AddPreviousQuest(new(1717), new(mountaintopDiplomacy));
        AddPreviousQuest(new(2088), new(mountaintopDiplomacy));
        AddPreviousQuest(new(2062), new(1617));
        AddPreviousQuest(new(2063), new(mountaintopDiplomacy));
        AddPreviousQuest(new(2257), new(1655));
        AddPreviousQuest(new(2608), new(firstOfMany));
        AddPreviousQuest(new(2600), new(2466));
        AddPreviousQuest(new(2622), new(tideGoesIn));
        AddPreviousQuest(new(2624), new(firstOfMany));
        AddPreviousQuest(new(2898), new(tideGoesIn));
        AddPreviousQuest(new(2974), new(2491));
        AddPreviousQuest(new(2975), new(2630));
        AddPreviousQuest(new(2912), new(tideGoesIn));
        AddPreviousQuest(new(2914), new(2537));
        AddPreviousQuest(new(2919), new(2455));
        AddPreviousQuest(new(2952), new(2518));
        AddPreviousQuest(new(2904), new(2503));
        AddPreviousQuest(new(3038), new(firstOfMany));
        AddPreviousQuest(new(3087), new(100));
        AddPreviousQuest(new(3246), new(3314));
        AddPreviousQuest(new(3247), new(achtIaOrmhInn));
        AddPreviousQuest(new(3270), new(3333));
        AddPreviousQuest(new(3271), new(3634));
        AddPreviousQuest(new(3264), new(2247));
        AddPreviousQuest(new(3253), new(2247));
        AddPreviousQuest(new(3254), new(2537));
        AddPreviousQuest(new(3228), new(achtIaOrmhInn));
        AddPreviousQuest(new(3234), new(achtIaOrmhInn));
        AddPreviousQuest(new(3237), new(achtIaOrmhInn));
        AddPreviousQuest(new(3238), new(3634));
        AddPreviousQuest(new(3240), new(achtIaOrmhInn));
        AddPreviousQuest(new(3241), new(3648));
        AddPreviousQuest(new(3628), new(3301));
        AddPreviousQuest(new(3655), new(inscrutableTastes));
        AddPreviousQuest(new(3242), new(3654));
        AddPreviousQuest(new(3242), new(3229)); // Facet of Forging
        AddPreviousQuest(new(3242), new(3232)); // Facet of Crafting
        AddPreviousQuest(new(3242), new(3235)); // Facet of Nourishing
        AddPreviousQuest(new(3242), new(3238)); // Facet of Gathering
        AddPreviousQuest(new(3242), new(3241)); // Facet of Fishing

        // Required in game but missing from the sheet.
        AddPreviousQuest(new(359), new(1140));
        AddPreviousQuest(new(417), new(411));
        AddPreviousQuest(new(1092), new(857));
        AddPreviousQuest(new(1095), new(519));
        AddPreviousQuest(new(1576), new(1570));
        AddPreviousQuest(new(1577), new(1570));
        AddPreviousQuest(new(1557), new(1556));
        AddPreviousQuest(new(2387), new(1557));
        AddPreviousQuest(new(2388), new(2387));
        AddPreviousQuest(new(1882), new(792));
        AddPreviousQuest(new(2343), new(859));
        AddPreviousQuest(new(2343), new(861));
        AddPreviousQuest(new(2382), new(2260));
        AddPreviousQuest(new(2382), new(2225));
        AddPreviousQuest(new(2382), new(2327));
        AddPreviousQuest(new(3077), new(2113));
        AddPreviousQuest(new(3629), new(3654));
        AddPreviousQuest(new(4175), new(4378));
        AddPreviousQuest(new(4176), new(3600));
        AddPreviousQuest(new(5003), new(4170));
        AddPreviousQuest(new(5007), new(4933));
        AddPreviousQuest(new(5009), new(4179));
        AddPreviousQuest(new(3153), new(3141));

        AddPreviousQuest(new(1465), new(1221)); // amaljaa
        AddPreviousQuest(new(1465), new(1256)); // sylph
        AddPreviousQuest(new(1465), new(1324)); // kobold
        AddPreviousQuest(new(1465), new(1378)); // sahagin
        AddPreviousQuest(new(1465), new(1493)); // ixal

        AddPreviousQuest(new(1466), new(1221)); // amaljaa
        AddPreviousQuest(new(1466), new(1256)); // sylph
        AddPreviousQuest(new(1466), new(1324)); // kobold
        AddPreviousQuest(new(1466), new(1378)); // sahagin
        AddPreviousQuest(new(1466), new(1493)); // ixal

        AddPreviousQuest(new(1467), new(1221)); // amaljaa
        AddPreviousQuest(new(1467), new(1256)); // sylph
        AddPreviousQuest(new(1467), new(1324)); // kobold
        AddPreviousQuest(new(1467), new(1378)); // sahagin
        AddPreviousQuest(new(1467), new(1493)); // ixal

        // "In order to proceed with this quest" [...]

        AddPreviousQuest(new(3629), new(3248));
        AddPreviousQuest(new(3629), new(3272));
        AddPreviousQuest(new(3629), new(3278));
        AddPreviousQuest(new(3629), new(3628));

        AddPreviousQuest(new(3986), new(2115));
        AddPreviousQuest(new(3986), new(2116));
        AddPreviousQuest(new(3986), new(2281));
        AddPreviousQuest(new(3986), new(2333));
        AddPreviousQuest(new(3986), new(2395));
        AddPreviousQuest(new(3986), new(3985));

        AddGcFollowUpQuests();

        MainScenarioQuests = _quests.Values.Where(x => x is QuestInfo { IsMainScenarioQuest: true })
            .Cast<QuestInfo>()
            .ToList();
        SeasonalQuests = [.. _quests.Values.OfType<QuestInfo>().Where(x => x.IsSeasonalEvent).OrderBy(x => x.QuestId.Value)];
        _issuers = [.. _quests.Values.Select(x => x.IssuerDataId)];

        HashSet<ElementId> requiredByMainScenario = [.. MainScenarioQuests.SelectMany(x => x.PreviousQuests).Select(x => x.QuestId)];
        LastMainScenarioQuestId = MainScenarioQuests
            .Where(x => !requiredByMainScenario.Contains(x.QuestId))
            .Select(x => (QuestId)x.QuestId)
            .FirstOrDefault() ?? new QuestId(0);
        RedeemableItems = quests.Where(x => x is QuestInfo)
            .Cast<QuestInfo>()
            .SelectMany(x => x.ItemRewards.Union(x.TripleTriadCardRewards))
            .ToImmutableHashSet();
        Stage("fixups");
        _pluginLog?.Information("QuestData: {Stages}", string.Join(", ", stages));
    }

    internal static ILookup<uint, Item> CreateCardRewardLookup(IEnumerable<TripleTriadCardResident> cards,
        IEnumerable<Item> items)
    {
        Dictionary<uint, Item> itemsByCard = [];
        foreach (Item item in items)
        {
            if (item.ItemAction.Value.Action.RowId == 3357)
                itemsByCard.TryAdd(item.AdditionalData.RowId, item);
        }

        return cards.Where(card => itemsByCard.ContainsKey(card.RowId))
            .ToLookup(card => card.Quest.RowId, card => itemsByCard[card.RowId]);
    }

    public List<ElementId> GetQuestsMatching(Func<QuestInfo, bool> predicate, bool onlyAvailable = true)
    {
        var questFunctions = _serviceProvider.GetRequiredService<QuestFunctions>();
        return _quests.Values
            .OfType<QuestInfo>()
            .Where(x => predicate(x) && (!onlyAvailable ||
                (!questFunctions.IsQuestUnobtainable(x.QuestId) &&
                 !questFunctions.IsQuestComplete(x.QuestId) &&
                 !questFunctions.IsQuestLocked(x.QuestId).Item1)))
            .OrderBy(x => x.ToDoLocations.Count > 0 ? x.ToDoLocations[0].Territory.RowId : x.QuestId.Value)
            .Select(x => x.QuestId)
            .ToList();
    }

    public List<ElementId> GetQuestsWithItemReward(bool onlyAvailable = true, params uint[] itemId)
        => GetQuestsMatching(x => x.ItemRewardsRaw.ContainsAny(itemId), onlyAvailable: onlyAvailable);

    public ImmutableHashSet<QuestId> AetherCurrentQuests { get; }

    public IReadOnlyList<QuestInfo> MainScenarioQuests { get; }
    public IReadOnlyList<QuestInfo> SeasonalQuests { get; }
    public ImmutableHashSet<ItemReward> RedeemableItems { get; }
    public QuestId LastMainScenarioQuestId { get; }

    private void AddExtraConditions(IEnumerable<QuestAcceptAdditionCondition> conditions)
    {
        foreach (QuestAcceptAdditionCondition condition in conditions)
        {
            // Unknown2 means one of them is enough, and the Quest sheet lists those itself (5322).
            if (condition.Unknown2 || !_quests.TryGetValue(QuestId.FromRowId(condition.RowId), out IQuestInfo? info) ||
                info is not QuestInfo quest)
                continue;

            foreach (uint id in new[] { condition.Requirement0.RowId, condition.Requirement1.RowId, condition.Unknown0 })
            {
                if (id > ushort.MaxValue)
                    quest.AddPreviousQuest(new(QuestId.FromRowId(id)));
                // A wrong lock would stop the main story.
                else if (id != 0 && !quest.IsMainScenarioQuest)
                    quest.Prerequisites.Add(new UnlockLinkPrerequisite((ushort)id));
            }
        }
    }

    // The priority list skips a quest until its previous quest is done (1792 needs 1790).
    private IEnumerable<QuestId> WithSideLeadIns(QuestId questId) =>
        _quests.TryGetValue(questId, out IQuestInfo? info) && info is QuestInfo { IsMainScenarioQuest: false } quest
            ? quest.PreviousQuests.SelectMany(x => WithSideLeadIns(x.QuestId)).Append(questId)
            : [];

    // Only the game's accept check asks for this, not the quest sheets.
    private void AddDyeQuestCondition(IEnumerable<ClassJob> jobs)
    {
        if (_quests.TryGetValue(new QuestId(1558), out IQuestInfo? info) && info is QuestInfo quest)
            quest.Prerequisites.Add(new AnyQuestPrerequisite(
                [.. jobs.Where(x => x.Prerequisite.RowId != 0).Select(x => QuestId.FromRowId(x.Prerequisite.RowId).Value)]));
    }

    private void AddPreviousQuest(QuestId questToUpdate, QuestId requiredQuestId)
    {
        if (_quests.TryGetValue(questToUpdate, out IQuestInfo? quest) && quest is QuestInfo questInfo)
            questInfo.AddPreviousQuest(new(requiredQuestId));
    }

    private void AddGcFollowUpQuests()
    {
        QuestId[] questIds = [new(683), new(684), new(685)];
        foreach (QuestId questId in questIds)
        {
            QuestInfo quest = (QuestInfo)_quests[questId];
            quest.AddQuestLocks(EQuestJoin.AtLeastOne, questIds.Where(x => x != questId).ToArray());
        }
    }

    public IEnumerable<IQuestInfo> GetAll() => _quests.Values;

    public IQuestInfo GetQuestInfo(ElementId elementId) => _quests[elementId] ?? throw new ArgumentOutOfRangeException(nameof(elementId));

    public bool TryGetQuestInfo(ElementId elementId, [NotNullWhen(true)] out IQuestInfo? questInfo) => _quests.TryGetValue(elementId, out questInfo);

    public List<IQuestInfo> GetAllByIssuerDataId(uint targetId)
    {
        return _quests.Values
            .Where(x => x.IssuerDataId == targetId)
            .ToList();
    }

    public bool IsIssuerOfAnyQuest(uint targetId) => _issuers.Contains(targetId);

    public List<IQuestInfo> GetAllByJournalGenre(uint journalGenre)
    {
        return _quests.Values
            .Where(x => x is QuestInfo { IsSeasonalEvent: false } or not QuestInfo && x.JournalGenre == journalGenre)
            .OrderBy(x => x.SortKey)
            .ThenBy(x => x.QuestId)
            .ToList();
    }

    public List<QuestInfo> GetAllByAlliedSociety(EAlliedSociety alliedSociety)
    {
        return _quests.Values
            .Where(x => x is QuestInfo)
            .Cast<QuestInfo>()
            .Where(x => x.AlliedSociety == alliedSociety)
            .OrderBy(x => x.QuestId)
            .ToList();
    }

    public List<QuestInfo> GetClassJobQuests(Job classJob, bool includeRoleQuests = false)
    {
        if (!JobToClassQuestChapterIds.TryGetValue(classJob, out var chapterIds))
            chapterIds = LogUnsupportedJob(classJob);

        if (includeRoleQuests)
            chapterIds = [.. chapterIds, .. GetRoleChapterIds(classJob)];

        return GetChapterQuests(chapterIds);
    }

    private ImmutableList<uint> LogUnsupportedJob(Job classJob)
    {
        _pluginLog?.Debug("Ignoring unsupported class job in GetClassJobQuests: {ClassJob}", classJob);
        return [];
    }

    public List<QuestInfo> GetRoleQuests(Job classJob) => GetChapterQuests(GetRoleChapterIds(classJob).ToImmutableList());

    private static IEnumerable<uint> GetRoleChapterIds(Job classJob)
    {
        return classJob switch
        {
            var _ when classJob.IsTank() => TankRoleQuestChapters,
            var _ when classJob.IsHealer() => HealerRoleQuestChapters,
            var _ when classJob.IsMelee() => MeleeRoleQuestChapters,
            var _ when classJob.IsPhysicalRanged() => RangedRoleQuestChapters,
            var _ when classJob.IsCaster() && classJob != Job.BLU => CasterRoleQuestChapters,
            var _ => [],
        };
    }

    private List<QuestInfo> GetChapterQuests(ImmutableList<uint> chapterIds)
    {
        return _quests.Values
            .Where(x => x is QuestInfo)
            .Cast<QuestInfo>()
            .Where(x => chapterIds.Contains(x.NewGamePlusChapter))
            .ToList();
    }

    public IReadOnlySet<ElementId> GetLockedClassQuests(Job firstClass) =>
        _lockedClassQuests.GetOrAdd(firstClass, x => FindLockedClassQuests([.. _quests.Values.OfType<QuestInfo>()], x));

    internal static HashSet<ElementId> FindLockedClassQuests(IReadOnlyList<QuestInfo> quests, Job firstClass)
    {
        if (firstClass == Job.ADV)
            return [];

        HashSet<ElementId> locked = [.. quests.Where(IsLocked).Select(x => x.QuestId)];
        int count;
        do
        {
            count = locked.Count;
            locked.UnionWith(quests.Where(FollowsLocked).Select(x => x.QuestId));
        } while (locked.Count > count);

        return locked;

        bool IsLocked(QuestInfo quest) => quest.QuestId.Value switch
        {
            107 or 405 or 470 => firstClass is not (Job.MRD or Job.ACN), // Limsa Lominsa
            39 => firstClass is not (Job.LNC or Job.ARC or Job.CNJ), // Gridania
            594 => firstClass is not (Job.GLA or Job.PGL or Job.THM), // Ul'dah
            _ => quest.ClassUnlock != Job.ADV && quest.NotForFirstClass == (quest.ClassUnlock == firstClass),
        };

        bool FollowsLocked(QuestInfo quest) => quest.PreviousQuests.Count > 0 &&
            (quest.PreviousQuestJoin == EQuestJoin.AtLeastOne
                ? quest.PreviousQuests.All(x => locked.Contains(x.QuestId))
                : quest.PreviousQuests.Any(x => locked.Contains(x.QuestId)));
    }
}
