using Dalamud.Utility;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
namespace Questionable.Domain;

public sealed class ItemReward(Item item, EItemRewardType type, ElementId elementId)
{
    private const uint MaxMgp = 9_999_999;

    public uint ItemId => item.RowId;
    public string Name { get; } = item.Name.ToDalamudString().ToString();
    public ElementId ElementId => elementId;
    public TimeSpan CastTime => TimeSpan.FromSeconds(item.CastTimeSeconds);
    public EItemRewardType Type => type;

    internal static bool IsValidCoffer(Item item) =>
        item.ItemAction.RowId is 1085 or 388 or 367 && item.ItemUICategory.RowId is 61;

    internal static ItemReward? Create(Item item, ElementId elementId)
    {
        EItemRewardType? type = IsValidCoffer(item) ? EItemRewardType.Coffer : item.ItemAction.Value.Action.RowId switch
        {
            1322 => EItemRewardType.Mount,
            853 => EItemRewardType.Minion,
            20086 or 37312 => EItemRewardType.FashionAccessory,
            25183 => EItemRewardType.OrchestrionRoll,
            3357 => EItemRewardType.TripleTriadCard,
            2633 => EItemRewardType.UnlockLink,
            2136 => EItemRewardType.RecipeBook,
            4107 => EItemRewardType.FolkloreBook,
            3800 => EItemRewardType.Mgp,
            1013 => EItemRewardType.Barding,
            29459 => EItemRewardType.FramersKit,
            _ => null,
        };
        return type is { } known ? new(item, known, elementId) : null;
    }

    public unsafe bool IsUnlocked() => Type switch
    {
        EItemRewardType.Coffer => false,
        EItemRewardType.Mgp => InventoryManager.Instance() is var inventory && inventory != null &&
                               inventory->GetGoldSaucerCoin() + item.ItemAction.Value.Data[0] > MaxMgp,
        _ => Svc.UnlockState.IsItemUnlocked(item),
    };

    public override string ToString() => $"{Type}: {Name}";
}
