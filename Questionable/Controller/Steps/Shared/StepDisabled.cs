namespace Questionable.Controller.Steps.Shared;

internal static class StepDisabled
{
    internal sealed class Factory(QuestFunctions questFunctions, QuestPriorityManager priorityManager) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (quest.Root.Disabled && sequence.Sequence == 0 && step.InteractionType == EInteractionType.Instruction &&
                priorityManager.IsAcceptOnly(quest.Id))
                return [new WaitAtEnd.NextStep(quest.Id, sequence.Sequence)];

            if (!step.Disabled && (step.InteractionType == EInteractionType.CompleteQuest ||
                                   !questFunctions.OnlyTurnInLeft(quest, sequence.Sequence)))
                return [];

            return [new Task()];
        }
    }

    internal sealed class Task : ITask
    {
        public override string ToString() => "StepDisabled";
    }

    internal sealed class Executor(ILogger<Executor> logger) : TaskExecutor<Task>
    {
        protected override bool Start() => true;

        public override ETaskResult Update()
        {
            logger.LogInformation("Skipping step, as it is disabled");
            return ETaskResult.SkipRemainingTasksForStep;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
