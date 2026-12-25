using FFXIVClientStructs.FFXIV.Client.Game;

namespace Questionable.Functions;

internal static class Inventory
{
    internal static unsafe int Count(uint itemId, EItemQuality quality = EItemQuality.Any, bool collectables = false,
        bool equipped = false, bool armoury = true)
    {
        InventoryManager* inventory = InventoryManager.Instance();
        if (inventory == null)
            return 0;

        return Matching(quality,
            quality == EItemQuality.HQ ? 0 : inventory->GetInventoryItemCount(itemId, isHq: false, checkEquipped: equipped, checkArmory: armoury),
            quality == EItemQuality.NQ ? 0 : inventory->GetInventoryItemCount(itemId, isHq: true, checkEquipped: equipped, checkArmory: armoury),
            collectables && quality == EItemQuality.Any
                ? inventory->GetInventoryItemCount(itemId + 500000, isHq: false, checkEquipped: false)
                : 0);
    }

    internal static unsafe int FreeSlots()
    {
        InventoryManager* inventory = InventoryManager.Instance();
        return inventory != null ? (int)inventory->GetEmptySlotsInBag() : int.MaxValue;
    }

    internal static int Matching(EItemQuality quality, int normal, int high, int collectable) => quality switch
    {
        EItemQuality.NQ => normal,
        EItemQuality.HQ => high,
        _ => normal + high + collectable,
    };
}
