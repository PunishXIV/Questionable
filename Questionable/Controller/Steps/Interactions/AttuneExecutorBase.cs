using Dalamud.Game.Text.SeStringHandling;

namespace Questionable.Controller.Steps.Interactions;

internal abstract class AttuneExecutorBase<T>(GameFunctions gameFunctions, MovementController movementController,
    TaskToastClassifier toastClassifier) : TaskExecutor<T>, IToastAware
    where T : class, ITask
{
    private readonly InteractRetry _retry = new(DateTime.Now);
    private DateTime? _interactedAt;
    private bool _movedCloser;

    protected GameFunctions GameFunctions { get; } = gameFunctions;

    protected abstract bool IsDone();

    protected abstract bool Interact();

    private bool TryInteract()
    {
        _interactedAt = DateTime.Now;
        return Interact();
    }

    protected bool BeginInteract()
    {
        ProgressContext = InteractionProgressContext.FromActionUseOrDefault(TryInteract);
        return true;
    }

    public override ETaskResult Update()
    {
        if (IsDone())
            return ETaskResult.TaskComplete;

        if (movementController.IsPathRunning)
            return ETaskResult.StillRunning;

        if (_retry.Due(DateTime.Now, GameFunctions.IsOccupied()))
            TryInteract();
        return ETaskResult.StillRunning;
    }

    // The game's range check ignores height; a route can end below the target (2473).
    public bool OnErrorToast(SeString message)
    {
        if (_movedCloser || MappingTheRealmIpc.ReplacesVnavmesh || !Steps.Interactions.Interact.Executor.IsRefusal(true, _interactedAt, DateTime.Now) ||
            !toastClassifier.IsTooFarAway(message.TextValue) || Svc.Targets.Target is not { } target)
            return false;

        _movedCloser = true;
        movementController.NavigateTo(EMovementType.Quest, target.BaseId, target.Position, new() { StopDistance = 2f });
        return false;
    }

    public override bool ShouldInterruptOnDamage() => true;
}
