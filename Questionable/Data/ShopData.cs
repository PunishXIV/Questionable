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

    private readonly Lazy<ILookup<uint, uint[]>> _gilQuests = new(() =>
    {
        var shops = dataManager.GetExcelSheet<GilShop>();
        return dataManager.GetSubrowExcelSheet<GilShopItem>()
            .Flatten()
            .Where(x => x.Item.RowId != 0)
            .ToLookup(x => x.Item.RowId, x => x.QuestRequired.Select(q => q.RowId)
                .Append(shops.GetRowOrDefault(x.RowId)?.Quest.RowId ?? 0)
                .Where(q => q != 0)
                .ToArray());
    });

    private readonly Lazy<HashSet<uint>> _sealItemIds = new(() => dataManager.GetSubrowExcelSheet<GCScripShopItem>()
        .Flatten()
        .Where(x => x.Item.RowId != 0)
        .Select(x => x.Item.RowId)
        .ToHashSet());

    public bool IsSoldForGil(uint itemId) => _gilItemIds.Value.Contains(itemId);

    public bool IsSoldForGil(uint itemId, Func<uint, bool> questDone) => AnyOpen(_gilQuests.Value[itemId], questDone);

    internal static bool AnyOpen(IEnumerable<uint[]> listings, Func<uint, bool> questDone) =>
        listings.Any(x => x.All(questDone));

    public bool IsSoldForSeals(uint itemId) => _sealItemIds.Value.Contains(itemId);
}
