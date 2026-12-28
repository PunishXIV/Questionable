using Questionable.Controller;
using Questionable.Functions;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestControllerTests
{
    [Theory]
    [InlineData(EInteractionType.CompleteQuest, false, true)]
    [InlineData(EInteractionType.CompleteQuest, true, false)]
    [InlineData(EInteractionType.Interact, false, false)]
    public void HandIn_ChecksCurrentJob(EInteractionType type, bool switchesJob, bool expected)
    {
        var step = new QuestStep { InteractionType = type };
        var first = new QuestStep { InteractionType = switchesJob ? EInteractionType.SwitchClass : EInteractionType.Interact };

        Assert.Equal(expected, QuestController.IsHandInOnThisJob(QuestTestData.Seq(255, first, step), step));
    }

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

    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(1, 4, false)]
    [InlineData(0, 1, false)]
    public void LostNpc_StopsAfterThreeTries(int step, int tries, bool expected) =>
        Assert.Equal(expected, QuestController.CanRestart(step, tries));

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void WaitingStop_IsNotReported(bool byHand, bool waiting, bool skips) =>
        Assert.Equal(skips, QuestReporter.SkipsReport(byHand ? EProblemKind.PlayerStopped : EProblemKind.Stuck, waiting));
}
