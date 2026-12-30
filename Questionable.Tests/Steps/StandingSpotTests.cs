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
            Vector3 spot = StandingSpot.Around(Npc, Player, [other], point => point with { Y = Npc.Y }, _ => true, _ => true, random: new Random(seed))[0];
            Assert.InRange(Vector3.Distance(spot, Npc), StandingSpot.Nearest - 0.01f, StandingSpot.Farthest + 0.01f);
            Assert.True(Vector3.Distance(spot, other) >= StandingSpot.Room - 0.01f);
            spots.Add(spot);
        }

        Assert.True(spots.Count > 90);
        Assert.Empty(StandingSpot.Around(Npc, Player, [], point => point with { Y = 0 }, _ => true, _ => true));
        Assert.Empty(StandingSpot.Around(Npc, Player, [], point => point with { Y = Npc.Y }, _ => false, _ => true));
    }

    [Theory]
    [InlineData(-1.9f, true)]
    [InlineData(1f, true)]
    [InlineData(1.2f, false)]
    [InlineData(-2.1f, false)]
    public void Around_NotFarAboveNpc(float height, bool found) =>
        Assert.Equal(found, StandingSpot.Around(Npc, Player, [], point => point with { Y = Npc.Y + height }, _ => true, _ => true,
            random: new Random(1)).Length > 0);

    [Theory]
    [InlineData(-2.6f, true)]
    [InlineData(-3.6f, false)]
    public void Around_LowerFloorWhenAsked(float height, bool found) =>
        Assert.Equal(found, StandingSpot.Around(Npc, Player, [], point => point with { Y = Npc.Y + height }, _ => true, _ => true, 3.5f,
            new Random(1), below: 3.5f).Length > 0);

    [Fact]
    public void Around_LandableFirst()
    {
        Vector3[] spots = StandingSpot.Around(Npc, Player, [Npc + new Vector3(2, 0, 0)], point => point with { Y = Npc.Y }, _ => true,
            spot => spot.X > Npc.X, random: new Random(1));
        int landable = spots.Count(spot => spot.X > Npc.X);
        Assert.InRange(landable, 1, spots.Length - 1);
        Assert.All(spots.Take(landable), spot => Assert.True(spot.X > Npc.X));
    }

    [Theory]
    [InlineData(20f, 0.45f)]
    [InlineData(0.2f, 0.2f)]
    [InlineData(0f, 0f)]
    public void LandsAt_NotPastPlayer(float away, float expected)
    {
        Vector3 at = StandingSpot.LandsAt(Npc, Npc + new Vector3(0, 7, away));
        Assert.Equal(Npc.Z + expected, at.Z, 0.001f);
        Assert.Equal(Npc.Y, at.Y);
    }

    [Fact]
    public async Task Walk_TakesFirstReachableSpot()
    {
        List<Vector3> asked = [];
        List<Vector3> stood = [];
        await StandingSpot.Walk(NoApproach, () => [Npc, Npc + new Vector3(0.5f, 0, 0), Player], spot =>
        {
            asked.Add(spot);
            return Task.FromResult<float?>(spot == Player ? 5 : null);
        }, spot => Stand(stood, spot), CancellationToken.None);
        Assert.Equal([Npc, Player], asked);
        Assert.Equal([Player], stood);
    }

    [Fact]
    public async Task Walk_PassesWallBeforeStanding()
    {
        TaskCompletionSource route = new();
        List<Vector3> stood = [];
        int looks = 0;
        await StandingSpot.Walk(() => route.Task, () => [Npc], _ => Task.FromResult<float?>(++looks < 3 ? 439 : 12),
            spot => Stand(stood, spot), CancellationToken.None);
        Assert.Equal(3, looks);
        Assert.Equal([Npc], stood);
        Assert.False(route.Task.IsCompleted);
    }

    [Fact]
    public async Task Walk_NoFreeSpot_StaysAtNpc()
    {
        List<Vector3> stood = [];
        await StandingSpot.Walk(() => Task.CompletedTask, () => [], _ => Task.FromResult<float?>(null), spot => Stand(stood, spot), CancellationToken.None);
        Assert.Empty(stood);
    }

    [Fact]
    public async Task Walk_FailedRoute_StopsLooking()
    {
        List<Vector3> stood = [];
        int looks = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StandingSpot.Walk(() => Task.FromCanceled(new CancellationToken(true)),
            () => ++looks == 1 ? [] : [Npc], _ => Task.FromResult<float?>(5), spot => Stand(stood, spot), CancellationToken.None));
        Assert.Empty(stood);
    }

    [Fact]
    public void LengthTo_NeedsWholePath()
    {
        Assert.Equal(20.8f, MappingTheRealmIpc.LengthTo(Player, [Player, Npc, Npc + new Vector3(0, -0.8f, 0)], Npc)!.Value, 0.01f);
        Assert.Null(MappingTheRealmIpc.LengthTo(Player, [Player, Npc + new Vector3(4, 0, 0)], Npc));
        Assert.Null(MappingTheRealmIpc.LengthTo(Player, [], Npc));
    }

    [Fact]
    public async Task Walk_EndsWhenStopped()
    {
        using CancellationTokenSource stop = new();
        List<Vector3> stood = [];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => StandingSpot.Walk(NoApproach, () => [Npc], async _ =>
        {
            await stop.CancelAsync().ConfigureAwait(true);
            return 5;
        }, spot => Stand(stood, spot), stop.Token));
        Assert.Empty(stood);
    }

    private static Task NoApproach() => throw new InvalidOperationException("already there");

    private static Task Stand(List<Vector3> stood, Vector3 spot)
    {
        stood.Add(spot);
        return Task.CompletedTask;
    }
}
