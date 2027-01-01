using ECommons.ExcelServices;
using Questionable.Controller;
using Questionable.Controller.Steps.Interactions;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;
using EGap = Questionable.Controller.QuestLookAhead.EGap;

namespace Questionable.Tests.Steps;

public sealed class QuestLookAheadTests
{
    private readonly FakeQuestCatalog _catalog = new();
    private readonly HashSet<ushort> _done = [];
    private readonly HashSet<ushort> _stops = [];
    private readonly HashSet<ushort> _duties = [];
    private readonly HashSet<ushort> _locked = [];

    private Quest Story(ushort id, params ushort[] previous) => _catalog.Add(TestQuestInfo.Create(id, mainScenario: true,
        previous: [.. previous.Select(x => new PreviousQuestInfo(new QuestId(x)))]));

    private int[] Coming(ushort? story, Quest? started = null, params Quest[] priority) =>
    [
        .. QuestLookAhead.Coming(started, priority,
                (x, after) => !_locked.Contains(x.Id.Value) &&
                              x.Info.PreviousQuests.TrueForAll(y => _done.Contains(y.QuestId.Value) || y.QuestId.Equals(after)),
                story is { } id ? new QuestId(id) : null,
                QuestLookAhead.StoryAfter(_catalog.MainScenarioQuests),
                x => _catalog.TryGetQuest(x, out Quest? quest) ? quest : null,
                x => _done.Contains(x.Value), x => _stops.Contains(x.Value), x => _duties.Contains(x.Id.Value))
            .Select(x => (int)x.Id.Value),
    ];

    private void Chain(ushort last)
    {
        Story(1);
        for (ushort i = 2; i <= last; i++)
            Story(i, (ushort)(i - 1));
    }

    [Fact]
    public void Story_EndsAtNextDungeon()
    {
        Chain(6);
        _duties.Add(3);
        Assert.Equal([1, 2, 3], Coming(1));
    }

    [Fact]
    public void Story_NeverPassesStopQuest()
    {
        Chain(6);
        _stops.Add(2);
        Assert.Equal([1, 2], Coming(1));
    }

    [Fact]
    public void Story_CapsQuests()
    {
        Chain(20);
        Assert.Equal(QuestLookAhead.MaxQuests, Coming(1).Length);
    }

    [Fact]
    public void FinishedQuest_ShowsWhatFollows()
    {
        Chain(3);
        _done.Add(1);
        Assert.Equal([2, 3], Coming(1));
    }

    [Fact]
    public void SplitStory_JoinsAfterBothParts()
    {
        Story(1);
        Story(2, 1);
        Story(3, 1);
        Story(4, 2, 3);
        Assert.Equal([1, 2, 3, 4], Coming(1));
    }

    [Fact]
    public void UnknownStoryQuest_EndsList() => Assert.Empty(Coming(1));

    [Fact]
    public void Order_StartedThenListThenStory()
    {
        Chain(2);
        Quest started = _catalog.Add(TestQuestInfo.Create(50));
        Quest listed = _catalog.Add(TestQuestInfo.Create(60));
        Quest finished = _catalog.Add(TestQuestInfo.Create(61));
        _done.Add(61);
        Assert.Equal([50, 60, 1, 2], Coming(1, started, started, finished, listed));
    }

    [Fact]
    public void LockedListQuests_LeaveRoomForStory()
    {
        Chain(2);
        Quest[] listed = [.. Enumerable.Range(60, 20).Select(x => _catalog.Add(TestQuestInfo.Create((ushort)x)))];
        _locked.UnionWith(listed.Select(x => x.Id.Value));
        Assert.Equal([1, 2], Coming(1, null, listed));
    }

    [Fact]
    public void ListChain_FollowsItsFirstQuest()
    {
        Quest first = _catalog.Add(TestQuestInfo.Create(60));
        Quest second = _catalog.Add(TestQuestInfo.Create(61, previous: new PreviousQuestInfo(new QuestId(60))));
        Quest tooHigh = _catalog.Add(TestQuestInfo.Create(62, previous: new PreviousQuestInfo(new QuestId(61))));
        _locked.Add(62);
        Assert.Equal([60, 61], Coming(null, null, first, second, tooHigh));
    }

    [Fact]
    public void JobQuest_UsesItsOwnJobLevel()
    {
        FakeQuestGameState state = new() { CurrentLevel = 100 };
        state.JobLevels[Job.CRP] = 3;
        QuestInfo carpenter = TestQuestInfo.Create(60, level: 5).With(nameof(QuestInfo.ClassJobs), (IReadOnlyList<Job>)[Job.CRP]);
        Assert.Equal(3, QuestLookAhead.LevelFor(carpenter, 100, state));
        Assert.Equal(50, QuestLookAhead.LevelFor(Story(1).Info, 50, state));
    }

    [Theory]
    [InlineData(false, true, 1, 1, EGap.Duty)]
    [InlineData(true, true, 49, 1, EGap.Level)]
    [InlineData(true, false, 49, 1, EGap.ItemLevel)]
    [InlineData(true, true, 50, 54, EGap.ItemLevel)]
    [InlineData(true, true, 50, 55, null)]
    public void Duty_NamesWorstGap(bool canRun, bool levelCounts, int level, int itemLevel, object? expected)
    {
        TerritoryData.CfcData duty = new(1, "Duty", 1001, 55, 50, EContentType.Dungeons, 50);
        Assert.Equal((EGap?)expected, QuestLookAhead.CheckDuty(duty, canRun, levelCounts, new(null, level, itemLevel)));
    }

    [Theory]
    [InlineData(1, 65, 0, EContentType.Dungeons, 50, true)]
    [InlineData(1, 64, 0, EContentType.Dungeons, 50, false)]
    [InlineData(1, 64, 300, EContentType.Dungeons, 50, true)]
    [InlineData(357, 50, 0, EContentType.Trials, 50, true)]
    [InlineData(1, 120, 300, EContentType.Trials, 90, false)]
    public void Unsynced_NeedsLevelOrGearGap(ushort quest, int level, int itemLevel, EContentType type, byte sync, bool expected)
    {
        TerritoryData.CfcData duty = new(1, "Duty", 1001, 55, sync, type, sync);
        Assert.Equal(expected, Duty.RunsUnsynced(new QuestId(quest), duty, 15, level, itemLevel));
    }
}
