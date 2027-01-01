using System.Numerics;
using Questionable.AutoGen.Analysis;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Questing;
using Xunit;
using static Questionable.Domain.StageTargets;

namespace Questionable.Tests.Steps;

public sealed class StageTargetsTests
{
    private const uint Npc = 1_000_100;
    private const uint Other = 1_000_200;
    private static readonly Vector3 Here = new(1, 2, 3);
    private static readonly Vector3 There = new(90, 2, 3);

    private static IReadOnlyList<StageTarget> Find(Listener[] listeners, Marker[] markers, Marker[]? placements = null,
        Use use = default, byte stage = 2, uint turnIn = Npc, uint[]? enemies = null) =>
        Read(stage, turnIn, listeners, markers, id => [.. (placements ?? []).Where(x => x.Id == id)], _ => use,
            x => [.. x.Intersect(enemies ?? [])]);

    [Fact]
    public void OneTalkOneMarker_Found() =>
        Assert.Equal([new StageTarget(EInteractionType.Interact, Npc, 132, Here)],
            Find([new(2, 0, Npc, 1), new(2, 255, Other, 1)], [new(2, Npc, 132, Here), new(2, Npc, 132, Here)]));

    [Fact]
    public void SeveralTalks_KeepGameOrder() =>
        Assert.Equal([Npc, Other], Find([new(2, 0, Npc, 1), new(2, 0, Other, 1)],
            [new(2, Other, 132, There), new(2, Npc, 132, Here)]).Select(x => x.DataId));

    [Theory]
    [InlineData(2_000_002u, 0.2f, 1)]
    [InlineData(2_000_002u, 5f, 2)]
    [InlineData(Other, 0.2f, 2)]
    public void UnmarkedTwin_LeftOut(uint id, float away, int found) =>
        Assert.Equal(found, Find([new(2, 0, 2_000_001, 1), new(2, 0, id, 1)], [new(2, 2_000_001, 132, Here)],
            [new(2, id, 132, Here + new Vector3(away, 0, 0))]).Count);

    // An NPC that moved is listed at its old spot, with a marker without object at the new one (5410).
    [Fact]
    public void MovedNpc_LeftOut() =>
        Assert.Empty(Find([new(2, 0, Npc, 1)], [new(2, Npc, 132, Here), new(2, 0, 132, There)]));

    [Theory]
    [InlineData(1, 132u, 1)]
    [InlineData(2, 132u, 0)]
    [InlineData(1, 140u, 0)]
    public void NoOwnMarker_NeedsOnePlacementInZone(int placements, uint zone, int found) =>
        Assert.Equal(found, Find([new(2, 0, Npc, 1)], [new(2, 0, 132, There)],
            [.. Enumerable.Range(0, placements).Select(x => new Marker(2, Npc, zone, Here + new Vector3(x)))]).Count);

    [Theory]
    [InlineData(300u)]
    [InlineData(5_000_001u)]
    public void EnemyOrArea_LeftOut(uint id) =>
        Assert.Empty(Find([new(2, 0, Npc, 1), new(2, 0, id, 1)], [new(2, Npc, 132, Here), new(2, id, 132, Here)]));

    [Fact]
    public void AreaBeforeNpc_FindsItsTodo()
    {
        Listener area = new(2, 3, FirstTrigger, 10), npc = new(2, 3, Npc, 1);

        Assert.Equal((byte)3, AreaTodo(2, [new(1, 0, Npc, 1), area, npc]));
        Assert.Null(AreaTodo(2, [npc, area]));
        Assert.Null(AreaTodo(2, [area with { Todo = 255 }, npc]));
        Assert.Null(AreaTodo(255, [area with { Stage = 255 }, npc with { Stage = 255 }]));
    }

    [Fact]
    public void TalkWithEnemies_FightsAfterTalk()
    {
        StageTarget target = Assert.Single(Find([new(2, 0, Npc, 1), new(2, 255, 300, 5)], [new(2, Npc, 132, Here)], enemies: [300]));

        Assert.Equal((EInteractionType.Combat, EEnemySpawnType.AfterInteraction, Npc), (target.Type, target.Spawn!.Value, target.DataId));
        Assert.Equal([300u], target.ToStep().KillEnemyDataIds);
    }

    [Fact]
    public void KillsWithOnlooker_OnlyFights()
    {
        StageTarget found = Assert.Single(Find([new(2, 1, 300, 5), new(2, 1, 301, 9), new(2, 1, Npc, 1)],
            [new(2, 0, 132, Here), new(2, 0, 132, There), new(2, Npc, 132, There)], enemies: [300, 301]));

        Assert.Equal((EInteractionType.Combat, EEnemySpawnType.OverworldEnemies, 0u, Here), (found.Type, found.Spawn!.Value, found.DataId, found.Position));
        Assert.Equal([300u, 301u], found.Enemies!);
    }

    [Fact]
    public void KillsInSeveralPlaces_LeftOut() =>
        Assert.Empty(Find([new(2, 0, 300, 5), new(2, 1, 301, 5)], [new(2, 0, 132, Here), new(2, 0, 132, There)], enemies: [300, 301]));

    [Fact]
    public void ItemWithoutTarget_UsedAtSpot()
    {
        Use use = new(2, NoTarget, EUse.Item) { ItemId = 2_000_555 };
        Listener[] listed = [new(2, 255, NoTarget, 1), new(2, 0, NoTarget, 8), new(2, 255, Npc, 1)];
        Marker[] spot = [new(2, 0, 132, Here)];

        Assert.Equal(new StageTarget(EInteractionType.UseItem, 0, 132, Here) { ItemId = 2_000_555 }, AtSpot(2, listed, spot, use));
        Assert.Null(AtSpot(2, listed, spot, use with { ItemId = 0 }));
        Assert.Null(AtSpot(2, listed, [.. spot, new(2, 0, 132, There)], use));
        Assert.Null(AtSpot(2, [.. listed, new(2, 0, Npc, 1)], spot, use));
        Assert.Null(AtSpot(2, [.. listed, new(2, 255, 300, 5)], spot, use));
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(0, 2, false)]
    public void ItemForPerson_UsedWhereTheyStand(byte todo, byte code, bool used)
    {
        Use use = new(2, NoTarget, EUse.Item) { ItemId = 2_000_555 };

        StageTarget? found = AtSpot(2, [new(2, todo, Npc, code), new(2, 0, NoTarget, 8)], [new(2, Npc, 132, Here)], use);

        Assert.Equal(used ? new StageTarget(EInteractionType.UseItem, 0, 132, Here) { ItemId = 2_000_555 } : null, found);
    }

    [Fact]
    public void SeveralSpots_FightOwnEnemies()
    {
        IReadOnlyList<StageTarget> found = Find([new(2, 0, Npc, 1), new(2, 255, 300, 5), new(2, 0, Other, 1)],
            [new(2, Npc, 132, Here), new(2, Other, 132, There)], enemies: [300]);

        Assert.Equal([(Npc, 1), (Other, 0)], found.Select(x => (x.DataId, x.ToStep().KillEnemyDataIds.Count)));
        Assert.Equal([EInteractionType.Combat, EInteractionType.Interact], found.Select(x => x.Type));
    }

    [Fact]
    public void EnemyWithoutSpot_KeptEverywhere() =>
        Assert.All(Find([new(2, 255, 301, 5), new(2, 0, Npc, 1), new(2, 255, 300, 5), new(2, 0, Other, 1)],
            [new(2, Npc, 132, Here), new(2, Other, 132, There)], enemies: [300, 301]), x => Assert.Equal([301u, 300u], x.Enemies!));

    [Theory]
    [InlineData(5, 5)]
    [InlineData(0, 8)]
    public void ScriptTarget_KeepsHowItIsUsed(byte listed, byte expected)
    {
        Listener[] listeners = [new(1, 0, Other, 1), new(2, 255, Npc, listed), new(2, 255, 300, 5)];
        Listener[] result = ScriptListeners(2, Npc, listed == 0 ? listeners[..1] : listeners, new Use(2, Npc, EUse.Item) { ItemId = 7 });

        Assert.Equal([new(1, 0, Other, 1), new(2, 0, Npc, expected)], result);
    }

    [Fact]
    public void AmbushOnTheWay_OnlyTalks()
    {
        StageTarget target = Assert.Single(Find([new(2, 0, Npc, 1), new(2, 255, 5_000_000, 10), new(2, 255, 300, 5)],
            [new(2, Npc, 132, Here)], enemies: [300]));

        Assert.Equal((EInteractionType.Interact, null), (target.Type, target.Spawn));
    }

    [Theory]
    [InlineData(Npc, 1.7f, 3.5f, true)]
    [InlineData(Npc, 0.2f, 6f, false)]
    [InlineData(2_000_100u, 0.1f, 2.6f, false)]
    [InlineData(2_000_100u, 3.2f, 3.8f, true)]
    [InlineData(Npc, 24f, 6.5f, false)]
    public void AmbushArea_MissedNearItsEdge(uint target, float away, float radius, bool expected) =>
        Assert.Equal(expected, CanMiss(Here with { X = Here.X + away }, radius, new(EInteractionType.Interact, target, 132, Here)));

    [Theory]
    [InlineData(5_000_001u, 10, 300u, "AutoOnEnterArea")]
    [InlineData(300u, 5, 300u, "OverworldEnemies")]
    [InlineData(5_000_001u, 10, 0u, null)]
    public void Area_FightsOrWalks(uint listener, byte use, uint enemy, string? spawn)
    {
        StageTarget target = Assert.Single(Find([new(2, 0, listener, use), new(2, 255, enemy, 5)], [new(2, 0, 132, Here)],
            enemies: enemy == 0 ? [] : [enemy]));

        Assert.Equal((spawn == null ? EInteractionType.WalkTo : EInteractionType.Combat, spawn), (target.Type, target.Spawn?.ToString()));
        Assert.Null(target.ToStep().DataId);
    }

    [Theory]
    [InlineData(8, 8, 2_001_642u)]
    [InlineData(8, 5, null)]
    public void ItemOnEnemies_UsedOnWeakOnes(byte first, byte second, uint? item)
    {
        StageTarget target = Assert.Single(Find([new(1, 0, 300, first), new(1, 0, 301, second)], [new(1, 0, 132, Here)],
            use: new Use(1, 300, EUse.Item) { ItemId = 2_001_642 }, stage: 1, enemies: [300]));

        CombatItemUse? used = target.ToStep().CombatItemUse;
        Assert.Equal((EInteractionType.Combat, item), (target.Type, used?.ItemId));
        Assert.Equal(item == null ? "/" : "HealthPercent/50", $"{used?.Condition}/{used?.Value}");
    }

    [Fact]
    public void AreaFight_GoesToNearestCenter()
    {
        Vector3 near = new(174, 56, -18), far = new(238, 47, 78);

        Assert.Equal(near, AreaSpot(new(172, 56, -20), [(far, 4), (near, 1)]));
        Assert.Equal(Here, AreaSpot(Here, []));
    }

    [Fact]
    public void AreaWithSeveralMarkers_LeftOut() =>
        Assert.Empty(Find([new(2, 0, 5_000_001, 10)], [new(2, 0, 132, Here), new(2, 0, 132, There)]));

    // Code 15 is a warp on the way, not a place to walk to.
    [Fact]
    public void WarpArea_LeftOut() =>
        Assert.Empty(Find([new(2, 0, 5_000_001, 15)], [new(2, 0, 132, Here)]));

    [Fact]
    public void ZoneEntry_GoesToZone() =>
        Assert.Equal([new StageTarget(EInteractionType.WalkTo, 0, 212, Here) { EntersZone = true }],
            Find([new(2, 0, 5_020_000, 15), new(2, 255, Other, 1)], [new(2, 0, 212, Here)]));

    [Fact]
    public void ZoneEntryWithNpc_TalksToNpc()
    {
        StageTarget target = Assert.Single(Find([new(2, 0, 5_020_000, 15), new(2, 0, Npc, 1)], [new(2, 0, 833, There)], [new(2, Npc, 132, Here)]));

        Assert.Equal((EInteractionType.Interact, Npc, 132u, false), (target.Type, target.DataId, target.TerritoryId, target.EntersZone));
    }

    [Fact]
    public void ZoneEntryWithSeveralNpcs_LeftOut() =>
        Assert.Empty(Find([new(2, 0, 5_020_000, 15), new(2, 0, Npc, 1), new(2, 0, Other, 1)], [new(2, 0, 833, There)],
            [new(2, Npc, 132, Here), new(2, Other, 132, There)]));

    [Fact]
    public void ItemTarget_UsesItem()
    {
        StageTarget target = Assert.Single(Find([new(2, 0, Npc, 8)], [new(2, Npc, 132, Here)],
            use: new(2, Npc, EUse.Item) { ItemId = 2_000_555 }));

        Assert.Equal((EInteractionType.UseItem, 2_000_555u), (target.Type, target.ItemId!.Value));
    }

    [Fact]
    public void UnknownItem_LeftOut() =>
        Assert.Empty(Find([new(2, 0, Npc, 8)], [new(2, Npc, 132, Here)], use: new(2, Npc, EUse.Item)));

    [Theory]
    [InlineData(Npc, 1)]
    [InlineData(Other, 0)]
    public void TurnIn_NeedsSameNpc(uint turnIn, int found) =>
        Assert.Equal(found, Find([new(255, 0, Npc, 1)], [new(255, Npc, 132, Here)], stage: 255, turnIn: turnIn)
            .Count(x => x.Type == EInteractionType.CompleteQuest));

    [Fact]
    public void TurnInWithEmote_KeepsBoth()
    {
        StageTarget target = Assert.Single(Find([new(255, 255, Npc, 1), new(255, 1, Npc, 2)], [new(255, Npc, 132, Here)],
            use: new Use(255, Npc, EUse.Emote) { Emote = EEmote.Kneel }, stage: 255));

        Assert.Equal((EInteractionType.CompleteQuest, EEmote.Kneel), (target.Type, target.Emote));
    }

    [Fact]
    public void PersonBeforeArea_TalksInArea()
    {
        Listener person = new(2, 1, Npc, 1), area = new(2, 1, 5_000_000, 10);
        Marker[] markers = [new(2, Npc, 132, Here), new(2, 0, 132, There)];

        Assert.Equal([new StageTarget(EInteractionType.Interact, Npc, 132, There) { Todo = 1 }], Find([person, area], markers));
        Assert.Empty(Find([area, person], markers));
        Assert.Empty(Find([person, area], markers[..1]));
    }

    [Fact]
    public void HandIns_FetchedOnceAndSummed()
    {
        StageTargets.StageItem[] items =
        [
            new(2, 100, 10, 1, false), new(2, 100, 10, 2, true), new(3, 101, 10, 1, false), new(3, 101, 11, 1, false),
        ];

        Assert.Equal([(10u, 3, true)], StageTargets.ToGet(2, items, _ => true).Select(x => (x.ItemId, x.Count, x.HighQuality)));
        Assert.Equal([11u], StageTargets.ToGet(3, items, _ => true).Select(x => x.ItemId));
        Assert.Empty(StageTargets.ToGet(3, items, x => x.ItemId != 11));
        Assert.Empty(StageTargets.ToGet(1, items, _ => true));
    }

    [Fact]
    public void HandInNpc_WinsWithinItsTodo()
    {
        StageTarget taker = new(EInteractionType.Interact, 100, 140, default), bystander = new(EInteractionType.Interact, 101, 140, default),
            other = new(EInteractionType.Interact, 102, 140, default) { Todo = 1 };
        StageTarget[] all = [bystander, taker, other];

        Assert.Equal([taker, other], StageTargets.Receivers(all, [new(2, 100, 10, 1, false)]));
        Assert.Equal(all, StageTargets.Receivers(all, []));
        Assert.Equal(all, StageTargets.Receivers(all, [new(2, 999, 10, 1, false)]));
    }

    [Theory]
    [InlineData(EInteractionType.Gather, EExtendedClassJob.Miner)]
    [InlineData(EInteractionType.Fish, EExtendedClassJob.Fisher)]
    [InlineData(EInteractionType.Gather, null)]
    public void GatheredItem_AsksItsJob(EInteractionType source, EExtendedClassJob? job)
    {
        QuestStep step = StageTargets.Get(new(2, 100, 10, 3, false) { Job = job, Gather = true }, source, 140).Setup!;

        Assert.Equal((source, null), (step.InteractionType, step.ItemId));
        Assert.Equal([(10u, 3)], step.ItemsToGather.Select(x => (x.ItemId, x.ItemCount)));
        Assert.Equal(job is { } only ? [only] : [], step.RequiredQuestAcceptedJob);
    }

    [Fact]
    public void SoldItem_BoughtAtItsShop()
    {
        QuestStep step = StageTargets.Get(new(255, 100, 10, 3, false), EInteractionType.PurchaseItem, 140, 7).Setup!;

        Assert.Equal((EInteractionType.PurchaseItem, 10u, 3), (step.InteractionType, step.ItemId!.Value, step.ItemCount!.Value));
        Assert.Equal(("SpecialShop", 7u), (step.PurchaseMenu!.ExcelSheet, step.PurchaseMenu.Key!.AsRowId()));
    }

    [Fact]
    public void Supplier_OnlyForCrafters()
    {
        QuestStep step = StageTargets.Supplier(new(EInteractionType.Interact, 101, 140, default)).Setup!;

        Assert.Equal((EInteractionType.Interact, 101u), (step.InteractionType, step.DataId));
        Assert.Equal([EExtendedClassJob.DoH], step.RequiredQuestAcceptedJob);
    }

    [Theory]
    [InlineData(1, 128, 0, new[] { 100u })]
    [InlineData(2, 128, 0, new[] { 100u, 101u })]
    [InlineData(1, 0, 0, new[] { 100u, 101u })]
    [InlineData(1, 128, 64, new[] { 100u, 101u })]
    public void Companions_LeftOut(int needed, byte first, byte second, uint[] kept)
    {
        StageTarget[] all = [new(EInteractionType.Interact, 100, 140, default), new(EInteractionType.Interact, 101, 140, default)];

        IReadOnlyList<StageTarget> counted = StageTargets.Counted(all, _ => needed, x => new(5, x == 100 ? first : second));
        Assert.Equal(kept, counted.Select(x => x.DataId));
        Assert.Equal([100u, 101u], StageTargets.Counted(all, _ => needed, _ => null).Select(x => x.DataId));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void MoreThanNeeded_Spare(int needed, bool spare)
    {
        StageTarget[] all = [new(EInteractionType.Interact, 100, 140, default), new(EInteractionType.Interact, 101, 140, default)];

        Assert.All(StageTargets.Counted(all, _ => needed, x => new(5, (byte)(x == 100 ? 128 : 64))), x =>
        {
            Assert.Equal(spare, x.Spare);
            Assert.Equal(spare ? needed : null, x.Enough?.Needed);
            Assert.Equal(spare ? [(5, 128), (5, 64)] : null, x.Enough?.Bits);
        });
    }

    [Theory]
    [InlineData(0, 0, new[] { 100u })]
    [InlineData(1, 0, new[] { 100u })]
    [InlineData(2, 0, new[] { 100u, 101u })]
    [InlineData(1, 1, new[] { 100u, 101u })]
    public void NotInRollTable_LeftOut(int needed, byte todo, uint[] kept)
    {
        StageTarget[] all =
        [
            new(EInteractionType.Interact, 100, 140, default) { Rolls = [[new QuestWorkValue(1)]] },
            new(EInteractionType.Interact, 101, 140, default) { Rolls = [], Todo = todo },
        ];

        Assert.Equal(kept, StageTargets.Rolled(all, 1, _ => needed).Select(x => x.DataId));
    }

    [Theory]
    [InlineData(1, new[] { 100u })]
    [InlineData(0, new[] { 100u, 101u })]
    [InlineData(2, new[] { 100u, 101u })]
    public void TurnInCountedOnce_StandsAlone(int needed, uint[] kept)
    {
        StageTarget[] all = [new(EInteractionType.CompleteQuest, 100, 140, default), new(EInteractionType.Interact, 101, 140, default)];

        Assert.Equal(kept, StageTargets.Counted(all, _ => needed, _ => new(5, 0)).Select(x => x.DataId));
    }

    [Theory]
    [InlineData(128, 64, 0, 2, new[] { 100u, 101u, 103u })]
    [InlineData(128, 64, 0, 0, new[] { 100u, 101u, 103u })]
    [InlineData(128, 64, 0, 1, new uint[0])]
    [InlineData(0, 0, 0, 1, new uint[0])]
    [InlineData(128, 64, 32, 3, new uint[0])]
    public void Companions_LeftOutBeforePlacing(byte first, byte second, byte third, int needed, uint[] kept)
    {
        StageTargets.Listener[] all = [new(1, 0, 1_000_100, 1), new(1, 0, 1_000_101, 1), new(1, 0, 1_000_102, 1), new(255, 0, 1_000_103, 1)];
        byte[] masks = [first, second, third];

        Assert.Equal(kept, StageTargets.WithoutCompanions(1, all, x => new(5, masks[x - 1_000_100]), _ => needed).Select(x => x.Id - 1_000_000));
    }

    [Fact]
    public void Takers_DropOthersOfTheirTodo()
    {
        StageTargets.Listener taker = new(1, 0, 100, 1), bystander = new(1, 0, 101, 1), other = new(1, 1, 102, 1), later = new(255, 0, 101, 1);
        StageTargets.Listener[] all = [taker, bystander, other, later];

        Assert.Equal([taker, other, later], StageTargets.Takers(1, [new(1, 100, 10, 1, false)], all));
        Assert.Equal(all, StageTargets.Takers(1, [], all));
        Assert.Equal(all, StageTargets.Takers(1, [new(1, 999, 10, 1, false)], all));
    }

    [Fact]
    public void Hunts_CountEachKind()
    {
        Listener[] kills = [new(2, 1, 351, 5), new(2, 2, 385, 5), new(2, 3, 205, 9), new(2, 255, Npc, 1)];
        Dictionary<byte, Marker[]> places = new() { [1] = [new(2, 0, 141, Here)], [2] = [new(2, 0, 141, Here)], [3] = [new(2, 0, 141, There)] };
        Dictionary<uint, ProgressBits.Count?> counts = new() { [351] = new(0, false, 3), [385] = new(1, true, 3), [205] = new(1, false, 2) };

        IReadOnlyList<StageTarget> found = Find(kills);

        Assert.Equal([(351u, Here), (385u, Here), (205u, There)], found.Select(x => (x.Enemies!.Single(), x.Position)));
        QuestStep[] steps = [.. found.Select(x => x.ToStep())];
        Assert.All(steps, x => Assert.Empty(x.KillEnemyDataIds));
        Assert.Equal(["3L", "3H", "2L"], steps.Select(x => x.CompletionQuestVariablesFlags.Single(y => y != null)!.ToString()));
        Assert.Equal(["3L", "3H", "2L"], steps.Select(x => x.ComplexCombatData.Single().CompletionQuestVariablesFlags.Single(y => y != null)!.ToString()));

        places[3] = places[1];
        QuestStep together = Assert.Single(Find(kills)).ToStep();
        Assert.Equal([351u, 385u, 205u], together.KillEnemyDataIds);
        Assert.Empty(together.CompletionQuestVariablesFlags);

        Assert.Empty(Find(kills[..1]));
        Assert.Equal(3, Find([.. kills, new(2, 4, Npc, 1)]).Count);
        Assert.Empty(Find([.. kills, new(2, 1, Npc, 1)]));
        Assert.Empty(Find([.. kills, new(2, 255, FirstTrigger, 10)]));
        counts[385] = null;
        Assert.Empty(Find(kills));

        IReadOnlyList<StageTarget> Find(Listener[] listeners) => Hunts(2, listeners, x => places.GetValueOrDefault(x) ?? [], x => counts[x]);
    }

    [Fact]
    public void FromObjects_ObjectsTakeTheTodo()
    {
        Listener[] one = [new(2, 1, 300, 9), new(2, 255, Npc, 1), new(2, 255, Npc, 8), new(2, 255, 300, 5), new(2, 255, Npc + 9, 1)];
        Listener[] several = [new(2, 255, Npc, 1), new(2, 1, 300, 5), new(2, 255, Npc + 1, 1), new(2, 1, 301, 5), new(2, 255, Npc + 9, 1)];
        ProgressBits.Tick? Bit(uint id) => new(5, (byte)(id > Npc + 1 ? 0 : 128 >> (int)(id - Npc)));

        Assert.Equal([(Npc, 1), (Npc, 8)], Wanted(FromObjects(2, one, _ => null)));
        Assert.Equal([(Npc, 1), (Npc + 1, 1)], Wanted(FromObjects(2, several, Bit)));

        Assert.Same(several, FromObjects(2, several, _ => null));
        Listener[] person = [new(2, 255, Npc, 1), new(2, 1, 300, 5)];
        Assert.Same(person, FromObjects(2, person, Bit));

        (uint, int)[] Wanted(IReadOnlyList<Listener> listeners) => [.. listeners.Where(x => x.Todo == 1).Select(x => (x.Id, (int)x.Use))];
    }

    private static readonly Listener[] Spots =
        [new(1, 0, FirstTrigger, 10), new(1, 255, 300, 5), new(1, 1, FirstTrigger, 10), new(1, 255, 301, 9), new(1, 255, 300, 5), new(1, 255, Npc, 1)];

    private static readonly Marker[] Spawns = [new(0, 300, 132, Here), new(0, 301, 132, There), new(0, 300, 132, There + Vector3.One)];

    [Fact]
    public void Ambushes_FoughtAtTheirSpawns()
    {
        IReadOnlyList<StageTarget> found = Ambushes(1, Spots, Spawns);

        Assert.Equal([(0, Here, 128), (1, There, 64)], found.Select(x => ((int)x.Todo, x.Position, (int)x.Progress!.Value.Mask)));
        Assert.Equal([[300u], [301u, 300u]], found.Select(x => x.Enemies!));
        Assert.All(found, x => Assert.Equal((EInteractionType.Combat, EEnemySpawnType.AutoOnEnterArea), (x.Type, x.Spawn!.Value)));
    }

    [Fact]
    public void AmbushWithCompanion_OnlyFights()
    {
        Listener[] listed = [new(1, 0, FirstTrigger, 10), new(1, 255, 300, 5), new(1, 0, Npc, 1)];

        StageTarget found = Assert.Single(Ambushes(1, listed, Spawns[..1]));

        Assert.Equal((EInteractionType.Combat, 0u, Here), (found.Type, found.DataId, found.Position));
        Assert.Empty(Ambushes(1, [listed[2], .. listed[..2]], Spawns[..1]));
    }

    [Fact]
    public void UnclearAmbushes_LeftOut()
    {
        Assert.Empty(Ambushes(1, Spots[..2], Spawns));
        Assert.Empty(Ambushes(2, Spots, Spawns));
        Assert.Empty(Ambushes(1, [.. Spots, new(1, 2, Npc, 1)], Spawns));
        Assert.Empty(Ambushes(1, [.. Spots, new(1, 2, FirstTrigger, 10)], Spawns));
        Assert.Empty(Ambushes(1, [.. Spots, new(1, 255, 302, 8)], Spawns));
        Assert.Empty(Ambushes(1, Spots, Spawns[..2]));
        Assert.Empty(Ambushes(1, Spots, [.. Spawns, new(0, 300, 132, Here)]));
        Assert.Empty(Ambushes(1, Spots, [Spawns[0], Spawns[1] with { Position = Here }, Spawns[2]]));
    }
}
