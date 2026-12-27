using Lumina.Excel.Sheets;
namespace Questionable.Data;

internal readonly record struct TomestonePrice(uint ItemId, uint Amount);

[RegisterSingleton]
internal sealed class TomestoneShopData(IDataManager dataManager)
{
    // These shops name a tomestone by its Tomestones row, not its item id.
    private const int TomestoneShopType = 4;

    private readonly Lazy<HashSet<uint>> _tomestoneRows = new(() =>
    [
        .. dataManager.GetExcelSheet<TomestonesItem>().Select(x => x.Tomestones.RowId).Where(x => x != 0),
    ]);

    private readonly Lazy<IReadOnlyList<uint>> _items = new(() =>
    [
        .. dataManager.GetExcelSheet<SpecialShop>()
            .Where(shop => shop.UseCurrencyType == TomestoneShopType)
            .SelectMany(shop => shop.Item)
            .Where(entry => entry.ItemCosts.Any(x => x.ItemCost.RowId != 0))
            .SelectMany(entry => entry.ReceiveItems.Select(x => x.Item.RowId))
            .Where(x => x != 0)
            .Distinct(),
    ]);

    public IReadOnlyList<uint> Items => _items.Value;

    public bool IsSoldForTomestones(uint shopId, uint itemId) => GetPrice(shopId, itemId) != null;

    public TomestonePrice? GetPrice(uint shopId, uint itemId)
    {
        if (dataManager.GetExcelSheet<SpecialShop>().GetRowOrDefault(shopId) is not { } shop)
            return null;

        foreach (var entry in shop.Item.Where(entry => entry.ReceiveItems.Any(x => x.Item.RowId == itemId)))
            foreach (var cost in entry.ItemCosts)
                if (IsTomestoneCost(cost.ItemCost.RowId, shop.UseCurrencyType, _tomestoneRows.Value))
                    return new(dataManager.GetExcelSheet<TomestonesItem>()
                        .First(x => x.Tomestones.RowId == cost.ItemCost.RowId).Item.RowId, cost.CurrencyCost);
        return null;
    }

    internal static bool IsTomestoneCost(uint costId, int shopType, IReadOnlySet<uint> tomestoneRows) =>
        shopType == TomestoneShopType && tomestoneRows.Contains(costId);
}
