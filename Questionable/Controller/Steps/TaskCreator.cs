using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;
namespace Questionable.Controller.Steps;

[RegisterSingleton]
internal sealed class TaskCreator
(
    IServiceProvider serviceProvider,
    TerritoryData territoryData,
    IClientState clientState,
    IChatGui chatGui,
    Configuration configuration,
    ILogger<TaskCreator> logger)
{
    private readonly IChatGui _chatGui = chatGui;
    private readonly IClientState _clientState = clientState;
    private readonly ILogger<TaskCreator> _logger = logger;
    private readonly IServiceProvider _serviceProvider = serviceProvider;
    private readonly TerritoryData _territoryData = territoryData;

    // Answering an entry question that is already open enters before the queue gets to its own entry task (1060).
    internal bool EnteredEarly(IEnumerable<ITask> remaining) => EnteredEarly(remaining,
        cfcId => _territoryData.TryGetCfc(cfcId, out TerritoryData.CfcData? cfc) && _clientState.TerritoryType == cfc.TerritoryId);

    internal static bool EnteredEarly(IEnumerable<ITask> remaining, Func<uint, bool> isInside) =>
        remaining.OfType<QuestBattle.Start>().FirstOrDefault() is { } start && isInside(start.CfcId);

    public IReadOnlyList<ITask> CreateTasks(Quest quest, byte sequenceNumber, QuestSequence? sequence, QuestStep? step)
    {
        List<ITask> newTasks;

        if (!configuration.Advanced.Debug && quest.Root.Disabled && sequenceNumber.Equals(1))
        {
            var reason = (quest.Root.Comment ?? "<no reason specified>").Split('\n', 2)[0];
            _chatGui.Print(_LF("'{0}' is marked as disabled: {1}. Complete it manually; its path may not run correctly.",
                    quest.Info.Name, reason.TrimEnd('.')),
                CommandHandler.MessageTag, CommandHandler.TagColor);
        }

        if (sequence == null)
        {
            if (!quest.Root.Disabled &&
                quest.FindSequence((byte)(sequenceNumber - 1)) is { } prevSequence &&
                !prevSequence.Steps.Any(x => x is { InteractionType: EInteractionType.Duty or EInteractionType.SinglePlayerDuty }))
            {
                _chatGui.PrintError(
                    _LF("Path for quest '{0}' ({1}) does not contain sequence {2}, please report this: https://github.com/PunishXIV/Questionable/discussions/20", quest.Info.Name, quest.Id, sequenceNumber),
                    CommandHandler.MessageTag, CommandHandler.TagColor);
            }

            newTasks = [new WaitAtEnd.StepOrSequence()];
        }
        else if (step == null)
            newTasks = [sequence.Unfilled ? new WaitAtEnd.Unfilled(quest.Info.Name, sequence.Sequence) : new WaitAtEnd.StepOrSequence()];
        else
        {
            using IServiceScope scope = _serviceProvider.CreateScope();
            List<ITaskFactory> factories = scope.ServiceProvider.GetRequiredService<IEnumerable<ITaskFactory>>().ToList();
            newTasks = factories
                .SelectMany(x => x.CreateAllTasks(quest, sequence, step))
                .ToList();

            QuestBattle.Start? questBattleTask = newTasks
                .Where(y => y is QuestBattle.Start)
                .Cast<QuestBattle.Start>()
                .FirstOrDefault();
            if (questBattleTask != null &&
                _territoryData.TryGetCfc(questBattleTask.CfcId,
                    out TerritoryData.CfcData? cfcData))
            {
                if (_clientState.TerritoryType == cfcData.TerritoryId)
                {
                    int index = newTasks.IndexOf(questBattleTask);
                    _logger.LogWarning(
                        "Skipping {SkippedTaskCount} out of {TotalCount} tasks, questionable was started while in single player duty",
                        index + 1, newTasks.Count);

                    newTasks.RemoveRange(0, index + 1);
                    _logger.LogInformation("Next actual task: {NextTask}, total tasks left: {RemainingTaskCount}",
                        newTasks.FirstOrDefault(),
                        newTasks.Count);
                }
            }

            WaitAtEnd.TerritoryEntered? waitForTerritory = newTasks
                .Where(y => y is WaitAtEnd.TerritoryEntered)
                .Cast<WaitAtEnd.TerritoryEntered>()
                .FirstOrDefault();
            if (waitForTerritory != null &&
                _clientState.TerritoryType == waitForTerritory.TerritoryId)
            {
                int index = newTasks.IndexOf(waitForTerritory);
                _logger.LogWarning(
                        "Skipping {SkippedTaskCount} out of {TotalCount} tasks, we are already in TargetTerritoryId:{TerritoryId}",
                        index + 1, newTasks.Count, waitForTerritory.TerritoryId);
                newTasks.RemoveRange(0, index + 1);
                _logger.LogInformation("Next actual task: {NextTask}, total tasks left: {RemainingTaskCount}",
                    newTasks.FirstOrDefault(),
                    newTasks.Count);
            }

            if (SwitchClassJob.EarlierSwitch(sequence, step) is { } switchStep)
            {
                List<ITask> switchTasks = factories.OfType<SwitchClassJob.Factory>().Single()
                    .CreateAllTasks(quest, sequence, switchStep).ToList();
                if (switchTasks.OfType<SwitchClassJob.Task>().FirstOrDefault() is { } switchTask &&
                    !SwitchClassJob.IsCurrentJob(switchTask.ClassJob))
                {
                    _logger.LogInformation("Job changed since this sequence switched to {Job}, switching back", switchTask.ClassJob);
                    newTasks.InsertRange(0, switchTasks);
                }
            }
            else if (sequence.Sequence > 0 && SwitchClassJob.AcceptedJob(quest.Id, quest.Info.ClassJobs, quest.Info.Level,
                         sequence.Steps.Any(x => x.InteractionType is EInteractionType.Combat or EInteractionType.SinglePlayerDuty or EInteractionType.Duty)) is { } acceptedJob)
            {
                _logger.LogInformation("{QuestId} was accepted as {Job}, switching back", quest.Id, acceptedJob);
                newTasks.Insert(0, new SwitchClassJob.Task(acceptedJob));
            }
        }

        if (newTasks.Count == 0)
            _logger.LogInformation("Nothing to execute for step?");
        else
        {
            _logger.LogInformation("Tasks for {QuestId}, {Sequence}, {Step} (from {Source}): {Tasks}",
                quest.Id, sequenceNumber, step != null ? sequence?.Steps.IndexOf(step) : null,
                sequence?.FromGameData == true ? "game data" : "path file",
                string.Join(", ", newTasks.Select(x => x.ToString())));
        }

        return newTasks;
    }
}
