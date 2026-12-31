using Questionable.Controller.Steps.Interactions;
using Xunit;
namespace Questionable.Tests.Steps;

public sealed class FieldZoneTests
{
    [Theory]
    [InlineData(false, false, false, false, 3, 0)]
    [InlineData(false, false, false, true, 4, 0)]
    [InlineData(false, true, false, true, 4, 1)]
    [InlineData(false, true, true, true, 5, 2)]
    [InlineData(false, true, true, true, 3, 0)]
    [InlineData(true, true, true, true, 5, 0)]
    [InlineData(true, true, true, true, 2, 0)]
    [InlineData(true, true, false, true, 4, null)]
    [InlineData(true, false, false, true, 4, null)]
    [InlineData(false, true, true, true, 4, null)]
    [InlineData(false, false, false, false, 5, null)]
    public void Option_FollowsUnlocks(bool zadnor, bool delubrumOpen, bool zadnorOpen, bool showsRank, int count, int? expected) =>
        Assert.Equal(expected, FieldZone.Option(zadnor, delubrumOpen, zadnorOpen, showsRank, count));

    [Theory]
    [InlineData(FieldZone.Bozja, 735, true)]
    [InlineData(FieldZone.Zadnor, 778, true)]
    [InlineData(FieldZone.Bozja, 0, true)]
    [InlineData(FieldZone.Bozja, 4, false)]
    public void CanCommence_OnlyOwnZone(uint territoryId, uint popped, bool expected) =>
        Assert.Equal(expected, FieldZone.CanCommence(territoryId, popped));

    [Theory]
    [InlineData(FieldZone.Bozja, false, true)]
    [InlineData(FieldZone.Zadnor, false, true)]
    [InlineData(732, false, true)]
    [InlineData(827, false, true)]
    [InlineData(FieldZone.Bozja, true, false)]
    [InlineData(1036, false, false)]
    public void CanLeave_OnlyFieldZones(uint territoryId, bool inCombat, bool expected) =>
        Assert.Equal(expected, FieldZone.CanLeave(territoryId, inCombat));
}
