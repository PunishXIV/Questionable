using Dalamud.Game.ClientState.Objects.Enums;
namespace Questionable.Controller.Steps.Interactions;

internal static class AetheryteFreeOrFavored
{
    internal sealed class Factory : SimpleTaskFactory
    {
        public override ITask? CreateTask(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.RegisterFreeOrFavoredAetheryte)
                return null;
            if (!step.Aetheryte.HasValue)
                throw new ArgumentException($"{nameof(step.Aetheryte)} is missing", nameof(step));

            return new Register(step.Aetheryte.Value);
        }
    }

    internal sealed record Register(EAetheryteLocation AetheryteLocation) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;
        public override string ToString() => $"RegisterFreeOrFavoredAetheryte({AetheryteLocation})";
    }

    internal sealed class RegisterExecutor
    (
        AetheryteFunctions aetheryteFunctions,
        GameFunctions gameFunctions,
        MovementController movementController,
        TaskToastClassifier toastClassifier,
        ILogger<RegisterExecutor> logger) : AttuneExecutorBase<Register>(gameFunctions, movementController, toastClassifier)
    {
        protected override bool Start()
        {
            if (!aetheryteFunctions.IsAetheryteUnlocked(Task.AetheryteLocation))
                throw new NeedsPlayerException(_LE("Aetheryte {0} is not attuned", Task.AetheryteLocation));

            if (aetheryteFunctions.CanRegisterFreeOrFavored(Task.AetheryteLocation) ==
                AetheryteRegistrationResult.NotPossible)
            {
                logger.LogInformation("Could not register aetheryte {AetheryteLocation} as free or favored",
                    Task.AetheryteLocation);
                return false;
            }

            return BeginInteract();
        }

        protected override bool IsDone() =>
            aetheryteFunctions.CanRegisterFreeOrFavored(Task.AetheryteLocation) == AetheryteRegistrationResult.NotPossible;

        protected override bool Interact() => GameFunctions.InteractWith((uint)Task.AetheryteLocation, ObjectKind.Aetheryte);
    }
}
