using Dalamud.Game.Text.SeStringHandling;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;
using static Questionable.Controller.Steps.ITaskExecutor;
using MountStep = Questionable.Controller.Steps.Common.MountStep;

namespace Questionable.Controller;

internal abstract class MiniTaskController<T> : IDisposable
{
    private readonly IChatGui _chatGui;
    private readonly ICondition _condition;
    private readonly ITaskInterruptionSource _interrupts;
    private readonly TaskToastClassifier _toastClassifier;
    private readonly Action<string> _notifyOnFailure;
    private readonly ILogger<T> _logger;
    private readonly IServiceProvider _serviceProvider;
    private bool _disposed;
    protected readonly TaskQueue _taskQueue;

    protected MiniTaskController(IChatGui chatGui, ICondition condition, IServiceProvider serviceProvider,
        ITaskInterruptionSource interrupts, TaskToastClassifier toastClassifier,
        Action<string> notifyOnFailure, ILogger<T> logger)
    {
        _chatGui = chatGui;
        _logger = logger;
        _taskQueue = new TaskQueue(logger);
        _serviceProvider = serviceProvider;
        _interrupts = interrupts;
        _toastClassifier = toastClassifier;
        _notifyOnFailure = notifyOnFailure;
        _condition = condition;

        try
        {
            _interrupts.Interrupted += HandleInterruption;
        }
        catch
        {
            try
            {
                // An event accessor can attach the handler and still throw.
                Unsubscribe();
            }
            catch (Exception cleanupError)
            {
                _logger.LogError(cleanupError, "Unable to roll back task interruption subscription");
            }
            throw;
        }
    }

    public virtual void Dispose() => Unsubscribe();

    private void Unsubscribe()
    {
        if (_disposed)
            return;
        _disposed = true;
        _interrupts.Interrupted -= HandleInterruption;
    }

    protected virtual bool CanStartNextTask() => true;

    protected virtual void UpdateCurrentTask()
    {
        if (_taskQueue.CurrentTaskExecutor == null)
        {
            if (!CanStartNextTask() || !_taskQueue.TryDequeue(out ITask? upcomingTask))
                return;

            StartTask(upcomingTask);

            return;
        }

        ITaskExecutor currentExecutor = _taskQueue.CurrentTaskExecutor;
        ETaskResult result;
        try
        {
            if (currentExecutor.WasInterrupted())
            {
                InterruptQueueWithCombat();
                return;
            }

            result = currentExecutor.Update();
        }
        catch (Exception e)
        {
            if (TryFailOptionalGroup(e, currentExecutor.CurrentTask))
                return;

            OnTaskFailure(e, currentExecutor.CurrentTask);
            string msg = ReportFailure(e, currentExecutor.CurrentTask, starting: false);
            if (!_taskQueue.CancelFailed && TryHandleTaskFailure(e, currentExecutor.CurrentTask))
                return;
            Stop("Task failed to update");
            _notifyOnFailure(msg);
            return;
        }

        // Updating a task can stop automation or replace the queue.
        if (!ReferenceEquals(_taskQueue.CurrentTaskExecutor, currentExecutor))
            return;

        switch (result)
        {
            case ETaskResult.StillRunning:
                return;

            case ETaskResult.SkipRemainingTasksForStep:
                _logger.LogInformation("{Task} → {Result}, skipping remaining tasks for step",
                    _taskQueue.CurrentTaskExecutor.CurrentTask, result);
                if (!CanStartNextTask())
                {
                    Stop("Replacement tasks blocked");
                    return;
                }
                if (!CancelCurrentTask())
                    return;

                if (!CanStartNextTask())
                    return;

                while (_taskQueue.TryDequeue(out ITask? nextTask))
                {
                    if (nextTask is ILastTask)
                    {
                        StartTask(nextTask);
                        return;
                    }
                }

                return;

            case ETaskResult.TaskComplete:
            case ETaskResult.CreateNewTasks:
                if (!CanStartNextTask())
                {
                    Stop("Task completed with unresolved operation");
                    return;
                }

                _logger.Log(LogLevelFor(_taskQueue.CurrentTaskExecutor.CurrentTask),
                    "{Task} → {Result}, remaining tasks: {RemainingTaskCount}",
                    _taskQueue.CurrentTaskExecutor.CurrentTask, result, _taskQueue.RemainingTasks.Count());

                OnTaskComplete(_taskQueue.CurrentTaskExecutor.CurrentTask);

                if (result == ETaskResult.CreateNewTasks && _taskQueue.CurrentTaskExecutor is IExtraTaskCreator extraTaskCreator)
                    _taskQueue.EnqueueAll(extraTaskCreator.CreateExtraTasks());

                _taskQueue.CurrentTaskExecutor = null;

                return;

            case ETaskResult.NextStep:
                if (!CanStartNextTask())
                {
                    Stop("Next step blocked");
                    return;
                }

                _logger.Log(LogLevelFor(_taskQueue.CurrentTaskExecutor.CurrentTask), "{Task} → {Result}",
                    _taskQueue.CurrentTaskExecutor.CurrentTask, result);

                ILastTask lastTask = (ILastTask)_taskQueue.CurrentTaskExecutor.CurrentTask;
                _taskQueue.CurrentTaskExecutor = null;

                OnNextStep(lastTask);
                return;

            case ETaskResult.RetryStep:
            case ETaskResult.RestartSequence:
                _logger.LogInformation("{Task} → {Result}, clearing queue",
                    _taskQueue.CurrentTaskExecutor.CurrentTask, result);

                if (!CanStartNextTask())
                {
                    Stop("Retry blocked");
                    return;
                }

                if (!_taskQueue.Reset())
                {
                    Stop("Task cancellation failed");
                    return;
                }
                if (!CanStartNextTask())
                    return;
                if (result == ETaskResult.RestartSequence)
                    OnRestartSequence();
                else
                    OnRetryStep();
                return;

            case ETaskResult.End:
                _logger.LogInformation("{Task} → {Result}", _taskQueue.CurrentTaskExecutor.CurrentTask, result);
                Stop("Task end");
                return;
        }
    }

    private static LogLevel LogLevelFor(ITask task) =>
        task is WaitAtEnd.WaitDelay or WaitAtEnd.NextStep or SkipCondition.Task ? LogLevel.Debug : LogLevel.Information;

    private Queue<string>? _recentTasks;

    internal IReadOnlyList<string> RecentTasks => _recentTasks is { } tasks ? [.. tasks] : [];

    internal bool StartedAnyTask { get; set; }

    private void StartTask(ITask task)
    {
        try
        {
            StartedAnyTask = true;
            _logger.Log(LogLevelFor(task), "Starting task {TaskName}", task.ToString());
            (_recentTasks ??= new()).Enqueue(task.ToString() ?? string.Empty);
            while (_recentTasks.Count > 10)
                _recentTasks.Dequeue();
            ITaskExecutor taskExecutor = _serviceProvider.GetRequiredKeyedService<ITaskExecutor>(task.GetType());
            _taskQueue.StartTask(taskExecutor, task);
        }
        catch (Exception e)
        {
            if (TryFailOptionalGroup(e, task))
                return;

            OnTaskFailure(e, task);
            string msg = ReportFailure(e, task, starting: true);
            if (!_taskQueue.CancelFailed && TryHandleTaskFailure(e, task))
                return;
            Stop("Task failed to start");
            _notifyOnFailure(msg);
        }
    }

    protected bool TryFailOptionalGroup(Exception e, ITask task)
    {
        if (_taskQueue.RemainingTasks.OfType<IOptionalGroupEnd>().FirstOrDefault() is not { } groupEnd)
            return false;

        _logger.LogWarning(e, "Optional task {TaskName} failed, dropping the rest of its group", task);
        OnTaskFailure(e, task);
        groupEnd.OnFailed(e);
        if (groupEnd.RetryStep && !CanStartNextTask())
        {
            Stop("Retry blocked");
            return true;
        }

        if (!_taskQueue.Reset())
        {
            Stop("Task cancellation failed");
            return true;
        }

        if (groupEnd.RetryStep)
            OnRetryStep();
        return true;
    }

    private string ReportFailure(Exception e, ITask task, bool starting)
    {
        if (e is NeedsPlayerException)
        {
            _logger.LogInformation("{TaskName} needs the player: {Reason}", task.ToString(), e.Message);
            _chatGui.Print(InChat(TaskException.ShownText(e)), CommandHandler.MessageTag, CommandHandler.TagColor);
            return TaskException.ShownText(e);
        }

        if (starting)
            _logger.LogError(e, "Failed to start task {TaskName}", task.ToString());
        else
            _logger.LogError(e, "Failed to update task {TaskName}", task.ToString());

        string reason = TaskException.ShownText(e).TrimEnd('.', '。');
        string msg = starting
            ? _LF("Could not start '{0}': {1}.", task, reason)
            : _LF("Could not complete '{0}': {1}.", task, reason);
        _chatGui.PrintError(
            InChat(_LF("{0} Please check /xllog for more details.", msg)), CommandHandler.MessageTag, CommandHandler.TagColor);
        OnErrorShown(new ProblemEventArgs(ErrorKinds.FromMessage(e.Message), e.Message, task.ToString(),
            MappingTheRealmIpc.FailureCode(e), (task as Steps.Movement.Travel.Task)?.TerritoryId));
        return msg;
    }

    protected virtual void OnErrorShown(ProblemEventArgs problem)
    {
    }

    private string InChat(string message) => FailedIn is { } where
        ? _LF("[{0}] {1}: {2}", DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), where, message)
        : _LF("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), message);

    protected virtual string? FailedIn => null;

    protected virtual void OnTaskFailure(Exception exception, ITask task)
    {
    }

    protected virtual bool TryHandleTaskFailure(Exception exception, ITask task) => false;

    protected virtual void OnTaskComplete(ITask task)
    {
    }

    protected virtual void OnNextStep(ILastTask task)
    {
    }

    protected virtual void OnRestartSequence()
    {
        Stop("RestartSequence not supported");
    }

    protected virtual void OnRetryStep()
    {
        Stop("RetryStep not supported");
    }

    public abstract void Stop(string label);

    protected bool CancelCurrentTask()
    {
        if (_taskQueue.CancelCurrentTask())
            return true;

        Stop("Task cancellation failed");
        return false;
    }

    public virtual IList<string> GetRemainingTaskNames() => _taskQueue.RemainingTasks.Select(x => x.ToString() ?? "?").ToList();

    public void InterruptQueueWithCombat()
    {
        if (!CanStartNextTask())
        {
            Stop("Interruption blocked");
            return;
        }

        _logger.LogWarning("Interrupted, attempting to resolve (if in combat)");
        List<ITask> tasks = [];
        bool inCombat = _condition[ConditionFlag.InCombat];
        if (inCombat)
        {
            if (_condition[ConditionFlag.Mounted])
                tasks.Add(new MountStep.UnmountTask());

            tasks.Add(Combat.Factory.CreateTask(elementId: null, -1, isLastStep: false, EEnemySpawnType.QuestInterruption, [], [], [], combatItemUse: null));
        }
        tasks.Add(new WaitAtEnd.WaitDelay());
        // Damage can arrive before InCombat is set.
        if (!inCombat)
            tasks.Add(new Combat.Recheck());
        if (!_taskQueue.InterruptWith(tasks))
        {
            Stop("Task cancellation failed");
            return;
        }

        LogTasksAfterInterruption();
    }

    private void InterruptWithoutCombat()
    {
        // Unrelated toasts must not replay completed interactions.
        if (_taskQueue.AllTasksComplete)
            return;

        if (_taskQueue.CurrentTaskExecutor is QuestBattle.WaitForExitExecutor
            or Duty.StartAutoDutyExecutor)
            return;

        // A redo would cancel the route while MappingTheRealm retries the teleport itself.
        if (_taskQueue.CurrentTaskExecutor is Steps.Movement.Travel.Executor)
            return;

        if (!CanStartNextTask())
        {
            Stop("Interruption blocked");
            return;
        }

        _logger.LogWarning("Interrupted, attempting to redo previous tasks (not in combat)");

        if (!_taskQueue.InterruptWith([new WaitAtEnd.WaitDelay()]))
        {
            Stop("Task cancellation failed");
            return;
        }
        LogTasksAfterInterruption();
    }

    private void LogTasksAfterInterruption()
    {
        _logger.LogInformation("Remaining tasks after interruption:");
        foreach (ITask task in _taskQueue.RemainingTasks)
            _logger.LogInformation("- {TaskName}", task);
    }

    public void OnErrorToast(ref SeString message, ref bool isHandled)
    {
        if (_taskQueue.CurrentTaskExecutor is IToastAware toastAware)
        {
            if (toastAware.OnErrorToast(message))
                isHandled = true;
        }

        if (!isHandled)
        {
            if (_toastClassifier.IsActionCancellation(message.TextValue) &&
                !_condition[ConditionFlag.InFlight] &&
                _taskQueue.CurrentTaskExecutor?.ShouldInterruptOnDamage() == true)
            {
                InterruptQueueWithCombat();
            }
            else if (_toastClassifier.IsBlockedOrCancelled(message.TextValue))
            {
                InterruptWithoutCombat();
            }
        }
    }

    protected virtual void HandleInterruption(object? sender, EventArgs e)
    {
        if (!_condition[ConditionFlag.InFlight] &&
            _taskQueue.CurrentTaskExecutor?.ShouldInterruptOnDamage() == true)
            InterruptQueueWithCombat();
    }
}
