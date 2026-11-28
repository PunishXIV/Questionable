using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using static Questionable.Controller.Steps.ITaskExecutor;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Shared;

internal static class Gather
{
    internal sealed class Factory(IDataManager dataManager) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.Gather)
                yield break;

            Dictionary<uint, int>? needed = CraftNeeds(sequence, step);
            foreach (GatheredItem itemToGather in step.ItemsToGather)
            {
                GatheredItem item = itemToGather;
                if (needed != null && item.Collectability == 0)
                {
                    int count = Math.Min(item.ItemCount, needed.GetValueOrDefault(item.ItemId));
                    if (count <= 0)
                        continue;
                    item = new GatheredItem { ItemId = item.ItemId, AlternativeItemId = item.AlternativeItemId, ItemCount = count };
                }

                yield return new Task(item);
                yield return new WaitAtEnd.WaitDelay();
            }
        }

        // Parts the player already crafted (often HQ) don't need their materials gathered again.
        private Dictionary<uint, int>? CraftNeeds(QuestSequence sequence, QuestStep step)
        {
            List<(int Missing, int Yield, (uint ItemId, int Amount)[] Ingredients)> crafts = [];
            foreach (QuestStep craft in sequence.Steps.SkipWhile(x => x != step).Where(x => x.InteractionType == EInteractionType.Craft))
            {
                if (craft is not { ItemId: { } itemId, ItemCount: { } count } ||
                    dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup ||
                    FirstRecipe(lookup) is not { } recipe)
                    return null;

                crafts.Add((count - Owned(itemId), recipe.AmountResult,
                    [.. Enumerable.Range(0, 6).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i]))]));
            }

            return crafts.Count == 0 ? null : RawNeeded(crafts);
        }

        private static Recipe? FirstRecipe(RecipeLookup lookup) =>
            ((RowRef<Recipe>[])[lookup.CRP, lookup.BSM, lookup.ARM, lookup.GSM, lookup.LTW, lookup.WVR, lookup.ALC, lookup.CUL])
            .Where(x => x.RowId != 0)
            .Select(x => x.ValueNullable)
            .FirstOrDefault(x => x != null);

        private static unsafe int Owned(uint itemId)
        {
            InventoryManager* inventory = InventoryManager.Instance();
            return inventory == null
                ? 0
                : inventory->GetInventoryItemCount(itemId, checkEquipped: false) +
                  inventory->GetInventoryItemCount(itemId, isHq: true, checkEquipped: false);
        }

        internal static Dictionary<uint, int> RawNeeded(
            IEnumerable<(int Missing, int Yield, (uint ItemId, int Amount)[] Ingredients)> crafts)
        {
            Dictionary<uint, int> needed = [];
            foreach (var (missing, perCraft, ingredients) in crafts.Where(x => x.Missing > 0))
            {
                int runs = (missing + Math.Max(1, perCraft) - 1) / Math.Max(1, perCraft);
                foreach (var (itemId, amount) in ingredients.Where(x => x.ItemId != 0 && x.Amount > 0))
                    needed[itemId] = needed.GetValueOrDefault(itemId) + runs * amount;
            }

            return needed;
        }
    }

    internal sealed record Task(GatheredItem GatheredItem) : ITask
    {
        public override string ToString()
        {
            if (GatheredItem.Collectability == 0)
                return $"Gather({GatheredItem.ItemCount}x {GatheredItem.ItemId})";

            return
                $"Gather({GatheredItem.ItemCount}x {GatheredItem.ItemId} {SeIconChar.Collectible.ToIconString()} {GatheredItem.Collectability})";
        }
    }

    internal sealed class Executor(GatheringController gatheringController) : TaskExecutor<Task>,
        IStoppable
    {
        private Guid? _operationId;

        public override ETaskResult Update()
        {
            return gatheringController.Update(_operationId) switch
            {
                GatheringController.EStatus.Complete => ETaskResult.TaskComplete,
                var _ => ETaskResult.StillRunning
            };
        }

        public void StopNow() => gatheringController.StopIfCurrent(_operationId);

        // Gather & Chill handles movement and gathering; combat interrupts would just fight it
        public override bool ShouldInterruptOnDamage() => false;
        protected override bool Start()
        {
            return gatheringController.Start(new(Task.GatheredItem.ItemId, Task.GatheredItem.ItemCount,
                Task.GatheredItem.Collectability), out _operationId);
        }
    }
}
