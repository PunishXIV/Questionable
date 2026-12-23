namespace Questionable.Controller.Steps.Interactions;

internal abstract class AttuneExecutorBase<T>(GameFunctions gameFunctions) : TaskExecutor<T>
    where T : class, ITask
{
    private readonly InteractRetry _retry = new(DateTime.Now);

    protected GameFunctions GameFunctions { get; } = gameFunctions;

    protected abstract bool IsDone();

    protected abstract bool Interact();

    protected bool BeginInteract()
    {
        ProgressContext = InteractionProgressContext.FromActionUseOrDefault(Interact);
        return true;
    }

    public override ETaskResult Update()
    {
        if (IsDone())
            return ETaskResult.TaskComplete;

        if (_retry.Due(DateTime.Now, GameFunctions.IsOccupied()))
            Interact();
        return ETaskResult.StillRunning;
    }

    public override bool ShouldInterruptOnDamage() => true;
}
