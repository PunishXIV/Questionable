using System.Collections.Immutable;
using ECommons.ExcelServices;
using Questionable.Controller;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

[Collection(nameof(SetAsideQuestsTests))]
public sealed class QuestFunctionsTests
{
    private readonly FakeQuestGameState _state = new();
    private readonly FakeQuestCatalog _catalog = new();
    private readonly Configuration _configuration = new();
    private readonly QuestFunctions _functions;

    public QuestFunctionsTests()
    {
        NoPluginsInstalled.Ensure();
        _functions = new QuestFunctions(_catalog, _state, new AlliedSocietyData(), _configuration);
    }

    private static QuestInfo Daily(ushort id, EAlliedSociety society) => TestQuestInfo.Create(id)
        .With(nameof(QuestInfo.AlliedSociety), society)
        .With(nameof(QuestInfo.IsRepeatable), true);

    private string[] LockReasons(ushort questId) => _functions.IsQuestLocked(new QuestId(questId)).reasons!;

    [Fact]
    public void PreviousQuests_AllNeededMissingNamed()
    {
        _catalog.Add(TestQuestInfo.Create(1, "Wise Guides"));
        _catalog.Add(TestQuestInfo.Create(2, "Sage Council"));
        _catalog.Add(TestQuestInfo.Create(3, previousJoin: EQuestJoin.All, previous: [new(new QuestId(1)), new(new QuestId(2))]));

        Assert.Equal(["Needs quests: Wise Guides, Sage Council"], LockReasons(3));
        _state.Complete.Add(1);
        Assert.Equal(["Needs quest: Sage Council"], LockReasons(3));
        _state.Complete.Add(2);
        Assert.Empty(LockReasons(3));
    }

    [Fact]
    public void AcceptedAlternative_LocksQuest()
    {
        _catalog.Add(TestQuestInfo.Create(680)
            .With(nameof(QuestInfo.Expansion), EExpansionVersion.ARealmReborn)
            .With(nameof(QuestInfo.QuestLockJoin), EQuestJoin.AtLeastOne)
            .With(nameof(QuestInfo.QuestLocks), ImmutableList.Create(new QuestId(681))));

        Assert.False(_functions.IsQuestUnobtainable(new QuestId(680)));
        _state.Accepted.Add(681);
        Assert.True(_functions.IsQuestUnobtainable(new QuestId(680)));
    }

    [Fact]
    public void PickUp_NeedsEarlierQuests()
    {
        _catalog.Add(TestQuestInfo.Create(3246, previous: [new(new QuestId(3245))]));

        Assert.False(_functions.ArePreviousQuestsMet(new QuestId(3246), new QuestId(3650)));
        Assert.True(_functions.ArePreviousQuestsMet(new QuestId(3246), new QuestId(3245)));
        _state.Complete.Add(3245);
        Assert.True(_functions.ArePreviousQuestsMet(new QuestId(3246), new QuestId(3650)));
    }

    [Fact]
    public void FirstClass_LocksOtherStarts()
    {
        QuestInfo[] quests =
        [
            TestQuestInfo.Create(107), // Limsa Lominsa
            TestQuestInfo.Create(39), // Gridania
            TestQuestInfo.Create(1, previous: [new(new QuestId(39))]),
            TestQuestInfo.Create(108, previous: [new(new QuestId(107))]).With(nameof(QuestInfo.ClassUnlock), Job.MRD),
            TestQuestInfo.Create(109, previous: [new(new QuestId(107))]).With(nameof(QuestInfo.ClassUnlock), Job.ACN),
            TestQuestInfo.Create(122, previousJoin: EQuestJoin.AtLeastOne, previous: [new(new QuestId(108)), new(new QuestId(109))]),
            TestQuestInfo.Create(179).With(nameof(QuestInfo.ClassUnlock), Job.MRD).With(nameof(QuestInfo.NotForFirstClass), true),
            TestQuestInfo.Create(180).With(nameof(QuestInfo.ClassUnlock), Job.LNC).With(nameof(QuestInfo.NotForFirstClass), true),
        ];

        Assert.Equal([1, 39, 109, 179],
            QuestData.FindLockedClassQuests(quests, Job.MRD).Select(x => (int)x.Value).Order());
        Assert.Empty(QuestData.FindLockedClassQuests(quests, Job.ADV));
    }

    [Fact]
    public void AnyOnePreviousQuest_IsEnough()
    {
        _catalog.Add(TestQuestInfo.Create(1, "A"));
        _catalog.Add(TestQuestInfo.Create(2, "B"));
        _catalog.Add(TestQuestInfo.Create(3, previousJoin: EQuestJoin.AtLeastOne, previous: [new(new QuestId(1)), new(new QuestId(2))]));

        Assert.Equal(["Needs one of: A, B"], LockReasons(3));
        _state.Complete.Add(2);
        Assert.Empty(LockReasons(3));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public void InProgressPrevious_CountsAtSequence(int sequence, bool locked)
    {
        _catalog.Add(TestQuestInfo.Create(1, "A"));
        _catalog.Add(TestQuestInfo.Create(2, previous: [new(new QuestId(1), Sequence: 3)]));
        _state.Accepted.Add(1);
        _state.Sequences[1] = (byte)sequence;

        Assert.Equal(locked, _functions.IsQuestLocked(new QuestId(2)).isLocked);
    }

    [Fact]
    public void ExtraCompletedQuest_UnlocksFollowUp()
    {
        _catalog.Add(TestQuestInfo.Create(1, "A"));
        _catalog.Add(TestQuestInfo.Create(2, previous: [new(new QuestId(1))]));

        Assert.False(_functions.IsQuestLocked(new QuestId(2), extraCompletedQuest: new QuestId(1)).isLocked);
    }

    [Fact]
    public void RetainerQuest_RequiresRetainers()
    {
        _catalog.Add(TestQuestInfo.Create(1432));
        _state.HasRetainers = false;

        Assert.Equal(["Retainers"], LockReasons(1432));
    }

    [Fact]
    public void SpecialPrerequisite_ReasonFromTable()
    {
        _catalog.Add(TestQuestInfo.Create(576));
        _state.ChocoboRacingRank = 39;

        Assert.Equal(["Needs chocobo racing rank 40"], LockReasons(576));
        _state.ChocoboRacingRank = 40;
        Assert.Empty(LockReasons(576));
    }

    [Fact]
    public void LockedAetheryte_LocksUnlessAttuned()
    {
        var step = new QuestStep { TerritoryId = 956 };
        _catalog.Add(TestQuestInfo.Create(1), QuestTestData.Seq(0, step));
        _catalog.Add(TestQuestInfo.Create(2), QuestTestData.Seq(0,
            new QuestStep { InteractionType = EInteractionType.AttuneAetheryte, Aetheryte = EAetheryteLocation.LabyrinthosAporia },
            step));
        _state.Aetherytes[956] = [EAetheryteLocation.LabyrinthosAporia];
        _state.LockedAetherytes.Add(EAetheryteLocation.LabyrinthosAporia);

        Assert.Equal(["Aetheryte locked: Labyrinthos - Aporia"], LockReasons(1));
        Assert.Empty(LockReasons(2));
    }

    [Fact]
    public void LockedAetheryte_NeverLocksStory()
    {
        _catalog.Add(TestQuestInfo.Create(1, mainScenario: true), QuestTestData.Seq(0, new QuestStep { TerritoryId = 1185 }));
        _state.Aetherytes[1185] = [EAetheryteLocation.Tuliyollal];
        _state.LockedAetherytes.Add(EAetheryteLocation.Tuliyollal);

        Assert.Empty(LockReasons(1));
    }

    [Fact]
    public void LockedAetheryte_WalkInRegionIsFine()
    {
        _catalog.Add(TestQuestInfo.Create(1), QuestTestData.Seq(0, new QuestStep { TerritoryId = 134 }));
        _state.TerritoryType = 128;
        _state.Regions[128] = _state.Regions[134] = 22;
        _state.Aetherytes[134] = [EAetheryteLocation.MiddleLaNosceaSummerfordFarms];
        _state.LockedAetherytes.Add(EAetheryteLocation.MiddleLaNosceaSummerfordFarms);

        Assert.Empty(LockReasons(1));
    }

    [Theory]
    [InlineData(2950u, false, null)]
    [InlineData(2950u, true, EAetheryteLocation.Eulmore)]
    [InlineData(22u, true, null)]
    public void PriorityQuest_NeedsAetheryteBeyondOldRegions(uint region, bool strict, EAetheryteLocation? expected)
    {
        Quest quest = Travels(new QuestStep { TerritoryId = 820 });
        _state.TerritoryType = 819;
        _state.Regions[819] = _state.Regions[820] = region;
        _state.Aetherytes[820] = [EAetheryteLocation.Eulmore];
        _state.LockedAetherytes.Add(EAetheryteLocation.Eulmore);

        Assert.Equal(expected, _functions.GetFirstLockedAetheryte(quest, strict));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AcceptedClassQuest_SkippedIfHiddenOrLocked(bool hidden, bool locked, bool expected)
    {
        _catalog.Add(TestQuestInfo.Create(1), QuestTestData.Seq(0, new QuestStep { TerritoryId = 820 }));
        _state.Accepted.Add(1);
        if (hidden)
            _state.Hidden.Add(1);
        _state.TerritoryType = 819;
        _state.Aetherytes[820] = [EAetheryteLocation.Eulmore];
        if (locked)
            _state.LockedAetherytes.Add(EAetheryteLocation.Eulmore);

        Assert.Equal(expected, _functions.CanContinue(new QuestId(1)));
    }

    private static Quest Travels(params QuestStep[] steps) =>
        QuestTestData.CreateQuest(new QuestId(1), QuestTestData.Seq(0, steps));

    [Fact]
    public void WithoutTeleport_OnlyWithinRegion()
    {
        _state.TerritoryType = 132;
        _state.Regions[132] = _state.Regions[133] = _state.Regions[148] = 23;
        QuestStep[] shroud = [new() { TerritoryId = 132 }, new() { TerritoryId = 133 }, new() { TerritoryId = 148 }];

        Assert.True(_functions.CanBeDoneWithoutTeleport(Travels(shroud)));
        Assert.False(_functions.CanBeDoneWithoutTeleport(Travels([.. shroud, new() { TerritoryId = 130 }])));
    }

    [Fact]
    public void WithoutTeleport_StartsHere()
    {
        _state.TerritoryType = 181;
        _state.Regions[181] = _state.Regions[128] = 22;

        Assert.False(_functions.CanBeDoneWithoutTeleport(Travels(new QuestStep { TerritoryId = 128 })));
    }

    [Fact]
    public void TeleportCost_CheapestPerZoneChange()
    {
        _state.TerritoryType = 132;
        _state.Aetherytes[140] = [EAetheryteLocation.WesternThanalanHorizon];
        _state.Aetherytes[130] = [EAetheryteLocation.Uldah];
        _state.Aetherytes[133] = [EAetheryteLocation.Gridania];
        _state.TeleportCosts = new Dictionary<uint, uint>
        {
            [(uint)EAetheryteLocation.WesternThanalanHorizon] = 300,
            [(uint)EAetheryteLocation.Uldah] = 200,
        };

        Assert.Equal(500, _functions.GetTeleportCost(Travels(
            new() { TerritoryId = 133 }, new() { TerritoryId = 140 }, new() { TerritoryId = 130 }, new() { TerritoryId = 131 })));
        Assert.Equal(300, _functions.GetTeleportCost(Travels(
            new() { TerritoryId = 140, TargetTerritoryId = 130 }, new() { TerritoryId = 130 })));
    }

    [Theory]
    [InlineData(2, 100, 100, true, false)]
    [InlineData(2, 99, 100, true, true)]
    [InlineData(3, 0, 100, true, false)]
    [InlineData(1, 100, 100, true, true)]
    [InlineData(2, 0, 100, false, false)]
    [InlineData(1, 0, 100, false, true)]
    public void SocietyStory_NeedsRankOrReputation(int rank, int reputation, int needed, bool fullBar, bool locked)
    {
        _catalog.Add(TestQuestInfo.Create(1)
            .With(nameof(QuestInfo.AlliedSociety), EAlliedSociety.Amaljaa)
            .With(nameof(QuestInfo.AlliedSocietyRank), EAlliedSocietyRank.Recognized)
            .With(nameof(QuestInfo.NeedsFullReputation), fullBar));
        _state.AlliedSocieties[(byte)EAlliedSociety.Amaljaa] = ((byte)rank, (ushort)reputation, (ushort)needed);

        string[] expected = locked ? ["Society reputation"] : [];
        Assert.Equal(expected, LockReasons(1));
    }

    [Theory]
    [InlineData(1u, true)]
    [InlineData(0u, false)]
    public void SocietyDaily_NeedsAnAllowance(uint allowances, bool ready)
    {
        _catalog.Add(TestQuestInfo.Create(1222)
            .With(nameof(QuestInfo.AlliedSociety), EAlliedSociety.Amaljaa)
            .With(nameof(QuestInfo.IsRepeatable), true));
        _state.AvailableAlliedSocietyQuests[EAlliedSociety.Amaljaa] = [new QuestId(1222)];
        _state.SocietyAllowances = allowances;

        Assert.Equal(ready, _functions.IsReadyToAcceptQuest(new QuestId(1222)));
        Assert.Equal(!ready, _functions.IsOutOfSocietyAllowances(new QuestId(1222)));
    }

    [Theory]
    [InlineData(49, false, false)]
    [InlineData(49, true, true)]
    [InlineData(50, false, true)]
    public void ReadyToAccept_ChecksLevelByDefault(int playerLevel, bool ignoreLevel, bool ready)
    {
        _catalog.Add(TestQuestInfo.Create(1, level: 50));
        _state.CurrentLevel = (short)playerLevel;

        Assert.Equal(ready, _functions.IsReadyToAcceptQuest(new QuestId(1), ignoreLevel));
    }

    [Fact]
    public void ReadyToAccept_NeedsPrerequisites()
    {
        QuestInfo quest = TestQuestInfo.Create(1);
        quest.Prerequisites.Add(new UnlockLinkPrerequisite(226));
        _catalog.Add(quest);
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(1)));

        _state.UnlockLinks.Add(226);
        Assert.True(_functions.IsReadyToAcceptQuest(new QuestId(1)));
    }

    [Fact]
    public void ReadyToAccept_RejectsUnavailable()
    {
        _catalog.Add(TestQuestInfo.Create(1));
        _catalog.Add(TestQuestInfo.Create(2, previous: [new(new QuestId(1))]));
        _catalog.Add(TestQuestInfo.Create(3).With(nameof(QuestInfo.Expansion), EExpansionVersion.Dawntrail));
        _state.MaxExpansion = (byte)EExpansionVersion.Endwalker;

        Assert.True(_functions.IsReadyToAcceptQuest(new QuestId(1)));
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(2)));
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(3)));
        _state.Accepted.Add(1);
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(1)));
        _state.Accepted.Remove(1);
        _state.Complete.Add(1);
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(1)));
        Assert.True(_functions.IsReadyToAcceptQuest(new QuestId(2)));
    }

    private void GuideShows(ushort questId, ushort level = 1)
    {
        _catalog.Add(TestQuestInfo.Create(questId, $"MSQ {questId}", level, mainScenario: true));
        _state.Guide = new(EScenarioGuideState.Ready, questId);
    }

    [Fact]
    public void EmptyGuideAtFork_PicksKnownSide()
    {
        _catalog.Add(TestQuestInfo.Create(4359, "Hitting the Books", mainScenario: true));
        _catalog.Add(TestQuestInfo.Create(4360, "For Thavnair Bound", mainScenario: true));
        _state.Guide = new(EScenarioGuideState.Ready, 0);

        Assert.Equal(new QuestId(4359), _functions.GetMainScenarioQuest().Item1.CurrentQuest);
    }

    [Theory]
    [InlineData(88, false)]
    [InlineData(89, true)]
    public void MainScenarioQuest_WaitsForLevel(int playerLevel, bool available)
    {
        GuideShows(4449, level: 89);
        _state.CurrentLevel = (short)playerLevel;

        (QuestReference msq, string? reason) = _functions.GetMainScenarioQuest();

        ElementId? expectedQuest = available ? new QuestId(4449) : null;
        Assert.Equal(expectedQuest, msq.CurrentQuest);
        Assert.Equal(available ? MainScenarioQuestState.Available : MainScenarioQuestState.Unavailable, msq.State);
        if (!available)
            Assert.Equal("Low level", reason);
        ushort? lockedLevel = available ? null : (ushort)89;
        Assert.Equal(lockedLevel, _functions.LevelLockedMainScenario()?.Quest.Level);
    }

    [Theory]
    [InlineData(20, 50, true)]
    [InlineData(20, 46, false)]
    [InlineData(60, 46, false)]
    public void StoryOnGatherer_UsesCombatLevel(int gathererLevel, int combatLevel, bool available)
    {
        GuideShows(4521, level: 49);
        _state.CurrentLevel = (short)gathererLevel;
        _state.CombatJobLevel = (short)combatLevel;

        Assert.Equal(available ? new QuestId(4521) : null, _functions.GetMainScenarioQuest().Item1.CurrentQuest);
        Assert.Equal(available, _functions.IsReadyToAcceptQuest(new QuestId(4521)));
        Assert.Equal(available ? null : (short)combatLevel, _functions.LevelLockedMainScenario()?.PlayerLevel);
    }

    [Fact]
    public void SideQuestOnGatherer_UsesOwnLevel()
    {
        _catalog.Add(TestQuestInfo.Create(1113, level: 25));
        _state.CurrentLevel = 20;
        _state.CombatJobLevel = 50;

        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(1113)));
    }

    [Theory]
    [InlineData(false, 313)]
    [InlineData(true, 462)]
    public void AcceptedClassQuest_BeforeNewMsq(bool locked, ushort expected)
    {
        GuideShows(462);
        _state.TerritoryType = 145;
        _state.Aetherytes[145] = [EAetheryteLocation.EasternThanalanCampDrybone];
        if (locked)
            _state.LockedAetherytes.Add(EAetheryteLocation.EasternThanalanCampDrybone);
        _state.CurrentClassJobId = (byte)Job.MRD;
        _catalog.ClassJobQuests.Add((QuestInfo)_catalog.Add(TestQuestInfo.Create(313)).Info);
        Assert.Equal(new QuestId(462), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);

        _state.Accepted.Add(313);
        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(false, null, new[] { 1, 2 })]
    [InlineData(true, null, new int[0])]
    [InlineData(true, false, new[] { 2 })]
    [InlineData(false, true, new[] { 1 })]
    public void RoleQuests_FollowTheirSwitch(bool skipClass, bool? skipRole, int[] expected)
    {
        _state.CurrentClassJobId = (byte)Job.WAR;
        foreach ((ushort id, uint chapter) in new (ushort, uint)[] { (1, 76), (2, 136), (3, 154), (4, 178) })
            _catalog.ClassJobQuests.Add((QuestInfo)_catalog.Add(TestQuestInfo.Create(id)
                .With(nameof(QuestInfo.NewGamePlusChapter), chapter)).Info);
        _configuration.Advanced.SkipClassJobQuests = skipClass;
        _configuration.Advanced.SkipRoleQuests = skipRole;

        Assert.Equal(expected, _functions.GetPriorityQuests(onlyClassAndRoleQuests: true).Select(x => (int)x.Value));
    }

    [Fact]
    public void BasicUnlocks_OnlyWhenOn()
    {
        foreach (QuestId id in QuestData.BasicUnlocks)
            _catalog.Add(TestQuestInfo.Create(id.Value));

        Assert.Equal(QuestData.BasicUnlocks, _functions.GetPriorityQuests());
        _configuration.Advanced.BasicUnlocks = false;
        Assert.Empty(_functions.GetPriorityQuests());
    }

    [Theory]
    [InlineData(64u, true, true, 462)]
    [InlineData(64u, false, true, 313)]
    [InlineData(64u, true, false, 313)]
    [InlineData(0u, true, true, 313)]
    public void LockedClassQuest_YieldsToStory(uint chapter, bool locked, bool storyTracked, ushort expected)
    {
        GuideShows(462);
        _state.TerritoryType = 128;
        _state.Aetherytes[155] = [EAetheryteLocation.CoerthasCentralHighlandsCampDragonhead];
        if (locked)
            _state.LockedAetherytes.Add(EAetheryteLocation.CoerthasCentralHighlandsCampDragonhead);
        _catalog.Add(TestQuestInfo.Create(313).With(nameof(QuestInfo.NewGamePlusChapter), chapter),
            QuestTestData.Seq(1, new QuestStep { TerritoryId = 155 }));
        _state.Accepted.UnionWith([313, 462]);
        _state.Sequences[313] = _state.Sequences[462] = 1;
        _state.TrackedQuestIds = storyTracked ? [313, 462] : [313];

        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
        Assert.Equal(expected == 462, _functions.StoryLockedAetheryte(new QuestId(313)) != null);
    }

    [Fact]
    public void LockedClassQuest_StaysWithoutStory()
    {
        _state.Guide = new(EScenarioGuideState.Missing);
        _state.Aetherytes[155] = [EAetheryteLocation.CoerthasCentralHighlandsCampDragonhead];
        _state.LockedAetherytes.Add(EAetheryteLocation.CoerthasCentralHighlandsCampDragonhead);
        _catalog.Add(TestQuestInfo.Create(313).With(nameof(QuestInfo.NewGamePlusChapter), 64u),
            QuestTestData.Seq(0, new QuestStep { TerritoryId = 155 }));
        _state.Accepted.Add(313);
        _state.TrackedQuestIds = [313];

        Assert.Equal(new QuestId(313), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(129u, 133u, EAetheryteLocation.Gridania)]
    [InlineData(132u, 133u, null)]
    [InlineData(148u, 133u, null)]
    public void LockedCity_CountsForBothHalves(uint current, uint target, EAetheryteLocation? expected)
    {
        _state.TerritoryType = current;
        _state.Regions[129] = 22;
        _state.Regions[132] = _state.Regions[133] = _state.Regions[148] = 23;
        _state.Aetherytes[132] = [EAetheryteLocation.Gridania];
        _state.LockedAetherytes.Add(EAetheryteLocation.Gridania);
        Quest quest = Travels(new QuestStep { TerritoryId = target });

        Assert.Equal(expected, _functions.GetFirstLockedAetheryte(quest, strict: true));
        Assert.Equal(expected, _functions.GetFirstLockedAetheryte(quest));
    }

    [Theory]
    [InlineData(0, EAetheryteLocation.Eulmore)]
    [InlineData(1, null)]
    public void LockedAetheryte_IgnoresFinishedSequences(byte sequence, EAetheryteLocation? expected)
    {
        Quest quest = _catalog.Add(TestQuestInfo.Create(1), QuestTestData.Seq(0, new QuestStep { TerritoryId = 820 }),
            QuestTestData.Seq(1, new QuestStep { TerritoryId = 819 }));
        _state.TerritoryType = 819;
        _state.Aetherytes[820] = [EAetheryteLocation.Eulmore];
        _state.LockedAetherytes.Add(EAetheryteLocation.Eulmore);
        _state.Accepted.Add(1);
        _state.Sequences[1] = sequence;

        Assert.Equal(expected, _functions.GetFirstLockedAetheryte(quest, strict: true));
    }

    [Fact]
    public void StartedPriority_OnlyAccepted()
    {
        _catalog.Add(TestQuestInfo.Create(1162));
        Assert.DoesNotContain(_functions.GetPriorityQuests(), x => _functions.IsQuestAccepted(x));

        _state.Accepted.Add(1162);
        Assert.Equal([new QuestId(1162)], _functions.StartedPriorityQuests);
    }

    [Theory]
    [InlineData(false, false, 313)]
    [InlineData(true, false, 462)]
    [InlineData(false, true, 462)]
    public void ReadyClassQuest_BeforeNewMsq(bool setAside, bool locked, ushort expected)
    {
        GuideShows(462);
        _state.CurrentClassJobId = (byte)Job.MRD;
        _state.TerritoryType = 145;
        _state.Aetherytes[145] = [EAetheryteLocation.EasternThanalanCampDrybone];
        if (locked)
            _state.LockedAetherytes.Add(EAetheryteLocation.EasternThanalanCampDrybone);
        _catalog.ClassJobQuests.Add((QuestInfo)_catalog.Add(TestQuestInfo.Create(313),
            QuestTestData.Seq(0, new QuestStep { TerritoryId = 128 })).Info);
        if (setAside)
            SetAsideQuests.Add(new QuestId(313), 0, "");

        try
        {
            Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
        }
        finally
        {
            SetAsideQuests.Remove(new QuestId(313));
        }
    }

    [Theory]
    [InlineData(401u, 397u, false)]
    [InlineData(401u, 419u, true)]
    [InlineData(418u, 397u, true)]
    [InlineData(401u, null, false)]
    public void CanReturnTo_NeedsTeleport(uint current, uint? next, bool expected)
    {
        _state.TerritoryType = current;
        _state.Aetherytes[418] = [EAetheryteLocation.Ishgard];
        _state.Aetherytes[397] = [EAetheryteLocation.CoerthasWesternHighlandsFalconsNest];
        _state.LockedAetherytes.Add(EAetheryteLocation.CoerthasWesternHighlandsFalconsNest);

        Assert.Equal(expected, _functions.CanReturnTo(next));
    }

    [Fact]
    public void Repeatable_RedoOnlyWhenDone()
    {
        _catalog.Add(TestQuestInfo.Create(357).With(nameof(QuestInfo.IsRepeatable), true).With(nameof(QuestInfo.RepeatsAnytime), true));
        _catalog.Add(TestQuestInfo.Create(358).With(nameof(QuestInfo.IsRepeatable), true));
        _state.Complete.Add(357);
        _state.Complete.Add(358);

        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(357)));
        Assert.True(_functions.CanRedoQuest(new QuestId(357)));
        Assert.False(_functions.CanRedoQuest(new QuestId(358)));
        _state.Accepted.Add(357);
        Assert.False(_functions.CanRedoQuest(new QuestId(357)));
    }

    [Theory]
    [InlineData(33)]
    [InlineData(439)]
    [InlineData(1080)]
    [InlineData(3870)]
    public void MissingShards_KeepsTrackedQuest(ushort quest)
    {
        _state.LockedAetherytes.Add(EAetheryteLocation.GridaniaWhiteWolfGate);
        _state.LockedAetherytes.Add(EAetheryteLocation.GridaniaBlueBadgerGate);
        _catalog.Add(TestQuestInfo.Create(quest));
        _state.Accepted.Add(quest);
        _state.TrackedQuestIds = [quest];

        Assert.Equal(new QuestId(quest), _functions.GetCurrentQuest().CurrentQuest);
    }

    [Fact]
    public void ChocoboQuest_FirstOnceSealsReady()
    {
        GuideShows(513);
        _state.GrandCompany = 1;
        _state.CurrentClassJobId = (byte)Job.MRD;
        _catalog.Add(TestQuestInfo.Create(701));
        _catalog.ClassJobQuests.Add((QuestInfo)_catalog.Add(TestQuestInfo.Create(313)).Info);
        _state.CompanySeals = 199;
        Assert.Equal(new QuestId(513), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);

        _state.CompanySeals = 200;
        Assert.Equal(new QuestId(701), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(Job.ACN, 108, 109)]
    [InlineData(Job.MRD, 108, 108)]
    [InlineData(Job.ADV, 108, 108)]
    [InlineData(Job.ACN, 10, 10)]
    public void MainScenario_FitsFirstClass(Job firstClass, ushort shown, ushort expected)
    {
        GuideShows(10);
        _catalog.Add(TestQuestInfo.Create(108, mainScenario: true).With(nameof(QuestInfo.ClassUnlock), Job.MRD));
        _catalog.Add(TestQuestInfo.Create(109, mainScenario: true).With(nameof(QuestInfo.ClassUnlock), Job.ACN));
        _state.Guide = new(EScenarioGuideState.Ready, shown);
        _state.FirstClass = (byte)firstClass;

        Assert.Equal(new QuestId(expected), _functions.GetMainScenarioQuest().Item1.CurrentQuest);
        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuest().CurrentQuest);
    }

    [Fact]
    public void MainScenario_SkipsDoneOrHidden()
    {
        GuideShows(10);
        _state.Complete.Add(10);
        Assert.Equal((QuestReference.NoQuest(MainScenarioQuestState.Unavailable), "Quest 10 complete"), _functions.GetMainScenarioQuest());

        _state.Complete.Remove(10);
        _state.Accepted.Add(10);
        _state.Hidden.Add(10);
        Assert.Equal((QuestReference.NoQuest(MainScenarioQuestState.Available), "Quest accepted but hidden"), _functions.GetMainScenarioQuest());
    }

    [Fact]
    public void NewGamePlus_BeatsScenarioGuide()
    {
        GuideShows(10);
        _state.Complete.Add(3759);
        _state.NewGamePlusQuestId = 20;
        _state.Sequences[20] = 2;

        Assert.Equal((new QuestReference(new QuestId(20), 2, MainScenarioQuestState.Available), "NG+"), _functions.GetMainScenarioQuest());
    }

    [Fact]
    public void ScenarioGuide_MapsToMainScenario()
    {
        _state.Guide = new(EScenarioGuideState.Missing);
        Assert.Equal(MainScenarioQuestState.Unavailable, _functions.GetMainScenarioQuest().Item1.State);
        _state.Guide = new(EScenarioGuideState.Loading);
        Assert.Equal(MainScenarioQuestState.LoadingScreen, _functions.GetMainScenarioQuest().Item1.State);
        GuideShows(10);
        _state.HasPlayer = false;
        Assert.Equal(MainScenarioQuestState.LoadingScreen, _functions.GetMainScenarioQuest().Item1.State);
    }

    [Fact]
    public void OpeningInstance_OnlyItsOwnQuest()
    {
        _catalog.Add(TestQuestInfo.Create(107));
        _catalog.Add(TestQuestInfo.Create(311));
        _state.TerritoryType = 181;

        Assert.True(_functions.IsReadyToAcceptQuest(new QuestId(107)));
        Assert.False(_functions.IsReadyToAcceptQuest(new QuestId(311)));
        _state.Complete.Add(107);
        Assert.True(_functions.IsReadyToAcceptQuest(new QuestId(311)));
    }

    [Fact]
    public void OpeningQuest_NotCurrentOnceDone()
    {
        _catalog.Add(TestQuestInfo.Create(39));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TerritoryType = 183;

        Assert.Equal(new QuestId(39), _functions.GetCurrentQuest().CurrentQuest);
        _state.Complete.Add(39);
        Assert.Null(_functions.GetCurrentQuest().CurrentQuest);
    }

    [Fact]
    public void HiddenTrackedQuest_NotCurrent()
    {
        _catalog.Add(TestQuestInfo.Create(1162), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, null, 148)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1162];
        _state.Accepted.Add(1162);
        _state.Sequences[1162] = 1;
        Assert.Equal(new QuestId(1162), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);

        _state.Hidden.Add(1162);
        Assert.NotEqual(new QuestId(1162), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(15, true)]
    public void CollectQuest_WaitsForItems(int held, bool current)
    {
        _catalog.Add(TestQuestInfo.Create(4040), QuestTestData.Seq(255, new QuestStep(EInteractionType.CompleteQuest, 1035616, null, 915)));
        TrackCollectQuest(held);

        QuestId? picked = _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest as QuestId;
        if (current)
            Assert.Equal(new QuestId(4040), picked);
        else
            Assert.NotEqual(new QuestId(4040), picked);
    }

    [Fact]
    public void CollectQuest_OwnStepsStayCurrent()
    {
        _catalog.Add(TestQuestInfo.Create(4040), QuestTestData.Seq(255,
            new QuestStep(EInteractionType.Interact, 1035616, null, 915),
            new QuestStep(EInteractionType.CompleteQuest, 1035616, null, 915)));
        TrackCollectQuest(held: 0);

        Assert.Equal(new QuestId(4040), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Fact]
    public void ClassQuest_CurrentAfterHandingOver()
    {
        QuestStep fish = new(EInteractionType.Fish, null, null, 137) { ItemsToGather = [new() { ItemId = 4898, ItemCount = 10 }] };
        _catalog.Add(TestQuestInfo.Create(1114), QuestTestData.Seq(3, fish),
            QuestTestData.Seq(255, new QuestStep(EInteractionType.CompleteQuest, 1000857, null, 129)));
        GuideShows(4521, level: 49);
        _state.CurrentLevel = 75;
        _state.CombatJobLevel = 46;
        _state.TrackedQuestIds = [1114];
        _state.Accepted.Add(1114);
        _state.Sequences[1114] = 255;
        _state.Collects[1114] = [(4898, 10)];

        Assert.Equal(new QuestId(1114), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    private void TrackCollectQuest(int held)
    {
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [4040];
        _state.Accepted.Add(4040);
        _state.Sequences[4040] = 255;
        _state.Collects[4040] = [(32959, 15)];
        _state.Items[32959] = held;
    }

    [Theory]
    [InlineData(147u, 1223)]
    [InlineData(999u, 1222)]
    public void SocietyDailies_ThisZoneFirst(uint territory, ushort expected)
    {
        _catalog.Add(Daily(1222, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, null, 146)));
        _catalog.Add(Daily(1223, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 2, null, 147)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1222, 1223];
        _state.Sequences[1222] = 1;
        _state.Sequences[1223] = 1;
        _state.TerritoryType = territory;

        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 255)]
    [InlineData(false, 1)]
    public void Carrying_KeepsSameDaily(bool carrying, byte sequence)
    {
        _catalog.Add(Daily(1222, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, null, 146)));
        _catalog.Add(Daily(1223, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 2, null, 147)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1222, 1223];
        _state.Sequences[1222] = 1;
        _state.Sequences[1223] = 1;
        _state.TerritoryType = 147;
        Assert.Equal(new QuestId(1223), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
        _functions.RunningQuest = new QuestId(1223);

        _state.Sequences[1223] = sequence;
        _state.TerritoryType = 146;
        Assert.Equal(new QuestId(1222), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
        _state.IsCarrying = carrying;
        Assert.Equal(new QuestId((ushort)(carrying ? 1223 : 1222)), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(147u, 1223)]
    [InlineData(148u, 1224)]
    [InlineData(999u, 1223)]
    public void SocietyDailies_UntrackedCount(uint territory, ushort expected)
    {
        _catalog.Add(Daily(1222, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, new(1, 0, 0), 146)));
        _catalog.Add(Daily(1223, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 2, new(1, 0, 0), 147)));
        _catalog.Add(Daily(1224, EAlliedSociety.Amaljaa), QuestTestData.Seq(1,
            new QuestStep(EInteractionType.SwitchClass, null, null, 400),
            new QuestStep(EInteractionType.Interact, 3, new(1, 0, 0), 148)));
        _catalog.Add(Daily(1225, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 4, new(1, 0, 0), 147)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1222];
        _state.NormalQuests = [(1222, 1, false), (1223, 1, false), (1224, 1, false), (1225, 1, false)];
        foreach (ushort id in new ushort[] { 1222, 1223, 1224, 1225 })
            _state.Sequences[id] = 1;
        _state.TerritoryType = territory;

        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Theory]
    [InlineData(154u, 1503)]
    [InlineData(155u, 1518)]
    public void SocietyNpcTalk_OnlyInThisZone(uint territory, ushort expected)
    {
        _catalog.Add(Daily(1518, EAlliedSociety.Ixal), QuestTestData.Seq(1,
            new QuestStep(EInteractionType.WalkTo, null, new(1, 0, 0), 155),
            new QuestStep(EInteractionType.Interact, 1009219, new(2, 0, 0), 155)));
        _catalog.Add(Daily(1503, EAlliedSociety.Ixal), QuestTestData.Seq(1,
            new QuestStep(EInteractionType.Combat, null, new(3, 0, 0), 154)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1518, 1503];
        _state.Sequences[1518] = 1;
        _state.Sequences[1503] = 1;
        _state.TerritoryType = territory;

        Assert.Equal(new QuestId(expected), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Fact]
    public void SocietyCraft_BeforeOtherDailies()
    {
        _catalog.Add(Daily(1222, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, new(1, 0, 0), 146)));
        _catalog.Add(Daily(1223, EAlliedSociety.Amaljaa), QuestTestData.Seq(255,
            new QuestStep(EInteractionType.Craft, null, null, 147) { ItemId = 8105, ItemCount = 4 },
            new QuestStep(EInteractionType.CompleteQuest, 2, new(2, 0, 0), 147)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1222, 1223];
        _state.Sequences[1222] = 1;
        _state.Sequences[1223] = 255;
        _state.TerritoryType = 146;
        _state.CraftMaterials.Add(8105);

        Assert.Equal(new QuestId(1223), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Fact]
    public void SocietyCraft_WaitsOnlyWithMaterials()
    {
        _catalog.Add(Daily(1222, EAlliedSociety.Amaljaa), QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1, new(1, 0, 0), 146)));
        _catalog.Add(Daily(1223, EAlliedSociety.Amaljaa), QuestTestData.Seq(255,
            new QuestStep(EInteractionType.Craft, null, null, 147) { ItemId = 8106, ItemCount = 4, ItemQuality = EItemQuality.HQ },
            new QuestStep(EInteractionType.CompleteQuest, 2, new(2, 0, 0), 147)));
        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1223, 1222];
        _state.Sequences[1222] = 1;
        _state.Sequences[1223] = 255;
        _state.TerritoryType = 146;

        Assert.Equal(new QuestId(1222), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);

        _state.CraftMaterials.Add(8106);
        Assert.Equal(new QuestId(1223), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
    }

    [Fact]
    public void FinishedCraft_StaysReadyOnCombatJob()
    {
        _catalog.Add(Daily(1494, EAlliedSociety.Ixal), QuestTestData.Seq(2, new QuestStep(EInteractionType.Combat, null, new(1, 0, 0), 154)));
        foreach (ushort craft in new ushort[] { 1495, 1496 })
        {
            _catalog.Add(Daily(craft, EAlliedSociety.Ixal), QuestTestData.Seq(255,
                new QuestStep(EInteractionType.Craft, null, null, 154) { ItemId = 8092, ItemCount = 1 },
                new QuestStep(EInteractionType.CompleteQuest, 2, new(2, 0, 0), 154)));
            _state.Sequences[craft] = 255;
        }

        _state.Guide = new(EScenarioGuideState.Ready, 0);
        _state.TrackedQuestIds = [1496, 1495, 1494];
        _state.Sequences[1494] = 2;
        _state.TerritoryType = 154;

        uint known = 0;
        // On a crafter, then on a combat job.
        foreach (uint icon in new uint[] { 71025, 71031 })
        {
            known = GameQuestState.LastIcon(known, icon);
            _state.ReadyToTurnIn.Clear();
            if (known == 71025)
                _state.ReadyToTurnIn.UnionWith([1495, 1496]);

            Assert.Equal(new QuestId(1494), _functions.GetCurrentQuestInternal(allowNewMsq: true).CurrentQuest);
        }
    }

    [Theory]
    [InlineData(71025, 0, 71025)]
    [InlineData(71025, 71031, 71025)]
    [InlineData(71021, 71032, 71021)]
    [InlineData(71025, 71035, 71025)]
    [InlineData(71025, 71021, 71021)]
    [InlineData(71021, 71025, 71025)]
    [InlineData(0, 71031, 0)]
    public void QuestIcon_IgnoresWrongJob(uint known, uint current, uint expected) =>
        Assert.Equal(expected, GameQuestState.LastIcon(known, current));

    [Fact]
    public void EmptyGuide_FallsBackToReadyQuest()
    {
        _catalog.Add(TestQuestInfo.Create(30, mainScenario: true));
        _catalog.Add(TestQuestInfo.Create(31, mainScenario: true, previous: [new(new QuestId(30))]));
        _state.Guide = new(EScenarioGuideState.Ready, 0);

        Assert.Equal(new QuestId(30), _functions.GetMainScenarioQuest().Item1.CurrentQuest);

        _state.Complete.Add(30);
        Assert.Equal(new QuestId(31), _functions.GetMainScenarioQuest().Item1.CurrentQuest);

        _catalog.LastMainScenarioQuestId = new QuestId(31);
        _state.Complete.Add(31);
        Assert.Equal(MainScenarioQuestState.Complete, _functions.GetMainScenarioQuest().Item1.State);
    }
}
