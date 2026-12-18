using System.Numerics;
using NSubstitute;
using Questionable.Controller.Steps;
using Questionable.Controller;
using Questionable.Controller.Steps.Movement;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Tests.TestData;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TravelTests
{
    [Theory]
    [InlineData(183u, 132u, true)]
    [InlineData(183u, 183u, false)]
    [InlineData(132u, 183u, false)]
    [InlineData(129u, 128u, false)]
    public void OpeningZone_NeverRouted(uint target, uint here, bool waits) =>
        Assert.Equal(waits, Travel.Executor.LeftOpening(target, here));

    [Fact]
    public void LostMount_FindsIssuer()
    {
        QuestStep issuer = new(EInteractionType.Interact, 1052562, null, 1189);
        QuestSequence lights = QuestTestData.Seq(2, new QuestStep(EInteractionType.Action, 2014724, null, 1189));
        Quest quest = QuestTestData.CreateQuest(new QuestId(5273),
            QuestTestData.Seq(0, new QuestStep(EInteractionType.AcceptQuest, 1052562, null, 1189)),
            QuestTestData.Seq(1, issuer), lights);

        Assert.Same(issuer, QuestCleanUp.Issuer(quest, lights, [1052562]));
        Assert.Null(QuestCleanUp.Issuer(quest, quest.FindSequence(1)!, [1052562]));
        Assert.Null(QuestCleanUp.Issuer(quest, lights, [1016087]));
    }

    [Fact]
    public void OtherQuestOnMount_NoIssuerNeeded()
    {
        QuestSequence sneeze = QuestTestData.Seq(2, new QuestStep(EInteractionType.Action, 2011718, null, 961));
        Quest quest = QuestTestData.CreateQuest(new QuestId(4279),
            QuestTestData.Seq(1, new QuestStep(EInteractionType.Interact, 1041521, null, 961)), sneeze);

        Assert.False(QuestCleanUp.MissedIssuer(quest, sneeze, [1008334, 1008332]));
        quest.Info.AlliedSociety.Returns(EAlliedSociety.Sylphs);
        Assert.True(QuestCleanUp.MissedIssuer(quest, sneeze, [1008334, 1008332]));
    }

    [Theory]
    [InlineData(true, 3.5f, false, true)]
    [InlineData(true, 3, false, false)]
    [InlineData(false, 4.5f, false, false)]
    [InlineData(false, 5.5f, false, true)]
    [InlineData(true, 2.5f, true, true)]
    [InlineData(false, 2.5f, true, true)]
    [InlineData(false, 2, true, false)]
    public void KeepWalking_StaysNearNpc(bool walking, float gap, bool resting, bool expected) =>
        Assert.Equal(expected, Travel.Executor.KeepWalking(walking, gap, resting));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void KeepsRoute_OnlyWhileMtrRuns(bool routeOpen, bool pathing, bool expected) =>
        Assert.Equal(expected, Travel.Executor.KeepsRoute(routeOpen, pathing));

    [Theory]
    [InlineData(EInteractionType.Interact, null, true)]
    [InlineData(EInteractionType.WaitForNpcAtPosition, null, false)]
    [InlineData(EInteractionType.Combat, EEnemySpawnType.AutoOnEnterArea, false)]
    [InlineData(EInteractionType.Combat, EEnemySpawnType.AfterInteraction, true)]
    public void InteractTarget_OnlyWhereTheTargetMatters(EInteractionType type, EEnemySpawnType? spawn, bool byId) =>
        Assert.Equal(byId ? 1007541u : null,
            Travel.InteractTarget(new QuestStep { InteractionType = type, EnemySpawnType = spawn, DataId = 1007541 }));

    [Theory]
    [InlineData(0.15f, true)]
    [InlineData(2.9f, true)]
    [InlineData(5f, false)]
    public void FailedRoute_NextToTarget_Arrives(float gap, bool expected) =>
        Assert.Equal(expected, Travel.Executor.CloseEnough(new(10, 0, 10), new(10, gap, 10)));

    [Theory]
    [InlineData(EInteractionType.AttuneAetherCurrent, true)]
    [InlineData(EInteractionType.AttuneAethernetShard, true)]
    [InlineData(EInteractionType.Interact, false)]
    public void AttuneAfterFight_TravelsBack(EInteractionType type, bool expected) =>
        Assert.Equal(expected, Travel.RedoAfterFight(new QuestStep { InteractionType = type }));

    [Theory]
    [InlineData(17, 4, true)]
    [InlineData(57, 0, false)]
    [InlineData(15, 43, false)]
    public void PartialRoute_WalksLastBit(float across, float height, bool expected) =>
        Assert.Equal(expected, Travel.Executor.CanWalkStraight(default, new(across, height, 0)));

    [Theory]
    [InlineData("MappingTheRealm has no indexed location for base ID 395 in T155 (Coerthas Central Highlands).", true)]
    [InlineData("vnavmesh stopped following the path at <25.2, 1.0, 0.4>", false)]
    public void UnindexedTarget_UsesPosition(string message, bool expected) =>
        Assert.Equal(expected, Travel.Executor.IsUnindexed(message));

    [Theory]
    [InlineData("No MappingTheRealm route was found to T205 (Lotus Stand) <4.899, -1.929, -0.17>.", true)]
    [InlineData("Move to ExitRange: no. No alternative route was found to T759 (The Doman Enclave) <-0.949, -0, 7.232>.", true)]
    [InlineData("vnavmesh stopped following the path at <25.2, 1.0, 0.4>", false)]
    public void PartialRoute_OnlyWithoutFullRoute(string message, bool expected) =>
        Assert.Equal(expected, Travel.Executor.IsNoRoute(message));

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 14, true)]
    [InlineData(true, 15, false)]
    [InlineData(false, 0, false)]
    public void OldRoute_WaitsUpTo15Seconds(bool pathing, int seconds, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WaitsForOldRoute(pathing, TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(EInteractionType.WalkTo, false, true)]
    [InlineData(EInteractionType.WaitForNpcAtPosition, false, true)]
    [InlineData(EInteractionType.WalkTo, null, false)]
    [InlineData(EInteractionType.AcceptQuest, false, false)]
    [InlineData(EInteractionType.Interact, false, false)]
    public void Follows_OnlyNoMountFollowSteps(EInteractionType type, bool? mount, bool expected) =>
        Assert.Equal(expected, Travel.Follows(new QuestStep { InteractionType = type, Mount = mount }));

    [Fact]
    public void Arrived_OnlyAtPositionWithoutTarget()
    {
        Vector3 goal = new(-175.2f, 10.1f, -605.4f);
        Assert.True(Travel.Executor.Arrived(new Travel.Task(156, goal, null), 156, goal + new Vector3(1, 0, 0)));
        Assert.False(Travel.Executor.Arrived(new Travel.Task(156, goal, null), 156, goal + new Vector3(0, -12, 0)));
        Assert.False(Travel.Executor.Arrived(new Travel.Task(156, goal, 2002231), 156, goal));
        Assert.False(Travel.Executor.Arrived(new Travel.Task(156, goal, null), 155, goal));
    }

    [Fact]
    public void EscortSequence_WalksBetweenFights()
    {
        QuestSequence escort = new() { Steps = [new() { InteractionType = EInteractionType.Combat }, new() { InteractionType = EInteractionType.WaitForNpcAtPosition }] };
        QuestSequence fight = new() { Steps = [new() { InteractionType = EInteractionType.Combat }] };

        Assert.True(Travel.Escorts(escort));
        Assert.False(Travel.Escorts(fight));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Fight_InterruptsOnlyBeforeRoute(bool started, bool vnav, bool expected) =>
        Assert.Equal(expected, Travel.Executor.BeforeRoute(started, vnav));

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, true, false)]
    public void FailedInFight_RetriesAfterFight(bool faulted, bool inCombat, bool questMount, bool expected) =>
        Assert.Equal(expected, Travel.Executor.FightBrokeRoute(faulted, inCombat, questMount));

    [Theory]
    [InlineData(EInteractionType.Action, null, 3f)]
    [InlineData(EInteractionType.Action, 20f, 20f)]
    [InlineData(EInteractionType.Interact, 20f, 0f)]
    public void StopRange_ShootsFromTheStepsDistance(EInteractionType type, float? distance, float expected) =>
        Assert.Equal(expected, Travel.StopRange(new QuestStep { InteractionType = type, StopDistance = distance }));

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void InDuty_WaitsBeforeLeavingZone(bool inDuty, bool inStepZone, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WaitsInDuty(inDuty, inStepZone));

    [Theory]
    [InlineData(60f, true, 9.5f, true)]
    [InlineData(60f, true, 80f, false)]
    [InlineData(60f, false, 9.5f, false)]
    [InlineData(0f, true, 0f, false)]
    public void FollowStep_HoldsBack(float stopWithin, bool inStepZone, float gap, bool expected) =>
        Assert.Equal(expected, Travel.Executor.IsHeldBack(stopWithin, inStepZone, gap));

    [Theory]
    [InlineData(EInteractionType.WaitForNpcAtPosition, 60f)]
    [InlineData(EInteractionType.WalkTo, 60f)]
    [InlineData(EInteractionType.Interact, 0f)]
    public void HoldBack_OnlyOnFollowSteps(EInteractionType type, float expected) =>
        Assert.Equal(expected, Travel.HoldBack(new QuestStep { InteractionType = type, StopDistance = 60 }));

    [Theory]
    [InlineData(EInteractionType.Jump, null, true)]
    [InlineData(EInteractionType.Jump, true, false)]
    [InlineData(EInteractionType.Interact, null, false)]
    [InlineData(EInteractionType.Interact, false, true)]
    public void JumpStep_ArrivesOnFoot(EInteractionType type, bool? mount, bool expected) =>
        Assert.Equal(expected, Travel.OnFoot(new QuestStep { InteractionType = type, Mount = mount }));

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void NoMountStep_WalksOnlyInItsZone(bool walk, bool onFoot, bool inStepZone, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WalksHere(walk, onFoot, inStepZone));

    [Theory]
    [InlineData(true, true, true, false, true)]
    [InlineData(false, true, true, false, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(true, true, false, false, false)]
    [InlineData(true, true, true, true, false)]
    public void MountFalse_GetsOffAtStep(bool onFoot, bool mounted, bool inStepZone, bool questMount, bool expected) =>
        Assert.Equal(expected, Travel.Executor.GetsOff(onFoot, mounted, inStepZone, questMount));

    [Theory]
    [InlineData(212u, false, 129u, true)]
    [InlineData(140u, true, 129u, true)]
    [InlineData(140u, false, 129u, false)]
    [InlineData(212u, false, 140u, false)]
    public void VesperBayTrip_UsesTicket(uint targetZone, bool nearVesperBay, uint currentZone, bool expected) =>
        Assert.Equal(expected, Travel.Executor.UsesVesperTicket(targetZone,
            nearVesperBay ? Travel.Executor.VesperBay + new Vector3(50, 0, 50) : new Vector3(250, 0, 300), currentZone));

    [Fact]
    public void QuestMountAndCarry_NeverTeleport()
    {
        foreach (var options in new[]
                 { Travel.Executor.QuestMountOptions, Travel.Executor.CarryOptions, Travel.Executor.GuiseOptions })
        {
            Assert.False(options.UseAetherytes);
            Assert.False(options.UseAethernet);
            Assert.False(options.UseWarps);
            Assert.False(options.UseChocoboPorter);
        }

        Assert.True(Travel.Executor.QuestMountOptions.UseMount);
        Assert.False(Travel.Executor.CarryOptions.UseMount);
    }

    [Fact]
    public void Escort_GoalIsTheSpot()
    {
        Vector3 follower = new(-369, 14, 133), spot = new(-401, 14, 273);

        Assert.Equal(spot, Travel.Executor.GoalOf(true, follower, spot));
        Assert.Equal(follower, Travel.Executor.GoalOf(false, follower, spot));
        Assert.Equal(spot, Travel.Executor.GoalOf(false, null, spot));
        Assert.Equal(follower, Travel.Executor.GoalOf(true, follower, null));
    }

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, false, true, false)]
    public void Guise_KeptUntilNoRoute(bool inStepZone, bool guised, bool walk, bool noRoute, bool expected) =>
        Assert.Equal(expected, Travel.Executor.KeepsGuise(inStepZone, guised, walk, noRoute));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Carrying_WalksInStepZone(bool inStepZone, bool mountBlocked, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WalksCarrying(inStepZone, mountBlocked));

    [Theory]
    [InlineData(true, true, 14f, true)]
    [InlineData(true, true, 300f, false)]
    [InlineData(true, true, null, false)]
    [InlineData(true, false, 14f, false)]
    [InlineData(false, true, 14f, false)]
    public void NoRouteNearby_IsVnavmesh(bool noRoute, bool inTargetZone, float? left, bool vnavmesh) =>
        Assert.Equal(vnavmesh ? EErrorKind.Vnavmesh : null, Travel.Executor.NoRouteKind(noRoute, inTargetZone, left));
}
