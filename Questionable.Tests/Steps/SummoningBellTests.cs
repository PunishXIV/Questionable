using Questionable.Controller.Steps.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class SummoningBellTests
{
    [Theory]
    [InlineData(6, 4, true)]
    [InlineData(6, 3, false)]
    [InlineData(1, 9, false)]
    public void GotAll_NeedsEveryItem(int ore, int hide, bool expected) =>
        Assert.Equal(expected, SummoningBell.GotAll([(5, 5), (6, 2)], [1, 2], x => x == 5 ? ore : hide));
}
