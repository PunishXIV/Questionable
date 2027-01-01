using System.Numerics;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller.Steps;
using Questionable.Controller;
using Questionable.Controller.Steps.Movement;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model.Common;
using Questionable.Tests.AutoGen;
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

    [Theory]
    [InlineData(EInteractionType.EquipRecommended, false)]
    [InlineData(EInteractionType.Craft, true)]
    public void EquipStep_NeedsNoTrip(EInteractionType type, bool travels)
    {
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(9), 255, new QuestStep(type, null, null, 133));
        MoveTo.Factory factory = new(Substitute.For<IClientState>(), null!, null!, [], NullLogger<MoveTo.Factory>.Instance);

        Assert.Equal(travels, factory.CreateAllTasks(quest, sequence, step).Any());
    }

    [Fact]
    public void StepWithoutSpot_GoesToItsZone()
    {
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(9), 3, new QuestStep(EInteractionType.WalkTo, null, null, 155) { TargetTerritoryId = 155 });
        MoveTo.Factory factory = new(Substitute.For<IClientState>(), null!, null!, [], NullLogger<MoveTo.Factory>.Instance);

        Assert.Equal(new Travel.Task(155, null, null), Assert.Single(factory.CreateAllTasks(quest, sequence, step)));
    }

    [Theory]
    [InlineData(EInteractionType.Interact, false, false)]
    [InlineData(EInteractionType.Interact, true, true)]
    [InlineData(EInteractionType.Combat, false, true)]
    public void WayToFight_AvoidsJumps(EInteractionType type, bool ambush, bool expected) =>
        Assert.Equal(expected, Travel.LeadsToFight(new QuestStep { InteractionType = type, Ambush = ambush }));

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

    [Theory]
    [InlineData(0, 613u, true)]
    [InlineData(0, 1188u, false)]
    [InlineData(1, 613u, false)]
    public void PickupInOtherZone_LeavesMount(byte sequence, uint giverZone, bool keeps)
    {
        QuestStep step = new(EInteractionType.AcceptQuest, 1051711, null, giverZone);
        Assert.Equal(keeps, QuestCleanUp.KeepsForPickup(QuestTestData.Seq(sequence, step), step, 613));
    }

    [GameDataFact]
    public void SylphGoobbue_CantFly()
    {
        using var gameData = new Lumina.GameData(GameDataFixture.FindInstalledSqPackDirectory()
                                                 ?? Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar)!);
        var mounts = gameData.GetExcelSheet<Lumina.Excel.Sheets.Mount>()!;
        Assert.False(GameFunctions.CanFly(mounts.GetRow(24)));
        Assert.True(GameFunctions.CanFly(mounts.GetRow(66)));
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
    [InlineData(false, 0f, 3f, 5f)]
    [InlineData(true, 0f, 1.8f, 2f)]
    [InlineData(true, 5f, 1.8f, 2f)]
    [InlineData(true, 65f, 55f, 65f)]
    public void FollowRange_ClosesInOnRestingNpc(bool resting, float behind, float min, float max) =>
        Assert.Equal((min, max), Travel.Executor.FollowRange(resting, behind));

    [Theory]
    [InlineData(7f, false, 5f, false)]
    [InlineData(7f, true, 5f, true)]
    [InlineData(9f, true, 5f, false)]
    [InlineData(7f, false, 65f, true)]
    [InlineData(7f, false, 0f, true)]
    public void LeaderDone_RestsAtTheEnd(float gap, bool resting, float behind, bool expected) =>
        Assert.Equal(expected, Travel.Executor.LeaderDone(gap, resting, behind));

    [Theory]
    [InlineData(true, 1f, 30, false)]
    [InlineData(true, 1f, 61, true)]
    [InlineData(true, 89f, 0, true)] // 4232
    [InlineData(false, 0f, 5, false)]
    [InlineData(false, 0f, 11, true)]
    public void LostLeader_JumpedGoneOrStill(bool loaded, float jump, int still, bool expected) =>
        Assert.Equal(expected, Travel.Executor.LostLeader(loaded, jump, TimeSpan.FromSeconds(still)));

    [Theory]
    [InlineData(1048317u, false, true)]
    [InlineData(1048317u, null, false)]
    [InlineData(1048318u, false, false)]
    public void Leads_TalkBeforeTheFollow(uint walker, bool? mount, bool expected)
    {
        QuestStep talk = new() { InteractionType = EInteractionType.Interact, DataId = 1048317 };
        QuestStep follow = new() { InteractionType = EInteractionType.WalkTo, DataId = walker, Mount = mount, StopDistance = 5 };

        Assert.Equal(expected, Travel.Leads(new() { Steps = [talk, follow] }, talk));
        Assert.False(Travel.Leads(new() { Steps = [follow, talk] }, talk));
    }

    [Theory]
    [InlineData(1040635u, false, 65f)]
    [InlineData(1040635u, null, 0f)]
    [InlineData(2013614u, false, 0f)] // 4886
    public void WalkingNpc_KeepsDistance(uint dataId, bool? mount, float expected)
    {
        QuestStep step = new() { InteractionType = EInteractionType.WalkTo, DataId = dataId, Mount = mount, StopDistance = 65 };

        Assert.Equal(expected, Travel.KeepBehind(step));
        Assert.Equal(65 - expected, Travel.HoldBack(step));
        Assert.Equal(expected > 0, Travel.Escorts(new() { Steps = [step] }));
    }

    [Theory]
    [InlineData(155u, 0.5f, true)]
    [InlineData(155u, 5f, false)]
    [InlineData(156u, 0.5f, false)]
    [InlineData(157u, 0.5f, false)]
    public void KnownSpot_OnlyWhenSingleAndClose(uint zone, float gap, bool expected) =>
        Assert.Equal(expected, Travel.Executor.IsOnlySpot(
            [(155, Vector3.Zero), (156, Vector3.Zero), (156, new(50, 0, 0))], zone, new(gap, 0, 0)));

    [Theory]
    [InlineData(1006751u, 0f, false, true)]
    [InlineData(1006751u, 3f, false, false)]
    [InlineData(1006751u, 0f, true, false)]
    [InlineData(2001481u, 0f, false, false)]
    [InlineData(8u, 0f, false, false)]
    [InlineData(null, 0f, false, false)]
    public void Stands_OnlyForNpcs(uint? dataId, float range, bool walk, bool expected) =>
        Assert.Equal(expected, Travel.Executor.Stands(new Travel.Task(153, Vector3.Zero, dataId, range, walk)));

    [Theory]
    [InlineData(EInteractionType.Interact, 4.5f)]
    [InlineData(EInteractionType.CompleteQuest, 4.5f)]
    [InlineData(EInteractionType.UseItem, 2f)]
    [InlineData(EInteractionType.Emote, 2f)]
    [InlineData(EInteractionType.Combat, 2f)]
    public void StandRange_CloserUnlessTalking(EInteractionType type, float expected) =>
        Assert.Equal(expected, Travel.StandRange(new QuestStep { InteractionType = type }));

    [Theory]
    [InlineData(EInteractionType.Interact, true)]
    [InlineData(EInteractionType.CompleteQuest, true)]
    [InlineData(EInteractionType.UseItem, false)]
    [InlineData(EInteractionType.Emote, false)]
    public void QuestMount_StandsOnlyToTalk(EInteractionType type, bool expected)
    {
        Travel.Task task = new(148, Vector3.Zero, 1058442, StandWithin: Travel.StandRange(new QuestStep { InteractionType = type }));

        Assert.True(Travel.Executor.Stands(task));
        Assert.Equal(expected, Travel.Executor.Stands(task, questMount: true));
    }

    [Fact]
    public void Stands_NeedsPosition() =>
        Assert.False(Travel.Executor.Stands(new Travel.Task(153, null, 1006751)));

    [Theory]
    [InlineData(true, false, false, 2, true)]
    [InlineData(true, false, false, 1, false)]
    [InlineData(false, false, false, 5, false)]
    [InlineData(true, true, false, 5, false)]
    [InlineData(true, false, true, 5, false)]
    public void StandingInFight_FightsBack(bool started, bool following, bool questMount, int seconds, bool expected) =>
        Assert.Equal(expected, Travel.Executor.FightsBack(started, following, questMount, TimeSpan.FromSeconds(seconds)));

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
    [InlineData(EInteractionType.Combat, EEnemySpawnType.OverworldEnemies, false)]
    [InlineData(EInteractionType.Combat, EEnemySpawnType.FateEnemies, false)]
    [InlineData(EInteractionType.Combat, EEnemySpawnType.FinishCombatIfAny, false)]
    [InlineData(EInteractionType.Combat, EEnemySpawnType.AfterInteraction, true)]
    public void InteractTarget_OnlyWhereTheTargetMatters(EInteractionType type, EEnemySpawnType? spawn, bool byId) =>
        Assert.Equal(byId ? 1007541u : null,
            Travel.InteractTarget(new QuestStep { InteractionType = type, EnemySpawnType = spawn, DataId = 1007541 }));

    [Theory]
    [InlineData(EInteractionType.UseItem, 2001983u, true, true)]
    [InlineData(EInteractionType.Combat, 2003039u, true, true)]
    [InlineData(EInteractionType.UseItem, 1005818u, true, false)]
    [InlineData(EInteractionType.UseItem, 2001983u, false, false)]
    public void GroundSpot_TravelsToPosition(EInteractionType type, uint dataId, bool ground, bool byPosition)
    {
        QuestStep step = new(type, dataId, Vector3.One, 154) { GroundTarget = ground, EnemySpawnType = EEnemySpawnType.AfterItemUse };

        Assert.Equal(byPosition ? null : dataId, Travel.InteractTarget(step));
        Assert.Equal(byPosition ? 2f : 0f, Travel.StopRange(new QuestSequence { Steps = [step] }, step));
        Assert.True(Travel.RedoAfterFight(step));
    }

    [Theory]
    [InlineData(EInteractionType.UseItem, null, 395u, true)] // 1516
    [InlineData(EInteractionType.Combat, EEnemySpawnType.AfterItemUse, 2889u, true)] // 1391
    [InlineData(EInteractionType.Combat, EEnemySpawnType.AfterInteraction, 5542u, false)]
    [InlineData(EInteractionType.Interact, null, 9513u, false)]
    [InlineData(EInteractionType.UseItem, null, 1005818u, false)]
    public void ItemOnEnemy_TravelsToPosition(EInteractionType type, EEnemySpawnType? spawn, uint dataId, bool byPosition)
    {
        QuestStep step = new(type, dataId, Vector3.One, 155) { EnemySpawnType = spawn };

        Assert.Equal(byPosition ? null : dataId, Travel.InteractTarget(step));
        Assert.True(Travel.RedoAfterFight(step));
    }

    [Theory]
    [InlineData(EInteractionType.Interact, 2013623u, 2.2f)]
    [InlineData(EInteractionType.Interact, 2013622u, 0f)]
    [InlineData(EInteractionType.Action, 2006655u, 8.7f)]
    [InlineData(EInteractionType.Action, 2006656u, 6f)]
    [InlineData(EInteractionType.Action, 2006657u, 8.4f)]
    [InlineData(EInteractionType.Action, 1016220u, 0.5f)]
    [InlineData(EInteractionType.Action, 1016221u, 8f)]
    public void HighObject_WalksToFloorBelow(EInteractionType type, uint dataId, float lower)
    {
        QuestStep step = new(type, dataId, Vector3.One, 1188) { Action = type == EInteractionType.Action ? EAction.BuffetSanuwa : null };

        Assert.Equal(lower > 0 ? null : dataId, Travel.InteractTarget(step));
        Assert.Equal(1 - lower, MoveTo.Goal(step, Vector3.One).Y);
        Assert.Equal(0, Travel.StopRange(new QuestSequence { Steps = [step] }, step));
        Assert.True(Travel.RedoAfterFight(step));
    }

    [Theory]
    [InlineData(EAction.Trample, true)]
    [InlineData(EAction.BuffetSanuwa, false)]
    public void StaysGrounded_OnlyForTrample(EAction action, bool expected) =>
        Assert.Equal(expected, Travel.StaysGrounded(new QuestStep { InteractionType = EInteractionType.Action, Action = action }));

    [Fact]
    public void GroundSpot_NeedsPosition() =>
        Assert.Equal(2003039u, Travel.InteractTarget(new QuestStep(EInteractionType.UseItem, 2003039, null, 152) { GroundTarget = true }));

    [Theory]
    [InlineData(EInteractionType.AttuneAetherCurrent, 300u, true)]
    [InlineData(EInteractionType.Interact, 300u, true)]
    [InlineData(EInteractionType.UseItem, null, true)]
    [InlineData(EInteractionType.WalkTo, 300u, false)]
    [InlineData(EInteractionType.WaitForNpcAtPosition, 300u, false)]
    public void StepAfterFight_TravelsBack(EInteractionType type, uint? dataId, bool expected) =>
        Assert.Equal(expected, Travel.RedoAfterFight(new QuestStep { InteractionType = type, DataId = dataId }));

    [Theory]
    [InlineData(EInteractionType.WalkTo, false, true)]
    [InlineData(EInteractionType.WaitForNpcAtPosition, false, true)]
    [InlineData(EInteractionType.WalkTo, null, false)]
    [InlineData(EInteractionType.AcceptQuest, false, false)]
    [InlineData(EInteractionType.Interact, false, false)]
    public void Follows_OnlyNoMountFollowSteps(EInteractionType type, bool? mount, bool expected) =>
        Assert.Equal(expected, Travel.Follows(new QuestStep { InteractionType = type, Mount = mount }));

    [Fact]
    public void EscortSequence_WalksBetweenFights()
    {
        QuestSequence escort = new() { Steps = [new() { InteractionType = EInteractionType.Combat }, new() { InteractionType = EInteractionType.WaitForNpcAtPosition }] };
        QuestSequence fight = new() { Steps = [new() { InteractionType = EInteractionType.Combat }] };

        Assert.True(Travel.Escorts(escort));
        Assert.False(Travel.Escorts(fight));
    }

    [Theory]
    [InlineData(false, 1, EInteractionType.WaitForNpcAtPosition, true)]
    [InlineData(false, 2, EInteractionType.WalkTo, true)]
    [InlineData(false, 1, EInteractionType.WalkTo, false)]
    [InlineData(null, 2, EInteractionType.WaitForNpcAtPosition, false)]
    public void FollowStage_StaysWithNpc(bool? mount, int steps, EInteractionType type, bool expected)
    {
        QuestStep step = new() { InteractionType = type, Mount = mount };
        QuestSequence sequence = new() { Steps = [.. Enumerable.Repeat(step, steps)] };

        Assert.Equal(expected, Travel.StaysWithNpc(sequence, step));
    }

    [Fact]
    public void TalkBetweenWalks_MayTeleport()
    {
        QuestStep walk = new() { InteractionType = EInteractionType.WalkTo, Mount = false };
        QuestStep talk = new() { InteractionType = EInteractionType.Interact, Mount = false };

        Assert.False(Travel.StaysWithNpc(new() { Steps = [talk, walk, walk] }, talk));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void Fight_InterruptsOnlyBeforeRoute(bool started, bool following, bool expected) =>
        Assert.Equal(expected, Travel.Executor.BeforeRoute(started, following));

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
        Assert.Equal(expected, Travel.StopRange(new QuestSequence(), new QuestStep { InteractionType = type, DataId = 1, StopDistance = distance }));

    [Theory]
    [InlineData(EAction.BuffetSanuwa, null, 15f)]
    [InlineData(EAction.Roar, null, 15f)]
    [InlineData(EAction.Roar, 5f, 5f)]
    [InlineData(EAction.BuffetGriffin, null, 3f)]
    [InlineData(EAction.Cure, null, 3f)]
    public void StopRange_UsesTheActionsRange(EAction action, float? distance, float expected) =>
        Assert.Equal(expected, Travel.StopRange(new QuestSequence(),
            new QuestStep { InteractionType = EInteractionType.Action, Action = action, DataId = 1, StopDistance = distance }));

    [Theory]
    [InlineData(5, EEnemySpawnType.AutoOnEnterArea, 2)]
    [InlineData(6, EEnemySpawnType.AutoOnEnterArea, 0)]
    [InlineData(5, EEnemySpawnType.OverworldEnemies, 0)]
    public void StopRange_AmbushOnAnObject(float objectX, EEnemySpawnType spawn, float expected)
    {
        QuestStep ambush = new(EInteractionType.Combat, dataId: null, new(5, 0, 0), 155) { EnemySpawnType = spawn };
        QuestSequence sequence = new() { Steps = [ambush, new QuestStep(EInteractionType.Interact, 2002170, new(objectX, 0, 0), 155)] };

        Assert.Equal(expected, Travel.StopRange(sequence, ambush));
    }

    [Theory]
    [InlineData(10f, 10f, true)]
    [InlineData(null, 0f, false)]
    public void MarkerFight_TakesAnyHeight(float? distance, float range, bool anyHeight)
    {
        QuestStep fight = new(EInteractionType.Combat, dataId: null, Vector3.One, 814)
            { EnemySpawnType = EEnemySpawnType.OverworldEnemies, StopDistance = distance };

        Assert.Equal(range, Travel.StopRange(new QuestSequence { Steps = [fight] }, fight));
        Assert.Equal(anyHeight, Travel.AnyHeight(fight));
    }

    [Fact]
    public void WithoutJumps_GoesStraightToNpc() =>
        Assert.False(Travel.Executor.Stands(new(815, Vector3.Zero, 1031035), withoutJumps: true));

    [Fact]
    public void ExactSpot_SnapsToGround()
    {
        Assert.Equal(10, Travel.Executor.FloorRange(new(817, Vector3.One, null), escort: false));
        Assert.Equal(0, Travel.Executor.FloorRange(new(817, Vector3.One, null, 2), escort: false));
        Assert.Equal(0, Travel.Executor.FloorRange(new(817, Vector3.One, 1031035), escort: false));
        Assert.Equal(0, Travel.Executor.FloorRange(new(817, null, null), escort: false));
    }

    [Fact]
    public void Escort_FindsFloorAboveMarker() =>
        Assert.True(Travel.Executor.FloorRange(new(620, new(-256.74f, 248.76f, 550.66f), 1048317), escort: true) > 264.03f - 248.76f);

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void InDuty_WaitsBeforeLeavingZone(bool inDuty, bool inStepZone, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WaitsInDuty(inDuty, inStepZone));

    [Theory]
    [InlineData(5.8f, 8f, true, true)]
    [InlineData(5.8f, 9.1f, false, false)]
    [InlineData(5.8f, 10.5f, false, true)]
    [InlineData(5.8f, 2f, true, false)]
    [InlineData(12f, 8f, true, false)]
    public void Guide_WalksAlong(float toPlayer, float toSpot, bool lacksIcon, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WalksAlong(toPlayer, toSpot, lacksIcon));

    [Theory]
    [InlineData(EInteractionType.Interact, null, true)]
    [InlineData(EInteractionType.Interact, (ushort)133, false)]
    [InlineData(EInteractionType.UseItem, null, false)]
    public void NeedsIcon_OnlyForTalks(EInteractionType type, ushort? target, bool expected) =>
        Assert.Equal(expected, Travel.NeedsIcon(new QuestStep(type, 1038578, null, 962) { TargetTerritoryId = target }));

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
    [InlineData(EInteractionType.Action, 60f)]
    [InlineData(EInteractionType.Interact, 0f)]
    public void HoldBack_OnlyWithinReach(EInteractionType type, float expected) =>
        Assert.Equal(expected, Travel.HoldBack(new QuestStep { InteractionType = type, StopDistance = 60 }));

    [Fact]
    public void HangingPlants_HoldBack()
    {
        string file = typeof(EmbeddedQuest).Assembly.GetManifestResourceNames().Single(x => x.Contains("/3698_", StringComparison.Ordinal));
        Assert.Equal([3f, 3f, 3f], new EmbeddedQuest(file).ReadFilled().QuestSequence.Single(x => x.Sequence == 2).Steps.Select(Travel.HoldBack));
    }

    [Theory]
    [InlineData(EInteractionType.Jump, null, true)]
    [InlineData(EInteractionType.Jump, true, false)]
    [InlineData(EInteractionType.Interact, null, false)]
    [InlineData(EInteractionType.Interact, false, true)]
    public void JumpStep_ArrivesOnFoot(EInteractionType type, bool? mount, bool expected) =>
        Assert.Equal(expected, Travel.OnFoot(new QuestStep { InteractionType = type, Mount = mount }));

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
        Assert.True(Travel.Executor.CarryOptions.UseJumps); // 4420
    }

    [Theory]
    [InlineData(true, 1u, false, false, true)]
    [InlineData(true, null, true, false, true)]
    [InlineData(false, null, false, true, true)]
    [InlineData(true, null, false, false, false)] // 3313
    [InlineData(false, null, true, false, false)]
    public void Company_NoJumps(bool walk, uint? leader, bool stayInZone, bool escort, bool expected) =>
        Assert.Equal(expected, Travel.Executor.HasCompany(new(1, null, null, Walk: walk, Leader: leader, StayInZone: stayInZone), escort));

    [Theory]
    [InlineData(true, 0, nameof(ETaskResult.TaskComplete))]
    [InlineData(true, 40, nameof(ETaskResult.TaskComplete))]
    [InlineData(false, 29, nameof(ETaskResult.StillRunning))]
    [InlineData(false, 30, null)]
    public void MissingTarget_WaitsThenFails(bool here, int seconds, string? expected) =>
        Assert.Equal(expected, Travel.Executor.AwaitTarget(here, TimeSpan.FromSeconds(seconds))?.ToString());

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
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    public void Guise_KeptInStepZone(bool inStepZone, bool guised, bool walk, bool expected) =>
        Assert.Equal(expected, Travel.Executor.KeepsGuise(inStepZone, guised, walk));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void Carrying_WalksInStepZone(bool inStepZone, bool mountBlocked, bool expected) =>
        Assert.Equal(expected, Travel.Executor.WalksCarrying(inStepZone, mountBlocked));
}
