using ECommons.ExcelServices;
using Lumina.Excel.Sheets;

namespace Questionable.Data;

[RegisterSingleton]
internal sealed class GatheringData(IDataManager dataManager)
{
    private readonly Lazy<Dictionary<uint, List<(Job Job, int Level)>>> _nodes = new(() =>
    {
        Dictionary<uint, List<(Job, int)>> nodes = [];
        var gatheringItems = dataManager.GetExcelSheet<GatheringItem>();
        foreach (GatheringPointBase node in dataManager.GetExcelSheet<GatheringPointBase>())
        {
            Job? job = node.GatheringType.RowId switch
            {
                0 or 1 => Job.MIN,
                2 or 3 => Job.BTN,
                _ => null,
            };
            if (job == null || node.GatheringLevel == 0)
                continue;

            foreach (var item in node.Item)
            {
                if (gatheringItems.GetRowOrDefault(item.RowId) is not { } gatheringItem || gatheringItem.Item.RowId == 0)
                    continue;
                if (!nodes.TryGetValue(gatheringItem.Item.RowId, out var list))
                    nodes[gatheringItem.Item.RowId] = list = [];
                list.Add((job.Value, node.GatheringLevel));
            }
        }

        return nodes;
    });

    public bool CanReach(uint itemId, Func<Job, int> level) =>
        _nodes.Value.TryGetValue(itemId, out var nodes) && nodes.Exists(x => level(x.Job) >= x.Level);
}
