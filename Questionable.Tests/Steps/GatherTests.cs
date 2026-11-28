using Questionable.Controller.Steps.Shared;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class GatherTests
{
    private static readonly (uint, int)[] Ingot = [(1, 3), (2, 1)];
    private static readonly (uint, int)[] Scythe = [(100, 2), (2, 1)];

    [Fact]
    public void PartsOwned_GathersOnlyForFinal()
    {
        var needed = Gather.Factory.RawNeeded([(0, 1, Ingot), (6, 1, Scythe)]);
        Assert.False(needed.ContainsKey(1));
        Assert.Equal(6, needed[2]);
    }

    [Fact]
    public void NothingCrafted_GathersAll()
    {
        var needed = Gather.Factory.RawNeeded([(12, 1, Ingot), (6, 1, Scythe)]);
        Assert.Equal(36, needed[1]);
        Assert.Equal(18, needed[2]);
    }

    [Fact]
    public void Yield_RoundsCraftsUp() =>
        Assert.Equal(9, Gather.Factory.RawNeeded([(5, 2, Ingot)])[1]);
}
