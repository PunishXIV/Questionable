using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Interactions;

internal static class EquipItem
{
    internal sealed class Factory : ITaskFactory
    {
        public unsafe IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.EquipItem)
                return [];
            if (!step.ItemId.HasValue)
                throw new ArgumentException($"{nameof(step.ItemId)} is missing", nameof(step));

            Task equip = new(step.ItemId.Value);
            return CrystalSwitch(equip.ItemId, (Job)PlayerState.Instance()->CurrentClassJobId, ClassJobUtils.CanEquip) is { } job
                ? [new SwitchClassJob.Task(job), equip]
                : [equip];
        }

        // The game refuses a soul crystal on any other job (1056, 1074).
        internal static Job? CrystalSwitch(uint item, Job current, Func<Job, bool> canEquip) =>
            ClassJobUtils.CrystalJob(item) is { } job && ClassJobUtils.ClassOf(job) is var baseClass && current != job && current != baseClass
                ? canEquip(job) ? job : baseClass
                : null;
    }

    internal sealed record Task(uint ItemId) : ITask
    {
        public override string ToString() => $"Equip({ItemId})";
    }

    internal sealed class Executor
    (
        IDataManager dataManager,
        ILogger<Executor> logger) : EquipmentSlots.GearExecutor<Task>(dataManager)
    {
        private static readonly IReadOnlyList<InventoryType> SourceInventoryTypes =
        [
            InventoryType.ArmoryMainHand,
            InventoryType.ArmoryOffHand,
            InventoryType.ArmoryHead,
            InventoryType.ArmoryBody,
            InventoryType.ArmoryHands,
            InventoryType.ArmoryLegs,
            InventoryType.ArmoryFeets,

            InventoryType.ArmoryEar,
            InventoryType.ArmoryNeck,
            InventoryType.ArmoryWrist,
            InventoryType.ArmoryRings,

            InventoryType.ArmorySoulCrystal,

            InventoryType.Inventory1,
            InventoryType.Inventory2,
            InventoryType.Inventory3,
            InventoryType.Inventory4,
        ];

        protected override uint ItemId => Task.ItemId;
        protected override LocalText FailureText => _LE("Unable to equip gear.");

        protected override unsafe bool IsDone(InventoryManager* inventoryManager) =>
            EquipmentSlots.IsEquipped(inventoryManager, TargetSlots, Task.ItemId);

        protected override unsafe int? Move(InventoryManager* inventoryManager)
        {
            if (inventoryManager->GetInventoryContainer(InventoryType.EquippedItems) == null)
                return null;

            if (IsDone(inventoryManager))
            {
                logger.LogInformation("Already equipped {Item}, skipping step", Item.Name.ToString(null, CultureInfo.InvariantCulture));
                return null;
            }

            foreach (InventoryType sourceInventoryType in SourceInventoryTypes)
            {
                InventoryContainer* sourceContainer = inventoryManager->GetInventoryContainer(sourceInventoryType);
                if (sourceContainer == null)
                    continue;

                if (inventoryManager->GetItemCountInContainer(Task.ItemId, sourceInventoryType, isHq: true) == 0 &&
                    inventoryManager->GetItemCountInContainer(Task.ItemId, sourceInventoryType) == 0)
                {
                    continue;
                }

                for (ushort sourceSlot = 0; sourceSlot < sourceContainer->Size; sourceSlot++)
                {
                    InventoryItem* sourceItem = sourceContainer->GetInventorySlot(sourceSlot);
                    if (sourceItem == null || sourceItem->ItemId != Task.ItemId)
                        continue;

                    ushort targetSlot = TargetSlots
                        .Where(x =>
                        {
                            InventoryItem* itemSlot = inventoryManager->GetInventorySlot(InventoryType.EquippedItems, x);
                            return itemSlot == null || itemSlot->ItemId == 0;
                        })
                        .Concat(TargetSlots).First();

                    logger.LogInformation(
                        "Equipping item from {SourceInventory}, {SourceSlot} to {TargetInventory}, {TargetSlot}",
                        sourceInventoryType, sourceSlot, InventoryType.EquippedItems, targetSlot);

                    int result = inventoryManager->MoveItemSlot(sourceInventoryType, sourceSlot,
                        InventoryType.EquippedItems, targetSlot, a6: true);
                    logger.LogDebug("MoveItemSlot result: {Result}", result);
                    return result;
                }
            }

            throw AnimaWeapon.Contains(dataManager.GetExcelSheet<AnimaWeaponItem>(), Task.ItemId)
                ? new NeedsPlayerException(_LE("This quest needs {0}, but it isn't in your inventory or Armoury Chest. Put it there, then restart Questionable.",
                    dataManager.ItemName(Task.ItemId)))
                : new TaskException(_LE("Could not equip item {0}.", Task.ItemId));
        }
    }
}
