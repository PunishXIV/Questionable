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

            Dictionary<uint, int>? needed = Craft.Needs(dataManager, sequence.Steps.SkipWhile(x => x != step)) is { } crafts
                ? Craft.Demand(crafts)
                : null;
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
