using Dalamud.Plugin.Ipc.Exceptions;
using Questionable.Controller.Steps.Shared;

namespace Questionable.External;

[RegisterSingleton]
internal sealed class ArtisanIpc : Ipc, IDisposable
{
    private readonly ILogger<ArtisanIpc> _logger;
    private readonly CraftingState _operation;
    private readonly ICondition _condition;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("CraftItem")] private readonly Action<ushort, int> _craftItem = null!;
    [EzIPC("GetLists")] private readonly Func<Dictionary<int, string>> _getLists = null!;
    [EzIPC("GetStopRequest")] private readonly Func<bool> _getStopRequest = null!;
    [EzIPC("SetStopRequest")] private readonly Action<bool> _setStopRequest = null!;
    [EzIPC("IsListPaused")] private readonly Func<bool> _isListPaused = null!;
    [EzIPC("IsListRunning")] private readonly Func<bool> _isListRunning = null!;
    [EzIPC("GetEnduranceStatus")] private readonly Func<bool> _getEnduranceStatus = null!;
    [EzIPC("StartListByIdSkipOwned")] private readonly Action<int> _startListByIdSkipOwned = null!;
    [EzIPC("IsBusy")] private readonly Func<bool> _isBusy = null!;
    [EzIPC("GetRetainerItemCount")] private readonly Func<uint, int> _getRetainerItemCount = null!;
    [EzIPC("RestockFromRetainers")] private readonly Action<(uint ItemId, int Amount)[]> _restockFromRetainers = null!;

    public ArtisanIpc(ILogger<ArtisanIpc> logger, CraftingState operation, ICondition condition)
    {
        _logger = logger;
        _operation = operation;
        _condition = condition;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    // Artisan's "pause when Duty Finder is ready" only clears its stop when you leave a duty, so a declined or expired pop leaves it set.
    internal static bool IsLeftoverStop(bool inDutyOrQueue, bool artisanWorking) => !inDutyOrQueue && !artisanWorking;

    public bool TryClearLeftoverStop()
    {
        bool inDutyOrQueue = _condition[ConditionFlag.InDutyQueue] || _condition[ConditionFlag.WaitingForDutyFinder] ||
                             _condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56];
        try
        {
            if (!_getStopRequest() ||
                !IsLeftoverStop(inDutyOrQueue, _isListPaused() || _isListRunning() || _getEnduranceStatus()))
                return false;

            _logger.LogInformation("Clearing Artisan's leftover stop request (no duty or queue, no list or Endurance running)");
            _setStopRequest(false);
            return true;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to clear Artisan's stop request");
            return false;
        }
    }

    public override string InternalName => "Artisan";
    public override bool IsReady() => !_operation.HasOperation && GetStatus() == ArtisanStatus.Idle;

    public ArtisanStartResult CraftItem(ushort recipeId, int crafts)
    {
        if (recipeId == 0 || crafts <= 0)
            return ArtisanStartResult.Failed;

        ArtisanStartResult? rejection = CheckReady();
        if (rejection.HasValue)
            return rejection.Value;

        Guid? operationId = null;
        try
        {
            _logger.LogInformation("Submitting {Crafts} crafts with recipe {RecipeId} to Artisan", crafts,
                recipeId);
            operationId = _operation.BeginRequest();
            _craftItem(recipeId, crafts);
            return ArtisanStartResult.Sent;
        }
        catch (IpcError e)
        {
            if (operationId.HasValue)
                _operation.MarkUncertain(operationId.Value);
            _logger.LogError(e, "Unable to craft items");
            return ArtisanStartResult.Unavailable;
        }
        catch (Exception e)
        {
            if (operationId.HasValue)
                _operation.MarkUncertain(operationId.Value);
            _logger.LogError(e, "Artisan recipe submission failed; it may have queued work, do not retry automatically");
            return ArtisanStartResult.Failed;
        }
    }

    public ArtisanStartResult CraftList(int listId)
    {
        ArtisanStartResult? rejection = CheckReady();
        if (rejection.HasValue)
            return rejection.Value;

        Guid? operationId = null;
        try
        {
            if (!_getLists().ContainsKey(listId))
                return ArtisanStartResult.MissingList;

            rejection = CheckReady();
            if (rejection.HasValue)
                return rejection.Value;

            _logger.LogInformation("Submitting list {ListId} to Artisan", listId);
            operationId = _operation.BeginRequest();
            _startListByIdSkipOwned(listId);
            return ArtisanStartResult.Sent;
        }
        catch (IpcError e)
        {
            if (operationId.HasValue)
                _operation.MarkUncertain(operationId.Value);
            _logger.LogError(e, "Unable to submit Artisan list");
            return ArtisanStartResult.Unavailable;
        }
        catch (Exception e)
        {
            if (operationId.HasValue)
                _operation.MarkUncertain(operationId.Value);
            _logger.LogError(e, "Artisan list submission failed; it may have queued work, do not fall back");
            return ArtisanStartResult.Failed;
        }
    }

    public bool HasList(int listId)
    {
        try
        {
            return _getLists().ContainsKey(listId);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to read Artisan's lists");
            return false;
        }
    }

    public int RetainerItemCount(uint itemId)
    {
        try
        {
            return _getRetainerItemCount(itemId);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to read Artisan's retainer stock");
            return 0;
        }
    }

    public bool Restock((uint ItemId, int Amount)[] items)
    {
        try
        {
            _logger.LogInformation("Asking Artisan to take {Items} from the retainers",
                string.Join(", ", items.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Amount}x {x.ItemId}"))));
            _restockFromRetainers(items);
            return true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unable to ask Artisan to restock from the retainers");
            return false;
        }
    }

    private ArtisanStartResult? CheckReady() => _operation.HasOperation ? ArtisanStartResult.Busy : GetStatus() switch
    {
        ArtisanStatus.Idle => null,
        ArtisanStatus.Unavailable => ArtisanStartResult.Unavailable,
        _ => ArtisanStartResult.Busy,
    };

    public ArtisanStatus GetStatus()
    {
        try
        {
            // Never clear another caller's stop request or resume its paused list.
            if (_getStopRequest())
                return ArtisanStatus.Stopped;
            if (_isListPaused())
                return ArtisanStatus.Paused;
            if (_isListRunning() || _getEnduranceStatus())
                return ArtisanStatus.Busy;
            return _isBusy() ? ArtisanStatus.Queued : ArtisanStatus.Idle;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to check Artisan status");
            return ArtisanStatus.Unavailable;
        }
    }

    public void Dispose() => DisposeAll(_disposalTokens);
}

internal enum ArtisanStartResult
{
    // Artisan's IPC returns nothing, so Sent doesn't mean it ran.
    Sent,
    MissingList,
    Busy,
    Unavailable,
    Failed,
}

internal enum ArtisanStatus
{
    Unavailable,
    Idle,
    Queued,
    Busy,
    Paused,
    // Artisan sets this itself at a Duty Finder pop (quest battles too) and only clears it after the duty if its resume option is on.
    Stopped,
}

[RegisterSingleton<IOperationProvider, ArtisanProvider>(Duplicate = DuplicateStrategy.Append)]
internal sealed class ArtisanProvider(
    ArtisanIpc artisanIpc,
    CraftingState operation,
    ICondition condition,
    ILogger<ArtisanProvider> logger) : IOperationProvider
{
    private readonly Stopwatch _statusPoll = new();

    public int Order => 100;
    public string Name => "Artisan";
    public bool HasOperation => operation.HasOperation;
    public string? BlockReason => operation.BlockReason;
    public bool MovesCharacter => false;
    public bool CanUpdateWhileOccupied => condition[ConditionFlag.Crafting];
    public bool HandlesLeadInTravel => false;

    public bool HandlesPlayerDeath(ITaskExecutor? executor) => false;
    public bool MayBeMovingCharacter() => false;
    public bool HandlesTravel(QuestStep step) => false;

    public bool HandlesExecutor(ITaskExecutor? executor) => executor is Craft.Executor && operation.HasOperation;

    public bool CanUpdateTask(ITaskExecutor? executor) =>
        !operation.HasOperation || !operation.NeedsConfirmation && executor is Craft.Executor;

    public bool Update(IExternalOperationHost host, IOperationContext context)
    {
        if (!operation.HasOperation)
        {
            _statusPoll.Reset();
            return false;
        }

        if (!_statusPoll.IsRunning || _statusPoll.Elapsed >= TimeSpan.FromMilliseconds(250))
            ObserveStatus();

        if (host.CurrentExecutor is not Craft.Executor)
            operation.Abandon();

        if (!operation.NeedsConfirmation)
            return false;

        if (host.IsActive)
            host.Stop("Artisan needs checking");

        host.Status = operation.BlockReason;
        return true;
    }

    public void Abandon() => operation.Abandon();

    public bool Cancel(IOperationContext context) => true;

    public bool TryConfirmIdle(IExternalOperationHost host, IOperationContext context)
    {
        if (!operation.NeedsConfirmation || host.IsActive)
            return false;

        ObserveStatus();
        if (!operation.TryConfirmIdle())
            return false;

        host.Status = context.BlockReason;
        return true;
    }

    public string? GetStartBlockReason() => null;

    public OperationStatusView? GetStatusView()
    {
        if (!operation.HasOperation)
            return null;

        return new(operation.NeedsConfirmation
                ? operation.BlockReason ?? _L("Check Artisan before restarting.")
                : _L("Crafting with Artisan"),
            operation.NeedsConfirmation
                ? new OperationRecoveryView(_L("I stopped Artisan"), operation.CanConfirmIdle,
                [
                    _L("Finish or cancel all queued work in Artisan and clear any pause or stop request there. Paused work is not idle."),
                    _L("Artisan must remain idle for at least 2 seconds. Confirmation only clears the block; start questing separately."),
                ])
                : null);
    }

    public OperationPill? GetTitleBarPill() =>
        operation.NeedsConfirmation ? new(_L("Check Artisan"), Warning: true, NeedsCheck: true) : null;

    private void ObserveStatus()
    {
        _statusPoll.Restart();
        try
        {
            operation.ObserveStatus(artisanIpc.GetStatus());
        }
        catch (Exception e)
        {
            operation.ObserveStatus(ArtisanStatus.Unavailable);
            logger.LogWarning(e, "Unable to observe retained Artisan operation");
        }
    }
}

[RegisterSingleton]
internal sealed class CraftingState(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private long? _idleSince;
    private long? _lastObservedAt;
    private ArtisanStatus _status;

    public Guid? Id { get; private set; }
    public bool HasOperation => Id.HasValue;
    public bool NeedsConfirmation { get; private set; }

    public string? BlockReason => !HasOperation ? null : NeedsConfirmation
        ? "Artisan may still have crafting work. Finish or stop it in Artisan, then confirm it is stopped."
        : "Artisan is handling a crafting request. Stop Questionable before starting other work.";

    public bool CanConfirmIdle => HasOperation && NeedsConfirmation && IdleSettled;

    private bool IdleSettled => _status == ArtisanStatus.Idle && _idleSince is { } idleSince &&
        _lastObservedAt is { } observedAt &&
        _clock.GetElapsedTime(idleSince) >= TimeSpan.FromSeconds(2) &&
        _clock.GetElapsedTime(observedAt) <= TimeSpan.FromSeconds(1);

    public Guid BeginRequest()
    {
        if (HasOperation)
            throw new TaskException(BlockReason!);

        Id = Guid.NewGuid();
        NeedsConfirmation = false;
        _idleSince = null;
        _lastObservedAt = null;
        _status = ArtisanStatus.Queued;
        return Id.Value;
    }

    public void MarkUncertain(Guid operationId)
    {
        if (Id == operationId)
            Abandon();
    }

    public void Abandon()
    {
        if (!HasOperation)
            return;

        NeedsConfirmation = true;
    }

    public void Abandon(Guid? operationId)
    {
        if (operationId.HasValue && Id == operationId)
            Abandon();
    }

    public void ObserveStatus(ArtisanStatus status)
    {
        if (!HasOperation)
            return;

        long now = _clock.GetTimestamp();
        if (_lastObservedAt is { } previous && _clock.GetElapsedTime(previous, now) > TimeSpan.FromSeconds(1))
            _idleSince = null;

        _status = status;
        _lastObservedAt = now;
        if (status == ArtisanStatus.Idle)
            _idleSince ??= _lastObservedAt;
        else
            _idleSince = null;

        // A later idle response cannot prove that a replacement provider finished our request.
        if (status == ArtisanStatus.Unavailable)
            NeedsConfirmation = true;
    }

    public bool CanContinue(Guid? operationId) => operationId.HasValue && Id == operationId &&
        !NeedsConfirmation;

    public bool TryComplete(Guid? operationId)
    {
        if (!CanContinue(operationId) || !IdleSettled)
            return false;

        Clear();
        return true;
    }

    public bool TryConfirmIdle()
    {
        if (!CanConfirmIdle)
            return false;

        Clear();
        return true;
    }

    private void Clear()
    {
        Id = null;
        NeedsConfirmation = false;
        _idleSince = null;
        _lastObservedAt = null;
    }
}
