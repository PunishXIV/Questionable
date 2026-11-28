using Questionable.Controller.Steps.Shared;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CraftTests
{
    private const uint Ore = 1, Log = 2, Ingot = 100, Scythe = 200;

    private static Craft.Need IngotCraft(int owned = 0) => new(Ingot, 12, owned, 1, [(Ore, 3), (Log, 1)]);

    private static Craft.Need ScytheCraft(int owned = 0) => new(Scythe, 6, owned, 1, [(Ingot, 2), (Log, 1)]);

    [Fact]
    public void NothingCrafted_NeedsAll()
    {
        var needed = Craft.Demand([IngotCraft(), ScytheCraft()]);
        Assert.Equal(36, needed[Ore]);
        Assert.Equal(18, needed[Log]);
    }

    [Fact]
    public void PartsOwned_NeedsOnlyFinal()
    {
        var needed = Craft.Demand([IngotCraft(owned: 12), ScytheCraft()]);
        Assert.Equal(0, needed.GetValueOrDefault(Ore));
        Assert.Equal(6, needed[Log]);
    }

    [Fact]
    public void FinalDone_NeedsNothing()
    {
        Assert.All(Craft.Demand([IngotCraft(), ScytheCraft(owned: 6)]).Values, x => Assert.Equal(0, x));
        Assert.True(Craft.PartDone([IngotCraft(), ScytheCraft(owned: 6)]));
    }

    [Fact]
    public void FinalPartlyDone_NeedsTheRest()
    {
        var needed = Craft.Demand([IngotCraft(), ScytheCraft(owned: 4)]);
        Assert.Equal(12, needed[Ore]);
        Assert.Equal(6, needed[Log]);
        Assert.False(Craft.PartDone([IngotCraft(), ScytheCraft(owned: 4)]));
    }

    [Fact]
    public void UnusedPart_KeepsItsCount()
    {
        Craft.Need other = new(300, 5, 0, 1, [(Ore, 1)]);
        Assert.Equal(5, Craft.Demand([other, ScytheCraft(owned: 6)])[Ore]);
        Assert.False(Craft.PartDone([other, ScytheCraft(owned: 6)]));
    }

    [Fact]
    public void Yield_RoundsCraftsUp() =>
        Assert.Equal(9, Craft.Demand([new(Ingot, 5, 0, 2, [(Ore, 3)])])[Ore]);
}
