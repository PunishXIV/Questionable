using Questionable.Controller.Steps.Shared;
namespace Questionable.Controller.Steps.Movement;

internal static class MoveTo
{
    // Steps without a position in these zones still have to be there.
    private static readonly HashSet<uint> PlaceBoundTerritories = [212, 351, 128, 131, 133, 419];

    // MappingTheRealm plans the jump itself.
    internal static Vector3 Goal(QuestStep step, Vector3 position) =>
        step is { InteractionType: EInteractionType.Jump, JumpDestination: { } landing }
            ? landing.Position
            : position - (Vector3.UnitY * Travel.AboveFloor(step));

    internal sealed class Factory
    (
        IClientState clientState,
        IObjectTable objectTable,
        AetheryteData aetheryteData,
        IEnumerable<IOperationProvider> operationProviders,
        ILogger<Factory> logger) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (ProviderTravel.IsHandled(sequence, step, operationProviders))
                return [];

            // A walk onto a zone line counts as a failed move.
            if (step is { InteractionType: EInteractionType.WalkTo, TargetTerritoryId: { } nextZone } &&
                (nextZone != step.TerritoryId || step.Position == null) && Travel.CanTravel(step))
                return [new Travel.Task(nextZone, null, null)];

            if (step.Position != null)
                return CreateMoveTasks(step, step.Position.Value, Travel.Escorts(sequence), Travel.StopRange(sequence, step),
                    Travel.StaysWithNpc(sequence, step));
            if (step is
                {
                    InteractionType: EInteractionType.AttuneAetheryte
                            or EInteractionType.RegisterFreeOrFavoredAetheryte,
                    Aetheryte: { } aetheryteLocation,
                })
            {
                return CreateMoveTasks(step, aetheryteData.Locations[aetheryteLocation]);
            }

            if (step is { InteractionType: EInteractionType.AttuneAethernetShard, AethernetShard: { } aethernetShard })
                return CreateMoveTasks(step, aetheryteData.Locations[aethernetShard]);

            List<ITask> tasks = [];
            if (clientState.TerritoryType != step.TerritoryId &&
                Travel.CanTravel(step) &&
                (Travel.InteractTarget(step) != null || PlaceBoundTerritories.Contains(step.TerritoryId) &&
                    step.InteractionType != EInteractionType.EquipRecommended))
                tasks.Add(new Travel.Task(step.TerritoryId, null, Travel.InteractTarget(step)));
            if (step is { DataId: not null, StopDistance: not null })
                tasks.Add(new WaitNearTask(step.DataId.Value, step.StopDistance.Value));
            return tasks;
        }

        private IEnumerable<ITask> CreateMoveTasks(QuestStep step, Vector3 destination, bool escort = false, float range = 0,
            bool stay = false)
        {
            if (step.InteractionType == EInteractionType.Jump && step.JumpDestination != null &&
                (objectTable[0]!.Position - step.JumpDestination.Position).Length() <=
                (step.JumpDestination.StopDistance ?? 1f))
            {
                logger.LogInformation("We're at the jump destination, skipping movement");
                yield break;
            }

            destination = Goal(step, destination);
            yield return Travel.CanTravel(step)
                ? new Travel.Task(step.TerritoryId, destination, Travel.InteractTarget(step), range,
                    Travel.Follows(step) || escort && step.Mount == false,
                    step is { InteractionType: EInteractionType.WalkTo, Mount: false } ? step.DataId : null, OnFoot: Travel.OnFoot(step),
                    StopWithin: Travel.HoldBack(step), Redo: Travel.RedoAfterFight(step),
                    StayInZone: stay, StandWithin: Travel.StandRange(step),
                    KeepBehind: Travel.KeepBehind(step), NeedsIcon: Travel.NeedsIcon(step), Fight: Travel.LeadsToFight(step), AnyHeight: Travel.AnyHeight(step),
                    Grounded: Travel.StaysGrounded(step))
                : new Task(step, destination);
        }
    }

    internal sealed record Task
    (
        uint TerritoryId,
        Vector3 Destination,
        float? StopDistance = null,
        uint? DataId = null,
        EInteractionType InteractionType = EInteractionType.None) : ITask
    {
        public Task(QuestStep step, Vector3 destination)
            : this(step.TerritoryId,
                destination,
                step.CalculateActualStopDistance(),
                step.DataId,
                step.InteractionType)
        {
        }

        public bool ShouldRedoOnInterrupt() => true;

        public override string ToString() => $"MoveTo({Destination.ToString("G5", CultureInfo.InvariantCulture)})";
    }

    internal sealed class Executor(MovementController movementController, IObjectTable objectTable)
        : TaskExecutor<Task>, ITaskExecutor.IStoppable
    {
        public void StopNow()
        {
            if (movementController.Destination != null)
                movementController.Stop();
        }

        protected override bool Start()
        {
            try
            {
                if (objectTable[0] is { } player &&
                    Vector3.Distance(player.Position, Task.Destination) <= (Task.StopDistance ?? QuestStep.DefaultStopDistance))
                    return false;

                movementController.NavigateTo(EMovementType.Quest, Task.DataId, Task.Destination, new()
                {
                    StopDistance = Task.StopDistance,
                });
                return true;
            }
            catch (MovementController.PathfindingException e)
            {
                movementController.RecordFailure(e);
                throw;
            }
        }

        public override ETaskResult Update() =>
            movementController.IsPathRunning ? ETaskResult.StillRunning : ETaskResult.TaskComplete;

        public override bool ShouldInterruptOnDamage() => Task.InteractionType is EInteractionType.Jump;
    }

    internal sealed record WaitNearTask(uint DataId, float StopDistance) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;
    }

    internal sealed class WaitNearExecutor
    (
        GameFunctions gameFunctions,
        IObjectTable objectTable) : TaskExecutor<WaitNearTask>
    {
        protected override bool Start() => true;

        public override ETaskResult Update()
        {
            IGameObject? gameObject = gameFunctions.FindObjectByDataId(Task.DataId);
            if (gameObject == null ||
                (gameObject.Position - objectTable[0]!.Position).Length() > Task.StopDistance)
                throw new TaskException(_LE("Couldn't find the target nearby, and the step has no position to walk to."));

            return ETaskResult.TaskComplete;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
