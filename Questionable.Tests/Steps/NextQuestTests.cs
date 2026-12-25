using ECommons.ExcelServices;
using NSubstitute;
using Questionable.Controller.Steps.Common;
using Questionable.Domain;
using Questionable.Model.Questing;
using Xunit;
using static Questionable.Tests.TestData.QuestTestData;

namespace Questionable.Tests.Steps;

public sealed class NextQuestTests
{
    private static readonly QuestStep Talk = new() { InteractionType = EInteractionType.Interact };
    private static readonly QuestStep Last = new() { InteractionType = EInteractionType.Interact };
    private static readonly QuestStep HandIn = new() { InteractionType = EInteractionType.CompleteQuest };

    [Fact]
    public void NoHandIn_LastStepEndsQuest()
    {
        var quest = CreateQuest(new QuestId(4996), Seq(1, Talk), Seq(3, new QuestStep(), Last), Seq(255));
        Assert.True(NextQuest.EndsQuest(quest, quest.FindSequence(3)!, Last));
        Assert.False(NextQuest.EndsQuest(quest, quest.FindSequence(1)!, Talk));
    }

    [Fact]
    public void HandIn_OnlyHandInEndsQuest()
    {
        var quest = CreateQuest(new QuestId(4997), Seq(1, Last), Seq(255, HandIn));
        Assert.True(NextQuest.EndsQuest(quest, quest.FindSequence(255)!, HandIn));
        Assert.False(NextQuest.EndsQuest(quest, quest.FindSequence(1)!, Last));
    }

    [Fact]
    public void ClassQuest_FollowsGameDataChain()
    {
        IQuestInfo first = ClassQuest(2087), second = ClassQuest(2088, 2087), other = ClassQuest(2085);
        Assert.Equal(new QuestId(2088), NextQuest.FollowUp(first, _ => [first, second, other]));
    }

    [Fact]
    public void NonClassQuest_HasNoFollowUp()
    {
        IQuestInfo story = ClassQuest(1234);
        Assert.Null(NextQuest.FollowUp(story, _ => [ClassQuest(2088, 1234)]));
    }

    [Fact]
    public void TwoFollowUps_PickNeither()
    {
        IQuestInfo first = ClassQuest(2087);
        Assert.Null(NextQuest.FollowUp(first, _ => [first, ClassQuest(2088, 2087), ClassQuest(2089, 2087)]));
    }

    private static IQuestInfo ClassQuest(ushort id, ushort? previous = null)
    {
        IQuestInfo info = CreateQuestInfo(new QuestId(id));
        info.ClassJobs.Returns([Job.FSH]);
        info.PreviousQuests.Returns(previous is { } p ? [new PreviousQuestInfo(new QuestId(p))] : []);
        return info;
    }
}
