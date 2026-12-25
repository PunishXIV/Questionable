using Questionable.Controller;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CharacterRunTests
{
    private static readonly AutoRetainerIpc.Character[] Characters =
    [
        new() { ContentId = 1, Name = "A", World = "W" },
        new() { ContentId = 2, Name = "B", World = "W" },
        new() { ContentId = 3, Name = "C", World = "W" },
        new() { ContentId = 4, Name = "D", World = "W" },
    ];

    private static IEnumerable<ulong> Queue(ulong[] ticked, ulong? current) =>
        CharacterRun.GetQueue(Characters, ticked, current).Select(x => x.ContentId);

    [Fact]
    public void Queue_StartsWithCurrent() => Assert.Equal([3UL, 4UL, 1UL], Queue([1, 3, 4], 3));

    [Fact]
    public void Queue_KeepsListOrder() => Assert.Equal([1UL, 2UL, 4UL], Queue([4, 2, 1], 1));

    [Theory]
    [InlineData(2UL)]
    [InlineData(null)]
    public void Queue_CurrentNotTicked(ulong? current) => Assert.Equal([1UL, 3UL], Queue([1, 3], current));

    [Fact]
    public void Queue_IgnoresUnknownIds() => Assert.Equal([2UL], Queue([2, 99], 99));

    [Fact]
    public void Queue_EmptyWithoutTicks() => Assert.Empty(Queue([], 1));

    [Theory]
    [InlineData(true, 0, 3, 1)]
    [InlineData(true, 1, 3, 2)]
    [InlineData(true, 2, 3, null)]
    [InlineData(false, 0, 3, null)]
    public void Next_NeedsContinueAndMore(bool canContinue, int index, int count, int? expected) =>
        Assert.Equal(expected, CharacterRun.NextIndex(canContinue, index, count));

    [Theory]
    [InlineData(true, true, 0, false, 0)]
    [InlineData(false, false, 0, false, 2)]
    [InlineData(true, false, 1, false, 3)]
    [InlineData(true, false, 2, true, 1)]
    [InlineData(false, false, 3, false, 1)]
    public void ShareTrip_TriesTheInnOnce(bool homeWorld, bool sanctuary, int trips, bool innTried,
        int expected) =>
        Assert.Equal(expected, (int)CharacterRun.ShareTrip(homeWorld, sanctuary, trips, innTried));

    [Theory]
    [InlineData(new ushort[] { 1, 2 }, new ushort[] { 2, 1 }, true)]
    [InlineData(new ushort[] { 1, 2 }, new ushort[] { 1, 2, 3 }, false)]
    [InlineData(new ushort[] { 1, 2 }, new ushort[] { 1 }, false)]
    [InlineData(new ushort[] { 1 }, new ushort[] { 2 }, false)]
    [InlineData(new ushort[0], new ushort[0], true)]
    public void Result_StaysUntilJournalChanges(ushort[] before, ushort[] now, bool same) =>
        Assert.Equal(same, CharacterRun.SameQuests(before, now));

    [Theory]
    [InlineData("Finished", "Level stop condition reached [50]", false, 0)]
    [InlineData("Finished", "No quest active", false, 1)]
    [InlineData("Finished", "Quest level too high", true, 1)]
    [InlineData("Finished", "No quest active", true, 2)]
    [InlineData("Finished", "Duty without Duty Support", false, 2)]
    [InlineData("Stuck", "Stuck after retries", false, 3)]
    [InlineData("PlayerStopped", "UI stop", false, 3)]
    [InlineData("", "Tasks failed to create", false, 3)]
    public void Result_MatchesStopReason(string kind, string reason, bool setAside, int expected) =>
        Assert.Equal(expected, (int)CharacterRun.GetResult(kind, reason, setAside));
}
