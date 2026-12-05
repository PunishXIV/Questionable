using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Questionable.Controller.Steps.Interactions;

internal static class AethernetShard
{
    internal sealed class Factory : SimpleTaskFactory
    {
        public override ITask? CreateTask(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.AttuneAethernetShard)
                return null;
            if (!step.AethernetShard.HasValue)
                throw new ArgumentException($"{nameof(step.AethernetShard)} is missing", nameof(step));

            return new Attune(step.AethernetShard.Value);
        }
    }

    internal sealed record Attune(EAetheryteLocation AetheryteLocation) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;
        public override string ToString() => $"AttuneAethernetShard({AetheryteLocation})";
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
            if (!aetheryteFunctions.IsAetheryteUnlocked(Task.AetheryteLocation))
            {
                logger.LogInformation("Attuning to aethernet shard {AethernetShard}", Task.AetheryteLocation);
                return BeginInteract();
            }

            logger.LogInformation("Already attuned to aethernet shard {AethernetShard}", Task.AetheryteLocation);
            return false;
        }

        protected override bool IsDone() => aetheryteFunctions.IsAetheryteUnlocked(Task.AetheryteLocation);

        protected override bool Interact() => GameFunctions.InteractWith((uint)Task.AetheryteLocation, ObjectKind.Aetheryte);
    }
}
