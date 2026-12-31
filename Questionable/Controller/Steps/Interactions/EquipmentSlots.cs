using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Questionable.Controller.Steps.Interactions;

internal static class EquipmentSlots
{
    public static List<ushort>? For(Item item) =>
        item.EquipSlotCategory.RowId switch
        {
            >= 1 and <= 11 => [(ushort)(item.EquipSlotCategory.RowId - 1)],
            12 => [11, 12], // rings
            13 => [0],
            17 => [13], // soul crystal
            _ => null,
        };

    // Category 6 is waist, which has no armory chest.
    public static InventoryType? ArmoryFor(uint categoryId) =>
        categoryId switch
        {
            1 or 13 => InventoryType.ArmoryMainHand,
            2 => InventoryType.ArmoryOffHand,
            3 => InventoryType.ArmoryHead,
            4 => InventoryType.ArmoryBody,
            5 => InventoryType.ArmoryHands,
            7 => InventoryType.ArmoryLegs,
            8 => InventoryType.ArmoryFeets,
            9 => InventoryType.ArmoryEar,
            10 => InventoryType.ArmoryNeck,
            11 => InventoryType.ArmoryWrist,
            12 => InventoryType.ArmoryRings,
            17 => InventoryType.ArmorySoulCrystal,
            _ => null,
        };

    public static unsafe bool IsEquipped(InventoryManager* inventoryManager, List<ushort> slots, uint itemId)
    {
        foreach (ushort slot in slots)
        {
            InventoryItem* itemSlot = inventoryManager->GetInventorySlot(InventoryType.EquippedItems, slot);
            if (itemSlot != null && itemSlot->ItemId == itemId)
                return true;
        }

        return false;
    }

    public static bool IsArmoryFullToast(IDataManager dataManager, SeString message) =>
        GameFunctions.GameStringEquals(message.TextValue,
            dataManager.GetString<LogMessage>(709, x => x.Text));

    public static unsafe bool TryFindFirstEmptySlot(InventoryContainer* container, out ushort slot)
    {
        for (ushort i = 0; i < container->Size; i++)
        {
            InventoryItem* itemSlot = container->GetInventorySlot(i);
            if (itemSlot == null || itemSlot->ItemId == 0)
            {
                slot = i;
                return true;
            }
        }

        slot = 0;
        return false;
    }

    internal abstract class GearExecutor<TTask>(IDataManager dataManager) : TaskExecutor<TTask>, IToastAware
    where TTask : class, ITask
    {
        private const int MaxAttempts = 3;

        private int _attempts;
        private bool _armoryFull;
        private DateTime _continueAt = DateTime.MaxValue;
        private DateTime _waitUntil;

        protected Item Item { get; private set; }
        protected List<ushort> TargetSlots { get; private set; } = null!;
        protected abstract uint ItemId { get; }
        protected abstract LocalText FailureText { get; }

        public override unsafe ETaskResult Update()
        {
            if (DateTime.Now < _continueAt)
                return ETaskResult.StillRunning;

            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (inventoryManager == null)
                return ETaskResult.StillRunning;

            if (IsDone(inventoryManager))
                return ETaskResult.TaskComplete;

            TryMove();
            _continueAt = DateTime.Now.AddSeconds(1);
            return ETaskResult.StillRunning;
        }

        public bool OnErrorToast(SeString message)
        {
            _armoryFull |= IsArmoryFullToast(dataManager, message);
            return false;
        }

        public override bool ShouldInterruptOnDamage() => true;

        protected override unsafe bool Start()
        {
            Item = dataManager.GetExcelSheet<Item>().GetRowOrDefault(ItemId) ??
                   throw new InvalidOperationException($"Item {ItemId} isn't in the Item sheet");
            TargetSlots = For(Item) ?? throw new InvalidOperationException("Not a piece of equipment");
            CheckItem(Item);

            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (inventoryManager != null && inventoryManager->GetInventoryContainer(InventoryType.EquippedItems) != null &&
                IsDone(inventoryManager))
                return false;

            _waitUntil = DateTime.Now.AddSeconds(30);
            TryMove();
            _continueAt = DateTime.Now.AddSeconds(1);
            return true;
        }

        protected virtual void CheckItem(Item item)
        {
        }

        protected abstract unsafe bool IsDone(InventoryManager* inventoryManager);

        protected abstract unsafe int? Move(InventoryManager* inventoryManager);

        // MoveItemSlot: 10/11 = can't change gear right now (busy, combat), 25 = no Armoury Chest room for what comes off.
        internal static bool CountsAsTry(int? result, bool waiting) => result is not (10 or 11) || !waiting;

        internal static bool ChestFull(int? result) => result == 25;

        private unsafe void TryMove()
        {
            if (_armoryFull)
                throw new NeedsPlayerException(_LE("The Armoury Chest is full, so the game won't change your gear. Make room in it, then restart Questionable."));

            if (_attempts >= MaxAttempts)
                throw new TaskException(FailureText);

            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (inventoryManager == null)
                return;

            int? result = Move(inventoryManager);
            _armoryFull |= ChestFull(result);
            if (CountsAsTry(result, DateTime.Now < _waitUntil))
                ++_attempts;
        }
    }
}
