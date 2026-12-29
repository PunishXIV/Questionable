using System.Numerics;
using Questionable.Controller.Steps.Common;
using Questionable.Controller.Steps.Interactions;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;
using static Questionable.Controller.Steps.Common.AttuneNearby;

namespace Questionable.Tests.Steps;

public sealed class AttuneNearbyTests
{
    private static (byte, uint, uint, Vector3, bool, bool) Unlock(EKind kind, uint id, float x, bool unlocked = false, bool available = true) =>
        ((byte)kind, id, id + 1000, new(x, 0, 0), unlocked, available);

    private static List<Spot> Missing(bool withCurrents = true, bool withPorters = true, Func<uint, bool>? skipped = null,
        params (byte, uint, uint, Vector3, bool, bool)[] unlocks) =>
        AttuneNearby.Missing(unlocks, withCurrents, withPorters, skipped ?? (_ => false));

    [Fact]
    public void NearbyMissing_PickedNearestFirst()
    {
        List<Spot> spots = Pick(Missing(unlocks:
        [
            Unlock(EKind.Aetheryte, (uint)EAetheryteLocation.Gridania, 40),
            Unlock(EKind.AethernetShard, (uint)EAetheryteLocation.GridaniaArcher, 10),
            Unlock(EKind.AetherCurrent, 4, 20),
            Unlock(EKind.Porter, 5, 60),
        ]), Vector3.Zero);

        Assert.Equal([(EKind.AethernetShard, 10f), (EKind.AetherCurrent, 20f), (EKind.Aetheryte, 40f)],
            spots.Select(x => (x.Kind, x.Position.X)));
    }

    [Theory]
    [InlineData(140, 1)]
    [InlineData(160, 0)]
    public void Current_PickedFromFurtherAway(float distance, int expected) =>
        Assert.Equal(expected, Pick(Missing(unlocks: [Unlock(EKind.AetherCurrent, 4, distance), Unlock(EKind.Porter, 5, distance)]), Vector3.Zero).Count);

    [Theory]
    [InlineData(299f, false, false)]
    [InlineData(301f, true, true)]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    public void LongWalk_TooFar(float? walk, bool lacksJumps, bool expected) =>
        Assert.Equal(expected, IsTooFar(walk, lacksJumps));

    [Fact]
    public void SilentPorter_SkippedAlone()
    {
        Interact.Task detour = new(990_001, null, EInteractionType.UnlockTaxiStand, SkipMarkerCheck: true, TaxiStandId: 1);

        Assert.False(GivesUpOn(detour, TimeSpan.FromSeconds(4)));
        Assert.True(GivesUpOn(detour, TimeSpan.FromSeconds(5)));
        Assert.False(GivesUpOn(detour with { TaxiStandId = null }, TimeSpan.FromMinutes(1)));

        SkipForNow(990_001);
        Assert.Equal([990_002u], Missing(skipped: x => IsSkipped(x, DateTime.Now),
            unlocks: [Unlock(EKind.Porter, 990_001, 1), Unlock(EKind.Porter, 990_002, 2)]).Select(x => x.DataId));
    }

    [Fact]
    public void Currents_GoOneAtATime()
    {
        Spot porter = new(EKind.Porter, 5, 1, default), near = new(EKind.AetherCurrent, 6, 2, default), far = near with { DataId = 7 };

        Assert.Equal([porter], NextGroup([near, porter, far]));
        Assert.Equal([near], NextGroup([near, far]));
        Assert.Empty(NextGroup([]));
    }

    [Theory]
    [InlineData(1608, true, 0, 1)]
    [InlineData(1608, false, 0, 0)]
    [InlineData(1, true, 0, 0)]
    [InlineData(1, false, 397, 1)]
    public void Leftovers_OnlyForZoneJustOpened(ushort previous, bool mainScenario, uint zone, int expected) =>
        Assert.Equal(expected, ZonesToFinish(TestQuestInfo.Create(9, mainScenario: mainScenario, previous: new PreviousQuestInfo(new QuestId(previous))), zone).Count());

    [Theory]
    [InlineData(true, true, true, 1)]
    [InlineData(false, true, true, 0)]
    [InlineData(true, false, true, 0)]
    [InlineData(true, true, false, 0)]
    public void Current_OnlyMissingAvailableWanted(bool missing, bool available, bool withCurrents, int expected) =>
        Assert.Equal(expected, Missing(withCurrents, unlocks: Unlock(EKind.AetherCurrent, 4, 5, !missing, available)).Count);

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Porter_OnlyFromLevelTen(bool withPorters, int expected) =>
        Assert.Equal(expected, Missing(withPorters: withPorters, unlocks: Unlock(EKind.Porter, 5, 5)).Count);

    [Fact]
    public void Porter_NearestPlacementKept() =>
        Assert.Equal(5f, Assert.Single(Pick(Missing(unlocks: [Unlock(EKind.Porter, 5, 30), Unlock(EKind.Porter, 5, 5)]), Vector3.Zero)).Position.X);

    [Fact]
    public void OnArrival_NearestAetheryteAndPorter() =>
        Assert.Equal([(EKind.Aetheryte, (uint)EAetheryteLocation.Uldah), (EKind.Porter, 6u)], OnArrival(Missing(unlocks:
        [
            Unlock(EKind.Aetheryte, (uint)EAetheryteLocation.Gridania, 90),
            Unlock(EKind.Aetheryte, (uint)EAetheryteLocation.Uldah, 10),
            Unlock(EKind.Aetheryte, (uint)EAetheryteLocation.Limsa, 5, unlocked: true),
            Unlock(EKind.AethernetShard, 4, 1),
            Unlock(EKind.Porter, 6, 300),
        ]), Vector3.Zero).Select(x => (x.Kind, x.DataId)));

    [Theory]
    [InlineData(-230, 355, -170, -76, -143, -130, false)] // 738
    [InlineData(437, 95, -336, 149, -585, -2, false)] // 3861
    [InlineData(437, 95, -336, 149, 411, 88, true)]
    public void ArrivalSpot_OnlyTowardsTarget(float x, float z, float playerX, float playerZ, float targetX, float targetZ, bool expected) =>
        Assert.Equal(expected, LeadsToTarget(new(EKind.Aetheryte, 6, 1, new(x, 0, z)), new(playerX, 0, playerZ), new(targetX, 0, targetZ)));

    [Fact]
    public void UnknownAetheryte_Ignored() =>
        Assert.Empty(Missing(unlocks: Unlock(EKind.Aetheryte, 99999, 5)));

    [Theory]
    [InlineData(20f, 60f, true, false)]
    [InlineData(20f, 10f, true, true)]
    [InlineData(20f, 60f, false, true)]
    public void FirstStepInZone_ComesBeforeFartherSpot(float target, float spot, bool first, bool attunesFirst) =>
        Assert.Equal(attunesFirst, ComesFirst(new(EKind.Porter, 5, 1, new(spot, 0, 0)), Vector3.Zero,
            new QuestStep(EInteractionType.Interact, 100, new(target, 0, 0), 132), 132, first));

    [Fact]
    public void TargetInOtherZone_NoReasonToWait() =>
        Assert.True(ComesFirst(new(EKind.Porter, 5, 1, new(40, 0, 0)), Vector3.Zero,
            new QuestStep(EInteractionType.Interact, 100, new(1, 0, 0), 133), 132, firstStepHere: true));

    [Fact]
    public void FailedSpot_Skipped() =>
        Assert.Empty(Missing(skipped: x => x == 4, unlocks: Unlock(EKind.AetherCurrent, 4, 5)));

    [Theory]
    [InlineData(EInteractionType.Interact, true)]
    [InlineData(EInteractionType.WaitForNpcAtPosition, false)]
    [InlineData(EInteractionType.Duty, false)]
    [InlineData(EInteractionType.AttuneAetheryte, false)]
    public void Steps_ThatMayDetour(EInteractionType type, bool expected) =>
        Assert.Equal(expected, AttuneNearby.Allowed(new QuestSequence(), new QuestStep { InteractionType = type }));

    [Theory]
    [InlineData(EAction.StarlightBell, false)]
    [InlineData(EAction.Cure, true)]
    public void MountAction_NoDetour(EAction action, bool expected) =>
        Assert.Equal(expected, AttuneNearby.Allowed(new QuestSequence(),
            new QuestStep { InteractionType = EInteractionType.Action, Action = action }));
}
