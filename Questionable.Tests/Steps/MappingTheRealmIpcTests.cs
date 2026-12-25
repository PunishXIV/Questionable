using Questionable.External;
using Xunit;
using Options = Questionable.External.MappingTheRealmIpc.MovementOptions;

namespace Questionable.Tests.Steps;

public sealed class MappingTheRealmIpcTests
{
    [Theory]
    [InlineData(10, null, true)]
    [InlineData(1, true, false)]
    [InlineData(1, false, false)]
    [InlineData(null, null, false)]
    public void VnavmeshBuild_IsTooOld(int? apiVersion, bool? ready, bool expected) =>
        Assert.Equal(expected, MappingTheRealmIpc.IsTooOld(apiVersion, ready));

    [Theory]
    [InlineData("Teleporting", "Teleporting")]
    [InlineData("Planning", "Finding a route")]
    [InlineData("UseWarp", "Taking a shortcut")]
    [InlineData("Idle", null)]
    [InlineData("SomethingNew", null)]
    [InlineData(null, null)]
    public void RouteStatus_IsPlainText(string? status, string? expected) =>
        Assert.Equal(expected, MappingTheRealmIpc.StatusText(status));

    [Fact]
    public void QueuedRoute_KeepsItsOptions()
    {
        Assert.Equal(new() { ReplaceOwnRoute = true, QueueIfBusy = true }, MappingTheRealmIpc.Queued(null));
        Assert.Equal(71u, MappingTheRealmIpc.Queued(new() { MountId = 71 }).MountId);
    }

    [Fact]
    public async Task FailedRoute_GivesItsCode()
    {
        InvalidOperationException failure = new("no location") { Data = { ["MappingTheRealm.Code"] = "UnknownLocation" } };
        Task route = Task.FromException(failure);
        await Assert.ThrowsAsync<InvalidOperationException>(() => route);

        Assert.Equal(MappingTheRealmIpc.UnknownLocation, MappingTheRealmIpc.FailureCode(route.Exception));
        Assert.Null(MappingTheRealmIpc.FailureCode(new InvalidOperationException("other")));
        Assert.Null(MappingTheRealmIpc.FailureCode(null));
    }

    [Fact]
    public void OwnMount_LeavesOptionsAlone() =>
        Assert.Null(MappingTheRealmIpc.WithMount(null, MappingTheRealmIpc.OwnMount));

    [Fact]
    public void OnFootRoute_GetsNoMount()
    {
        Options onFoot = new() { UseMount = false };
        Assert.Same(onFoot, MappingTheRealmIpc.WithMount(onFoot, 71));
    }

    [Fact]
    public void Roulette_TurnsRouletteOn() =>
        Assert.True(MappingTheRealmIpc.WithMount(null, MappingTheRealmIpc.RouletteMount)!.UseMountRoulette);

    [Fact]
    public void NeverFly_TurnsFlightOff()
    {
        Assert.Null(MappingTheRealmIpc.WithoutFlight(null, false));
        Options result = MappingTheRealmIpc.WithoutFlight(new() { MountId = 71 }, true)!;
        Assert.False(result.UseFlight);
        Assert.Equal(71u, result.MountId);
    }

    [Fact]
    public void ChosenMount_KeepsShortHopWalking()
    {
        Options result = MappingTheRealmIpc.WithMount(new() { MinMountDistance = 30 }, 71)!;
        Assert.Equal(71u, result.MountId);
        Assert.False(result.UseMountRoulette);
        Assert.Equal(30u, result.MinMountDistance);
    }
}
