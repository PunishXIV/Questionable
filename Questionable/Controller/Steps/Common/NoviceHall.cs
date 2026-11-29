using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;
using Quest = Questionable.Domain.Quest;
namespace Questionable.Controller.Steps.Common;

internal static class NoviceHall
{
    // React to Attack Markers, React to Floor Markers, React to Advanced Visual Indicators.
    internal static readonly uint[] Exercises = [1012, 1013, 1014];
    internal const uint NeophytesRing = 44410;
    internal const int MinLevel = 49;
    // The ring's EXP bonus stops at 60.
    internal const int MaxLevel = 59;
    private static readonly HashSet<ulong?> Failed = [];

    // The game has no readable exercise-done flag; the ring from the last exercise stands in for it.
    internal static bool Wanted(Job job, int level, bool hasRing) =>
        !hasRing && level is >= MinLevel and <= MaxLevel &&
        job is not (Job.ADV or Job.BLU or (>= Job.CRP and <= Job.FSH));

    private static unsafe bool HasRing()
    {
        InventoryManager* inventory = InventoryManager.Instance();
        return inventory != null &&
               inventory->GetInventoryItemCount(NeophytesRing, isHq: false, checkEquipped: true, checkArmory: true) > 0;
    }

    internal sealed class Factory(
        Configuration configuration,
        AutoDutyProvider autoDuty,
        QuestFunctions questFunctions,
        GameFunctions gameFunctions,
        ICondition condition,
        QuestPriorityManager priorityManager,
        ILogger<Factory> logger) : ITaskFactory
    {
        public unsafe IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (!configuration.General.RunNoviceHall || !quest.Info.IsMainScenarioQuest ||
                Failed.Contains(CharacterRun.CurrentId) ||
                !BetweenQuests.CanDetour(quest, step, questFunctions, condition, gameFunctions, priorityManager))
                return [];

            PlayerState* playerState = PlayerState.Instance();
            if (playerState == null ||
                !Wanted((Job)playerState->CurrentClassJobId, playerState->CurrentLevel, HasRing()))
                return [];

            // AutoDuty only knows it has a path; the game refuses a locked exercise ("Unable to use at this time").
            if (!Exercises.All(x => autoDuty.CanRunDuty(new DutyOptions { ContentFinderConditionId = x, Enabled = true }) &&
                                    gameFunctions.CfcToContentId.TryGetValue(x, out uint content) &&
                                    UIState.IsInstanceContentUnlocked(content)))
                return [];

            logger.LogInformation("Running the Hall of the Novice exercises for the Neophyte's Ring");
            return
            [
                .. Exercises.Select(x => new Duty.StartAutoDutyTask(x, Duty.Mode.NoviceHall, AllowUnsync: false)),
                new Done(),
            ];
        }
    }

    internal sealed record Done : IOptionalGroupEnd
    {
        public bool RetryStep => true;

        public void OnFailed(Exception exception) =>
            Pause(_LF("Couldn't finish the Hall of the Novice exercises: {0}. Carrying on; it won't be tried again this session.",
                exception.Message.TrimEnd('.')));

        public override string ToString() => "NoviceHallDone";
    }

    private static void Pause(string message)
    {
        Failed.Add(CharacterRun.CurrentId);
        Svc.Chat.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor);
    }

    internal sealed class DoneExecutor : TaskExecutor<Done>
    {
        protected override bool Start() => true;

        public override ETaskResult Update()
        {
            if (!HasRing())
                Pause(_L("The Hall of the Novice exercises ended without the Neophyte's Ring. Carrying on; it won't be tried again this session."));
            return ETaskResult.RetryStep;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
