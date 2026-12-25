using FFXIVClientStructs.FFXIV.Client.Game;

namespace Questionable.Controller.Steps.Shared;

internal static class AbandonQuest
{

    internal sealed record Task(Quest? Quest) : ITask
    {
        public override string ToString() => $"AbandonQuest({Quest?.Id.Value.ToString(CultureInfo.InvariantCulture) ?? "???"})";
    }

    internal sealed class Executor
    (
        IClientState clientState,
        IObjectTable objectTable,
        ICondition condition,
        IChatGui chatGui,
        Configuration configuration,
        GameFunctions gameFunctions,
        QuestFunctions questFunctions,
        QuestController questController,
        ILogger<Executor> logger) : TaskExecutor<Task>
    {
        private uint _attempts;
        protected override bool Start()
        {
            if (objectTable[0] == null || !clientState.IsLoggedIn || Task.Quest == null)
            {
                throw new TaskException(_LE("Not logged in, or there's no quest to abandon."));
            }

            if (condition[ConditionFlag.InCombat] ||
                condition[ConditionFlag.Unconscious] ||
                condition[ConditionFlag.BoundByDuty] ||
                condition[ConditionFlag.InDeepDungeon] ||
                condition[ConditionFlag.WatchingCutscene] ||
                condition[ConditionFlag.WatchingCutscene78] ||
                condition[ConditionFlag.BetweenAreas] ||
                condition[ConditionFlag.BetweenAreas51] ||
                gameFunctions.IsOccupied())
            {
                throw new TaskException(_LE("Player is busy"));
            }

            if (!((QuestInfo)Task.Quest.Info).CanCancel)
            {
                throw new TaskException(_LE("Quest cannot be cancelled"));
            }

            SendAbandon();
            return true;
        }

        public override ETaskResult Update()
        {
            if (Task.Quest == null || !questFunctions.IsQuestAccepted(Task.Quest.Id))
            {
                logger.LogInformation("Quest abandoned");
                chatGui.Print(Task.Quest != null ? _LF("Quest abandoned: {0}", Task.Quest.Info.Name) : _L("Quest abandoned"));
                return ETaskResult.TaskComplete;
            }
            if (EzThrottler.Throttle("AbandonQuest")) SendAbandon();
            return ETaskResult.StillRunning;
        }

        public void SendAbandon()
        {
            if (_attempts >= 5)
            {
                configuration.Advanced.AbandonQuestBeforeCompletion = false;
                configuration.Save();
                throw new TaskException(_LE("AbandonQuest failed, disabling config option and stopping automatic questing."));
            }
            logger.LogInformation("Firing AbandonQuest for {QuestId}", Task.Quest?.Id.Value);
            GameMain.ExecuteCommand((int)GameCommand.AbandonQuest, (int)Task.Quest!.Id.Value);
            _attempts += 1;
            if (configuration.Advanced.RemoveFromPriorityWhenAbandoned)
                questController.PriorityManager.Remove(Task.Quest.Id);
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
