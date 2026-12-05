using Dalamud.Game.ClientState.Objects.Enums;
namespace Questionable.Controller.Steps.Interactions;

internal static class Aetheryte
{
    internal sealed class Factory(AetheryteFunctions aetheryteFunctions) : SimpleTaskFactory
    {
        public override ITask? CreateTask(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.AttuneAetheryte)
                return null;
            if (!step.Aetheryte.HasValue)
                throw new ArgumentException($"{nameof(step.Aetheryte)} is missing", nameof(step));
            if (aetheryteFunctions.IsAetheryteUnlocked(step.Aetheryte.Value) && step.SkipConditions?.StepIf?.Never != true)
                return null;

            return new Attune(step.Aetheryte.Value, step.SkipConditions?.StepIf);
        }
    }

    internal sealed record Attune(EAetheryteLocation AetheryteLocation, SkipStepConditions? SkipStepConditions) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;
        public override string ToString() => $"AttuneAetheryte({AetheryteLocation})";
    }

    internal sealed class AttuneExecutor
    (
        AetheryteFunctions aetheryteFunctions,
        GameFunctions gameFunctions,
        MovementController movementController,
        TaskToastClassifier toastClassifier,
        ILogger<AttuneExecutor> logger) : AttuneExecutorBase<Attune>(gameFunctions, movementController, toastClassifier)
    {
        protected override bool Start()
        {
            if (!aetheryteFunctions.IsAetheryteUnlocked(Task.AetheryteLocation) || (Task.SkipStepConditions != null && Task.SkipStepConditions.Never))
            {
                logger.LogInformation("Attuning to aetheryte {Aetheryte}", Task.AetheryteLocation);
                return BeginInteract();
            }

            logger.LogInformation("Already attuned to aetheryte {Aetheryte}", Task.AetheryteLocation);
            return false;
        }

        protected override bool IsDone() => aetheryteFunctions.IsAetheryteUnlocked(Task.AetheryteLocation);

        protected override bool Interact() => GameFunctions.InteractWith((uint)Task.AetheryteLocation, ObjectKind.Aetheryte);
    }
}
