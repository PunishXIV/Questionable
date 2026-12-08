namespace Questionable.Controller.Steps;

internal abstract class TaskExecutor<T> : ITaskExecutor
where T : class, ITask
{
    protected T Task { get; set; } = null!;
    public InteractionProgressContext? ProgressContext { get; set; }
    ITask ITaskExecutor.CurrentTask => Task;

    public virtual bool WasInterrupted()
    {
        if (ProgressContext is { } progressContext)
        {
            progressContext.Update();
            return progressContext.WasInterrupted();
        }

        return false;
    }

    public Type GetTaskType() => typeof(T);

    public bool Start(ITask task)
    {
        if (task is T t)
        {
            Task = t;
            return Start();
        }

        throw new TaskException(_LE("Unable to cast {0} to {1}", task.GetType(), typeof(T)));
    }

    public abstract ETaskResult Update();

    public abstract bool ShouldInterruptOnDamage();

    protected abstract bool Start();
}
