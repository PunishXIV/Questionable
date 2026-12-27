using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller;
using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Interactions;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ActionStepTests
{
    private const byte SpellActionType = 1;
    private const byte ItemActionType = 2;
    private readonly InterruptHandler.ActionConfirmations _confirmations = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedConfirmation_CompletesNothing(bool accepted)
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(accepted, accepted ? Request(41) : null, _confirmations.Version);
        _confirmations.Observe(42);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
    }

    [Fact]
    public void RejectedAction_CannotBorrowSequence()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(false, Request(41), _confirmations.Version);
        _confirmations.Observe(41);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnrelatedConfirmation_StillFailsAtLimit(bool withFlags)
    {
        var executor = CreateExecutor(withFlags, movedCloser: true);
        for (int i = 0; i < 10; ++i)
            executor.RecordAttempt(false, null, _confirmations.Version);
        _confirmations.Observe(42);

        Assert.Throws<TaskException>(() => executor.Update(() => ETaskResult.StillRunning));
    }

    [Fact]
    public void RefusedOnObject_FirstLimitMovesCloser()
    {
        var executor = CreateExecutor();
        for (int i = 0; i < 10; ++i)
            executor.RecordAttempt(false, null, _confirmations.Version);

        Assert.Equal(ETaskResult.CreateNewTasks, executor.Update(() => ETaskResult.StillRunning));
    }

    [Fact]
    public void MatchingConfirmation_SurvivesLaterEffect()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(41), _confirmations.Version);
        _confirmations.Observe(41);
        _confirmations.Observe(42);

        Assert.Equal(ETaskResult.TaskComplete, executor.Update());
    }

    [Fact]
    public void StaleConfirmation_IsIgnored()
    {
        _confirmations.Observe(41);
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(41), _confirmations.Version);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
        _confirmations.Observe(41);
        Assert.Equal(ETaskResult.TaskComplete, executor.Update());
    }

    [Fact]
    public void LateConfirmation_SurvivesRejectedRetry()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(41), _confirmations.Version);
        executor.RecordAttempt(false, null, _confirmations.Version);
        _confirmations.Observe(41);

        Assert.Equal(ETaskResult.TaskComplete, executor.Update());
    }

    [Fact]
    public void AcceptedNoSequence_WaitsForConfirmation()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(), _confirmations.Version);
        _confirmations.Observe(42);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(3, 4)]
    [InlineData(10, 11)]
    public void ItemUse_WaitsForItsCast(int castSeconds, int expected) =>
        Assert.Equal(TimeSpan.FromSeconds(expected), UseItem.UseTime(castSeconds));

    [Theory]
    [InlineData(true, 1, 0, true)]
    [InlineData(true, 1, 1, false)]
    [InlineData(false, 1, 0, false)]
    public void InterruptedItem_UsedUpOnlyWhenGone(bool sameTask, int before, int now, bool expected) =>
        Assert.Equal(expected, UseItem.IsUsedUp(sameTask, before, now));

    [Fact]
    public void QueuedAction_IsNotStarted()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(), _confirmations.Version);
        Assert.False(executor.WasStarted);

        executor.RecordAttempt(true, Request(41), _confirmations.Version);
        Assert.True(executor.WasStarted);
    }

    [Fact]
    public void ConfirmedWithFlags_WaitsForFlags()
    {
        var executor = CreateExecutor(withFlags: true);
        executor.RecordAttempt(true, Request(41), _confirmations.Version);
        _confirmations.Observe(41);

        Assert.Equal(ETaskResult.StillRunning, executor.Update(() => ETaskResult.StillRunning));
        for (ushort i = 100; i < 140; ++i)
            _confirmations.Observe(i);
        Assert.Equal(ETaskResult.StillRunning, executor.Update(() => ETaskResult.StillRunning));
        Assert.Equal(ETaskResult.TaskComplete, executor.Update(() => ETaskResult.TaskComplete));
    }

    [Fact]
    public void ZeroSequence_IsNotConfirmation()
    {
        _confirmations.Observe(0);
        Assert.Equal(0, _confirmations.Version);
        Assert.False(_confirmations.Contains(Request(0), -1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void QueuedRequest_CompletesOnSpellAndTarget(bool accepted)
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(accepted, Request(), _confirmations.Version);
        _confirmations.Observe(41, SpellActionType, 120, 999);
        _confirmations.Observe(42, SpellActionType, 135, 123);
        _confirmations.Observe(43, ItemActionType, 120, 123);
        Assert.Equal(ETaskResult.StillRunning, executor.Update());

        _confirmations.Observe(44, SpellActionType, 120, 123);
        Assert.Equal(ETaskResult.TaskComplete, executor.Update());
    }

    [Fact]
    public void QueuedRequest_IgnoresEarlierEffect()
    {
        _confirmations.Observe(41, SpellActionType, 120, 123);
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(), _confirmations.Version);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
    }

    [Fact]
    public void ActionRequestWithDifferentSequence_Waits()
    {
        var executor = CreateExecutor();
        executor.RecordAttempt(true, Request(41), _confirmations.Version);
        _confirmations.Observe(42, SpellActionType, 120, 123);

        Assert.Equal(ETaskResult.StillRunning, executor.Update());
    }

    private static InterruptHandler.ActionRequest Request(ushort? sequence = null) =>
        new(SpellActionType, 120, 123, sequence);

    private ActionStep.UseOnObjectExecutor CreateExecutor(bool withFlags = false, bool movedCloser = false)
    {
        var interrupt = (InterruptHandler)RuntimeHelpers.GetUninitializedObject(typeof(InterruptHandler));
        typeof(InterruptHandler).GetField("<Confirmations>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(interrupt, _confirmations);
        var condition = Substitute.For<ICondition>();
        condition[ConditionFlag.Casting].Returns(true);
        var executor = new ActionStep.UseOnObjectExecutor(null!, interrupt, condition,
            NullLogger<ActionStep.UseOnObjectExecutor>.Instance, new FakeQuestGameState(), null!, null!);
        var task = new ActionStep.UseOnObject(123, QuestTestData.CreateQuest(new QuestId(92)), EAction.Cure,
            withFlags ? [new QuestWorkValue(16), null, null, null, null, null] : [], MovedCloser: movedCloser);
        typeof(TaskExecutor<ActionStep.UseOnObject>).GetProperty("Task", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(executor, task);
        return executor;
    }

    [Fact]
    public void BlueMageSlot_PicksFirstFreeOrSkips()
    {
        uint[] slots = [11385, 0, 11386, 0];
        Assert.Null(ActionStep.UseOnObjectExecutor.BlueMageSlot(slots, 11385));
        Assert.Equal(1, ActionStep.UseOnObjectExecutor.BlueMageSlot(slots, 11387));
        Assert.Equal(-1, ActionStep.UseOnObjectExecutor.BlueMageSlot([1, 2], 11387));
    }

    [Theory]
    [InlineData(false, true, 0, true)]
    [InlineData(true, true, 0, false)]
    [InlineData(false, false, 0, false)]
    [InlineData(false, true, 5, false)]
    public void RefusedInAir_LandsFirst(bool accepted, bool flying, int landings, bool expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.LandsFirst(accepted, flying, landings));

    [Theory]
    [InlineData(EAction.Trample, false, false, true)]
    [InlineData(EAction.Trample, true, false, false)]
    [InlineData(EAction.Trample, false, true, false)]
    [InlineData(EAction.Esuna, false, false, false)]
    public void RefusedOffMount_LostMount(EAction action, bool mounted, bool accepted, bool expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.LostMount(action, mounted, accepted));

    [Theory]
    [InlineData(EAction.SecondBattlehorn, 2, true)]
    [InlineData(EAction.FirstBattlehorn, 2, true)]
    [InlineData(EAction.SecondBattlehorn, 0, false)]
    public void RefusedHorn_BeastOut(EAction action, byte activeHorn, bool expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.BeastOut(action, () => activeHorn));

    [Theory]
    [InlineData(0, true)]
    [InlineData(20, false)]
    public void OutOfMana_WaitsBriefly(int waited, bool expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.WaitsForMana(TimeSpan.FromSeconds(waited)));

    [Theory]
    [InlineData(Job.BLM, 3, 149u)]
    [InlineData(Job.BLM, -1, 16506u)]
    [InlineData(Job.BLM, 0, null)]
    [InlineData(Job.WHM, 3, null)]
    public void ManaSkill_FollowsElement(Job job, int elementStance, uint? expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.ManaSkill(job, elementStance));

    [Theory]
    [InlineData(2008661u, false, true)]
    [InlineData(2008661u, true, false)]
    [InlineData(null, false, false)]
    public void RefusedOnObject_MovesCloserOnce(uint? dataId, bool movedCloser, bool expected) =>
        Assert.Equal(expected, ActionStep.UseOnObjectExecutor.RetriesCloser(dataId, movedCloser));

    [Fact]
    public void OtherAction_NeverReadsGauge() =>
        Assert.False(ActionStep.UseOnObjectExecutor.BeastOut(EAction.Esuna, () => throw new InvalidOperationException()));

    [Fact]
    public void ItemUse_RefusedOnlyByToastAfterUse()
    {
        DateTime usedAt = new(2026, 11, 6, 12, 0, 0);
        Assert.True(UseItem.ExecutorBase<UseItem.UseOnSelf>.IsRefusalOfLastUse(true, usedAt, usedAt.AddSeconds(2)));
        Assert.False(UseItem.ExecutorBase<UseItem.UseOnSelf>.IsRefusalOfLastUse(true, usedAt, usedAt.AddSeconds(2.1)));
        Assert.False(UseItem.ExecutorBase<UseItem.UseOnSelf>.IsRefusalOfLastUse(false, usedAt, usedAt.AddSeconds(1)));
        Assert.False(UseItem.ExecutorBase<UseItem.UseOnSelf>.IsRefusalOfLastUse(true, null, usedAt));
    }

    [Theory]
    [InlineData(0, true, true, false)]
    [InlineData(1, true, false, true)]
    [InlineData(1, false, true, true)]
    [InlineData(1, false, false, false)]
    public void Approach_WaitsForWalkAndDismount(int approaches, bool walking, bool mounted, bool expected)
    {
        Assert.Equal(expected, UseItem.UseOnObjectExecutor.WaitsForApproach(approaches, walking, mounted));
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(1, true, false)]
    [InlineData(5, false, false)]
    public void FailedWalk_NoSecondApproach(int approaches, bool walkFailed, bool expected) =>
        Assert.Equal(expected, UseItem.UseOnObjectExecutor.CanApproach(approaches, walkFailed));

    [Theory]
    [InlineData(1, 3.75f)] // 1273
    [InlineData(4, 0.75f)] // 153
    [InlineData(5, 0.5f)]
    public void EachApproach_GetsCloser(int attempt, float expected) =>
        Assert.Equal(expected, UseItem.UseOnObjectExecutor.ApproachRange(attempt));

    [Theory]
    [InlineData(3632u, 3617u, true, 3632u)]
    [InlineData(3632u, 3617u, false, 3617u)]
    [InlineData(3617u, 3617u, true, 3617u)]
    public void SwappedSkill_TriesOwnFirst(uint own, uint adjusted, bool ownUsable, uint expected) =>
        Assert.Equal(expected, Questionable.Functions.GameFunctions.PickActionId(own, adjusted, id => id == own && ownUsable));

    [Theory]
    [InlineData(53u, 54u, ActionManager.UseActionMode.Queue)]
    [InlineData(53u, 53u, ActionManager.UseActionMode.None)]
    public void SwappedSkill_SkipsTheSwap(uint actionId, uint adjusted, ActionManager.UseActionMode expected) =>
        Assert.Equal(expected, Questionable.Functions.GameFunctions.PickMode(actionId, adjusted));

    [Theory]
    [InlineData(EAction.HeavyShot, 3)]
    [InlineData(EAction.Trample, 2)]
    public void MoveCloser_DismountsForGroundSkill(EAction action, int count)
    {
        var tasks = ActionStep.UseOnObjectExecutor.MoveCloser(new Questionable.Controller.Steps.Movement.Travel.Task(152, System.Numerics.Vector3.Zero, 2000943),
            new ActionStep.UseOnObject(2000943, null, action, null));
        Assert.Equal(count, tasks.Count);
        Assert.Equal(count == 3, tasks[1] is Questionable.Controller.Steps.Common.MountStep.UnmountTask);
    }
}
