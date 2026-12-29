namespace Questionable.Controller.Steps.Interactions;

internal static class Say
{
    internal static bool IsPreventedTurnIn(QuestStep step, Configuration configuration) =>
        step.InteractionType == EInteractionType.CompleteQuest && configuration.Advanced.PreventQuestCompletion;

    internal sealed class Factory(ExcelFunctions excelFunctions, Configuration configuration) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType is EInteractionType.AcceptQuest or EInteractionType.CompleteQuest)
            {
                if (step.ChatMessage == null || IsPreventedTurnIn(step, configuration))
                    return [];
            }
            else if (step.InteractionType != EInteractionType.Say)
                return [];


            if (step.ChatMessage == null)
                throw new ArgumentException($"{nameof(step.ChatMessage)} is missing", nameof(step));

            return [new MountStep.UnmountTask(), CreateTask(excelFunctions, quest, step.ChatMessage)];
        }
    }

    internal static Task CreateTask(ExcelFunctions excelFunctions, Quest quest, ChatMessage message) =>
        new(excelFunctions.GetDialogueText(quest, message.ExcelSheet, message.Key, isRegex: false).GetString() ??
            throw new InvalidOperationException($"No text for {message.Key}"));

    internal sealed record Task(string ChatMessage) : ITask
    {
        public override string ToString() => $"Say({ChatMessage})";
    }

    internal sealed class Executor(ChatFunctions chatFunctions) : DelayedTaskExecutor<Task>
    {
        protected override bool StartInternal()
        {
            chatFunctions.ExecuteCommand($"/say {Task.ChatMessage}");
            return true;
        }

        public override bool ShouldInterruptOnDamage() => true;
    }
}
