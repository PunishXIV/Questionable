using Lumina.Excel.Sheets;

namespace Questionable.Data;

[RegisterSingleton]
internal sealed class ShopData(IDataManager dataManager)
{
    private readonly Lazy<HashSet<uint>> _gilItemIds = new(() => dataManager.GetSubrowExcelSheet<GilShopItem>()
        .Flatten()
        .Where(x => x.Item.RowId != 0)
        .Select(x => x.Item.RowId)
        .ToHashSet());

    private readonly Lazy<HashSet<uint>> _sealItemIds = new(() => dataManager.GetSubrowExcelSheet<GCScripShopItem>()
        .Flatten()
        .Where(x => x.Item.RowId != 0)
        .Select(x => x.Item.RowId)
        .ToHashSet());

    public bool IsSoldForGil(uint itemId) => _gilItemIds.Value.Contains(itemId);

    public bool IsSoldForSeals(uint itemId) => _sealItemIds.Value.Contains(itemId);
}
