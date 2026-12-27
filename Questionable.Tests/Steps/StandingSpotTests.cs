// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using System.Numerics;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class StandingSpotTests
{
    private static readonly Vector3 Npc = new(100, 10, 100);
    private static readonly Vector3 Player = new(100, 10, 120);

    [Fact]
    public void Around_FreeSpotInRange()
    {
        Vector3 other = Npc + new Vector3(0, 0, 3);
        HashSet<Vector3> spots = [];
        for (int seed = 0; seed < 100; seed++)
        {
            Vector3 spot = StandingSpot.Around(Npc, Player, [other], point => point with { Y = Npc.Y }, _ => true, random: new Random(seed))[0];
            Assert.InRange(Vector3.Distance(spot, Npc), StandingSpot.Nearest - 0.01f, StandingSpot.Farthest + 0.01f);
            Assert.True(Vector3.Distance(spot, other) >= StandingSpot.Room - 0.01f);
            spots.Add(spot);
        }

        Assert.True(spots.Count > 90);
        Assert.Empty(StandingSpot.Around(Npc, Player, [], point => point with { Y = 0 }, _ => true));
        Assert.Empty(StandingSpot.Around(Npc, Player, [], point => point with { Y = Npc.Y }, _ => false));
    }

    [Fact]
    public async Task Walk_TakesFirstReachableSpot()
    {
        List<Vector3> stood = [];
        await StandingSpot.Walk(() => Task.CompletedTask, () => [Npc, Player], spot => Task.FromResult(spot == Player), spot =>
        {
            stood.Add(spot);
            return Task.CompletedTask;
        }, "no spot", CancellationToken.None);
        Assert.Equal([Player], stood);

        InvalidOperationException none = await Assert.ThrowsAsync<InvalidOperationException>(() => StandingSpot.Walk(
            () => Task.CompletedTask, () => [], _ => Task.FromResult(true), _ => Task.CompletedTask, "no spot", CancellationToken.None, lookMs: 0));
        Assert.Equal("no spot", none.Message);
    }

    [Fact]
    public async Task Walk_EndsWhenStopped()
    {
        using CancellationTokenSource stop = new();
        bool stood = false;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StandingSpot.Walk(() => Task.CompletedTask, () => [Npc], async _ =>
        {
            await stop.CancelAsync();
            return true;
        }, _ =>
        {
            stood = true;
            return Task.CompletedTask;
        }, "no spot", stop.Token));
        Assert.False(stood);
    }
}
