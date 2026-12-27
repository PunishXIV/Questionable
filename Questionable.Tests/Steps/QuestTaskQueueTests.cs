using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller;
using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Questionable.Controller.Steps.Shared;
using Questionable.Controller.Utils;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestTaskQueueTests
{
    [Theory]
    [InlineData(nameof(QuestController.EAutomationType.Automatic), 0, 1, true)]
    [InlineData(nameof(QuestController.EAutomationType.SingleQuestB), 0, 255, true)]
    [InlineData(nameof(QuestController.EAutomationType.Automatic), 0, 0, false)]
    [InlineData(nameof(QuestController.EAutomationType.Manual), 0, 1, false)]
    [InlineData(nameof(QuestController.EAutomationType.Automatic), null, null, false)]
    public void Skip_ContinuesOnlyRunningMovedStep(string automation, int? before, int? after, bool expected) =>
        Assert.Equal(expected, QuestController.ContinuesAfterSkip(
            Enum.Parse<QuestController.EAutomationType>(automation), before, after));

    [Theory]
    [InlineData(false, true, 2)]
    [InlineData(false, false, 1)]
    public void Skip_KeepsQuestAndAdvancesOnStop(bool automatic, bool hasExecutor, int stepCount)
    {
        using var context = new SkipTestContext(automatic, stepCount);
        if (hasExecutor)
            context.Queue.StartTask(new WaitAtEnd.StepOrSequenceExecutor(), new WaitAtEnd.StepOrSequence());
        context.Queue.Enqueue(new WaitAtEnd.NextStep(context.Progress.Quest.Id, context.Progress.Sequence));

        context.Controller.Skip(context.Progress.Quest.Id, context.Progress.Sequence);

        Assert.Same(context.Progress, context.Controller.CurrentQuest);
        Assert.Equal(stepCount == 1 ? 255 : 1, context.Progress.Step);
        Assert.Equal(QuestController.EAutomationType.Manual, context.Controller.AutomationType);
        Assert.True(context.Queue.AllTasksComplete);
        Assert.Equal(automatic ? ["notify", "/after-stop"] : Array.Empty<string>(), context.StopEffects);
    }

    [Theory]
    [InlineData(false)]
    public void Skip_KeepsIdleNormalQuest(bool automatic)
    {
        using var context = new SkipTestContext(automatic, 2);

        context.Controller.Skip(context.Progress.Quest.Id, context.Progress.Sequence);

        Assert.Same(context.Progress, context.Controller.CurrentQuest);
        Assert.Equal(1, context.Progress.Step);
        Assert.Equal(QuestController.EAutomationType.Manual, context.Controller.AutomationType);
        Assert.True(context.Queue.AllTasksComplete);
        Assert.Equal(automatic ? ["notify", "/after-stop"] : Array.Empty<string>(), context.StopEffects);
    }

    [Theory]
    [InlineData(124, 2)]
    [InlineData(123, 1)]
    public void Skip_RejectsStaleQuestOrSequence(ushort questId, byte sequence)
    {
        using var context = new SkipTestContext(automatic: true, stepCount: 2);
        context.Queue.StartTask(new WaitAtEnd.StepOrSequenceExecutor(), new WaitAtEnd.StepOrSequence());
        var originalStepProgress = context.Progress.StepProgress;

        context.Controller.Skip(new QuestId(questId), sequence);

        Assert.Same(context.Progress, context.Controller.CurrentQuest);
        Assert.Equal(0, context.Progress.Step);
        Assert.Same(originalStepProgress, context.Progress.StepProgress);
        Assert.Equal(QuestController.EAutomationType.Manual, context.Controller.AutomationType);
        Assert.True(context.Queue.AllTasksComplete);
        Assert.Equal(["notify", "/after-stop"], context.StopEffects);
    }

    [Theory]
    [InlineData(null, "/logout")]
    [InlineData(2, "/shutdown")]
    public void FinishedStop_RunsEndActions(int? picked, string expected)
    {
        using var context = new SkipTestContext(automatic: true, stepCount: 1, problemStops: false);
        context.Controller.EndActionOnce = (Configuration.EEndAction?)picked;
        context.Controller.StartedAnyTask = true;

        context.Controller.StopFinished("No quest active");

        Assert.Equal(["notify", "/after-stop", expected], context.StopEffects);
        Assert.Null(context.Controller.EndActionOnce);
    }

    [Fact]
    public void ProblemStop_DropsOneTimePick()
    {
        using var context = new SkipTestContext(automatic: true, stepCount: 1, problemStops: false);
        context.Controller.EndActionOnce = Configuration.EEndAction.CloseGame;

        context.Controller.Stop("Task failed to update");

        Assert.Equal(["notify"], context.StopEffects);
        Assert.Null(context.Controller.EndActionOnce);
    }

    [Theory]
    [InlineData(typeof(UseItem.UseOnObjectExecutor), true, true, true)]
    [InlineData(typeof(UseItem.UseOnObjectExecutor), false, true, false)]
    [InlineData(typeof(MoveTo.Executor), true, true, true)]
    [InlineData(typeof(MoveTo.Executor), false, false, false)]
    [InlineData(typeof(Capture.Executor), true, false, false)]
    [InlineData(typeof(Combat.Executor), true, true, false)]
    [InlineData(typeof(Combat.Executor), false, false, false)]
    public void FailedWalk_FightsOrRetriesItem(Type executor, bool inCombat, bool survives, bool startsFight)
    {
        using var context = new SkipTestContext(automatic: true, stepCount: 1);
        context.RunExecutor(executor, inCombat);

        Assert.Equal(survives, context.Controller.SurvivesFailedWalk(MovementController.PathfindingFailureReason.ProviderFault));

        Assert.Equal(startsFight, context.Queue.RemainingTasks.OfType<Combat.Task>().Any());
        Assert.Equal(startsFight, context.Queue.CurrentTaskExecutor == null);
    }

    [Fact]
    public void CancelledWalk_StillStops()
    {
        using var context = new SkipTestContext(automatic: true, stepCount: 1);
        context.RunExecutor(typeof(UseItem.UseOnObjectExecutor), inCombat: true);

        Assert.False(context.Controller.SurvivesFailedWalk(MovementController.PathfindingFailureReason.Cancelled));
    }

    private sealed class SkipTestContext : IDisposable
    {
        private readonly ExternalOperationFixture _operations = new();
        private readonly HighlightObject _highlight;

        public QuestController Controller { get; }
        public QuestController.QuestProgress Progress { get; }
        public TaskQueue Queue { get; } = new(NullLogger.Instance);
        public List<string> StopEffects { get; } = [];

        public void RunExecutor(Type type, bool inCombat)
        {
            _operations.Condition[ConditionFlag.InCombat].Returns(inCombat);
            TestQuestController.Set(Controller, "_condition", _operations.Condition);
            Type parent = typeof(MiniTaskController<QuestController>);
            parent.GetField("_condition", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Controller, _operations.Condition);
            parent.GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Controller, NullLogger<QuestController>.Instance);
            Queue.CurrentTaskExecutor = type == typeof(MoveTo.Executor)
                ? new MoveTo.Executor(_operations.Movement, _operations.Objects)
                : (ITaskExecutor)RuntimeHelpers.GetUninitializedObject(type);
        }

        public SkipTestContext(bool automatic, int stepCount, bool problemStops = true)
        {
            _highlight = new HighlightObject(_operations.Framework, new(), _operations.Condition, _operations.Objects);
            var quest = QuestTestData.CreateQuest(new QuestId(123),
                QuestTestData.Seq(2, Enumerable.Range(0, stepCount).Select(_ => new QuestStep()).ToArray()));
            Progress = new(quest, sequence: 2);
            var tracker = new QuestProgressTracker(null!, null!, _highlight, NullLogger<QuestProgressTracker>.Instance)
            {
                StartedQuest = Progress,
            };

            var configuration = new Configuration();
            configuration.Stop.RunCommandAfterStop = true;
            configuration.Stop.RunAfterProblemStop = problemStops;
            configuration.Stop.EndAction = problemStops ? Configuration.EEndAction.None : Configuration.EEndAction.LogOut;
            configuration.Stop.CommandAfterStop = "/after-stop";
            Controller = TestQuestController.Create(Queue, _operations, _highlight, tracker, configuration,
                stopPolicy: new QuestStopPolicy(configuration, _ => StopEffects.Add("notify"), _ => { },
                    StopEffects.Add, Substitute.For<IChatGui>(), NullLogger<QuestStopPolicy>.Instance));
            Controller.AutomationType = automatic
                ? QuestController.EAutomationType.Automatic
                : QuestController.EAutomationType.Manual;
        }

        public void Dispose()
        {
            _highlight.Dispose();
            _operations.Dispose();
        }
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(1, null)]
    public void StepDone_RejectsOldSequence(int stepCount, int? completedSequence)
    {
        QuestId questId = new(123);
        var quest = QuestTestData.CreateQuest(questId,
            QuestTestData.Seq(1, new QuestStep()),
            QuestTestData.Seq(2, Enumerable.Range(0, stepCount).Select(_ => new QuestStep()).ToArray()));
        var progress = new QuestController.QuestProgress(quest, sequence: 2);
        progress.IncreasePointMenuCounter();
        var originalStepProgress = progress.StepProgress;
        var tracker = new QuestProgressTracker(null!, null!, null!, NullLogger<QuestProgressTracker>.Instance)
        {
            SimulatedQuest = progress,
        };
        using var operations = new ExternalOperationFixture();

        var controller = TestQuestController.Create(operations: operations, tracker: tracker);

        controller.IncreaseStepCount(questId, completedSequence);

        Assert.Same(progress, controller.CurrentQuest);
        Assert.Equal((byte)2, progress.Sequence);
        if (completedSequence == 1)
        {
            Assert.Equal(0, progress.Step);
            Assert.Same(originalStepProgress, progress.StepProgress);
            Assert.Equal(1, progress.StepProgress.PointMenuCounter);
        }
        else
        {
            Assert.Equal(stepCount == 1 ? 255 : 1, progress.Step);
            Assert.NotSame(originalStepProgress, progress.StepProgress);
            Assert.Equal(0, progress.StepProgress.PointMenuCounter);
        }
    }
}
