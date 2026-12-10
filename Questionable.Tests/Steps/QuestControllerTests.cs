using Questionable.Controller;
using Questionable.Functions;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestControllerTests
{
    [Fact]
    public void StopKind_NamesProblemOrFinished()
    {
        Assert.Equal("Stuck", QuestController.StopKindName(EProblemKind.Stuck, finished: false));
        Assert.Equal("Finished", QuestController.StopKindName(null, finished: true));
        Assert.Equal("", QuestController.StopKindName(null, finished: false));
    }

    [Theory]
    [InlineData(MainScenarioQuestState.Unavailable, false, true)]
    [InlineData(MainScenarioQuestState.Unavailable, true, false)]
    [InlineData(MainScenarioQuestState.Available, false, false)]
    public void FinishedQuest_NotKeptAsCurrent(MainScenarioQuestState msqState, bool finished, bool expected) =>
        Assert.Equal(expected, QuestController.KeepsStarted(msqState, finished));

    [Fact]
    public void StopCommand_IsPlayerStopped()
    {
        Assert.Equal("PlayerStopped", QuestController.StopKindName(null, finished: false, byCommand: true));
        Assert.Equal("Stuck", QuestController.StopKindName(EProblemKind.Stuck, finished: false, byCommand: true));
    }

    [Fact]
    public void AcceptStall_CountsFromTheAcceptWait()
    {
        DateTime step = new(2026, 11, 22, 17, 50, 7);
        DateTime wait = new(2026, 11, 22, 17, 50, 42);
        Assert.Equal(wait, QuestController.AcceptStallStart(step, wait));
        Assert.Equal(step, QuestController.AcceptStallStart(step, null));
        Assert.Equal(step, QuestController.AcceptStallStart(step, step.AddSeconds(-1)));
    }

    [Fact]
    public void MeshBuild_WaitsUpToFiveMinutes()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0);
        Assert.False(QuestController.MeshWaitAllowed(null, now));
        Assert.True(QuestController.MeshWaitAllowed(now.AddMinutes(-4), now));
        Assert.False(QuestController.MeshWaitAllowed(now.AddMinutes(-6), now));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void WaitingStop_IsNotReported(bool byHand, bool waiting, bool skips) =>
        Assert.Equal(skips, QuestReporter.SkipsReport(byHand ? EProblemKind.PlayerStopped : EProblemKind.Stuck, waiting));
}
