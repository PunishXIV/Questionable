using Questionable.Controller.Steps.Shared;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CraftCrystalTests
{
    private static readonly (uint, int)[] Gold = [(27714, 1), (27715, 1), (8, 7), (11, 7)];

    [Fact]
    public void NoCrystals_ListsBothKinds() =>
        Assert.Equal([(8u, 42), (11u, 42)], Craft.Executor.MissingCrystals(Gold, 6, _ => 0));

    [Fact]
    public void PartlyThere_ListsTheRest() =>
        Assert.Equal([(11u, 2)], Craft.Executor.MissingCrystals(Gold, 6, id => id == 8 ? 50 : 40));

    [Fact]
    public void Enough_ListsNothing() =>
        Assert.Empty(Craft.Executor.MissingCrystals(Gold, 6, _ => 100));

    [Fact]
    public void Materials_AreNotCrystals() =>
        Assert.Empty(Craft.Executor.MissingCrystals([(27714, 3)], 6, _ => 0));
}
