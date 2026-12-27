using Questionable.Controller.Steps.Shared;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class PurchaseTests
{
    [Fact]
    public void ShortGil_NamesPriceAndGil()
    {
        Assert.Equal("Not enough gil to buy 1x Leather Eyepatch: it costs 141 gil and you have 138.",
            Purchase.GilShortage(141, 1, 138, "Leather Eyepatch")?.English);
    }

    [Fact]
    public void ShortTomestones_NamesPriceAndCount()
    {
        Assert.Equal("Not enough Allagan Tomestone of Poetics to buy 3x Item: it costs 1500 and you have 1498.",
            Purchase.TomestoneShortage(500, 3, 1498, "Item", "Allagan Tomestone of Poetics")?.English);
        Assert.Null(Purchase.TomestoneShortage(500, 3, 1500, "Item", "Allagan Tomestone of Poetics"));
    }

    [Fact]
    public void KnightshopperOutOfGil_IsYourTurn()
    {
        Assert.Equal("Not enough gil to buy Leather Eyepatch. Knightshopper said: Insufficient Gil for Leather Eyepatch. Need 141, have 0.",
            Purchase.OutOfGil("Insufficient Gil for Leather Eyepatch. Need 141, have 0.", "Leather Eyepatch")?.English);
        Assert.Null(Purchase.OutOfGil("Bought 1x Leather Eyepatch", "Leather Eyepatch"));
        Assert.Null(Purchase.OutOfGil(null, "Leather Eyepatch"));
    }

    [Theory]
    [InlineData(141u, 1, 141u)]
    [InlineData(10u, 3, 500u)]
    public void EnoughGil_NoShortage(uint price, int count, uint gil) =>
        Assert.Null(Purchase.GilShortage(price, count, gil, "item"));

    [Theory]
    [InlineData(false, 14, true)]
    [InlineData(false, 15, false)]
    [InlineData(true, 0, false)]
    public void StoppedRoute_WaitsUpTo15Seconds(bool stopped, int seconds, bool expected) =>
        Assert.Equal(expected, Purchase.BuyExecutor.WaitsForStop(stopped, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void ShortGil_CountsEveryItem() =>
        Assert.NotNull(Purchase.GilShortage(100, 3, 299, "item"));

    [Theory]
    [InlineData("{\"UseMogVaultForTotalAmounts\":true}", true)]
    [InlineData("{\"UseMogVaultForTotalAmounts\":false}", false)]
    [InlineData("{\"Version\":1}", false)]
    public void KnightshoppersStorageSetting_IsRead(string settings, bool counts) =>
        Assert.Equal(counts, KnightshopperIpc.CountsStorage(settings));

    [Fact]
    public void HugeCount_DoesNotOverflow() =>
        Assert.NotNull(Purchase.GilShortage(uint.MaxValue, 2, uint.MaxValue, "item"));

    [Theory]
    [InlineData(4, 5, true)]
    [InlineData(4, 31, false)]
    [InlineData(1, 0, false)]
    public void ShopLoading_WaitsUpTo30Seconds(int result, int seconds, bool waits) =>
        Assert.Equal(waits, Purchase.BuyExecutor.WaitsForLoad((KnightshopperIpc.EStartResult)result, TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(false, 11, false)]
    [InlineData(true, 0, false)]
    public void VendorSearch_WaitsUpTo10Seconds(bool answered, int seconds, bool waits) =>
        Assert.Equal(waits, Purchase.BuyExecutor.WaitsForVendor(answered, TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public void InCombat_FightsBeforeBuying(bool started, bool inCombat, bool fights) =>
        Assert.Equal(fights, Purchase.BuyExecutor.FightsFirst(started, inCombat));
}
