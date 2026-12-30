using ECommons.ExcelServices;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Questionable.Controller.Steps.Interactions;

internal static class AnimaWeapon
{
    private static uint Row(ElementId questId) => (questId as QuestId)?.Value switch
    {
        2213 => 1, // Toughening Up
        2214 => 2, // Coming into Its Own
        2284 => 3, // Finding Your Voice
        2328 => 4, // A Dream Fulfilled
        2379 => 5, // Future Proof
        2396 => 6, // Born Again Anima
        2404 => 7, // Best Friends Forever
        _ => 0,
    };

    // The game blocks progress on any job but the one that took the quest.
    internal static bool LocksJob(ElementId questId) => Row(questId) != 0;

    internal static IReadOnlyList<uint> For(ExcelSheet<AnimaWeaponItem> sheet, ElementId questId, Job job) =>
        Row(questId) is var row and not 0
            ? [.. sheet.GetRow(row).Item.Where(x => x.Value.ClassJobCategory.Value.IsJobInCategory(job)).Select(x => x.RowId)]
            : [];

    internal static bool Contains(ExcelSheet<AnimaWeaponItem> sheet, uint item) => sheet.Any(x => x.Item.Any(y => y.RowId == item));

    internal static bool IsWorn(ElementId questId, byte sequence) => sequence == 0 || (questId as QuestId)?.Value switch
    {
        2213 or 2404 => sequence != 255,
        2328 => sequence == 2,
        _ => false,
    };
}
