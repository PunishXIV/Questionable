using Questionable.Data;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ShopDataTests
{
    [Fact]
    public void LockedShop_IsNotOpen() =>
        Assert.False(ShopData.AnyOpen([[66789u]], _ => false));

    [Fact]
    public void OneOpenShop_IsOpen() =>
        Assert.True(ShopData.AnyOpen([[66789u], []], _ => false));

    [Fact]
    public void ShopAndItemQuests_AllNeeded() =>
        Assert.False(ShopData.AnyOpen([[66789u, 66790u]], x => x == 66789));
}
