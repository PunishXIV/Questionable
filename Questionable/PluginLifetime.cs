namespace Questionable;

internal sealed class PluginLifetime : IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly TaskCompletionSource _initialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _disposal;
    private IAsyncDisposable? _services;
    private Func<ValueTask>? _stopEventSources;
    private Action? _releaseGlobals;
    private Action<Exception>? _logCleanupError;
    private bool _initializationStarted;
    private bool _disposed;

    internal async Task InitializeAsync(Func<Task> initialize, Func<ValueTask> stopEventSources,
        Action releaseGlobals, Action<Exception> logCleanupError, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed || _disposal != null, this);
            if (_initializationStarted)
                throw new InvalidOperationException("Plugin initialization has already started.");

            _initializationStarted = true;
            _stopEventSources = stopEventSources;
            _releaseGlobals = releaseGlobals;
            _logCleanupError = logCleanupError;
        }

        try
        {
            await initialize().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            await DisposeCoreAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _initialized.SetResult();
        }
    }

    internal void SetServices(IAsyncDisposable services)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_services != null)
            throw new InvalidOperationException("Plugin services are already set.");
        _services = services;
    }

    public ValueTask DisposeAsync()
    {
        lock (_lock)
            return new(_disposal ??= DisposeOnceAsync(_initializationStarted));
    }

    private async Task DisposeOnceAsync(bool initializationStarted)
    {
        if (initializationStarted)
            await _initialized.Task.ConfigureAwait(false);
        await DisposeCoreAsync().ConfigureAwait(false);
    }

    private async ValueTask DisposeCoreAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        try
        {
            if (_stopEventSources != null)
                await _stopEventSources().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            ReportCleanupError(e);
        }

        try
        {
            if (Interlocked.Exchange(ref _services, null) is { } services)
                await services.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            ReportCleanupError(e);
        }
        finally
        {
            try
            {
                _releaseGlobals?.Invoke();
            }
            catch (Exception e)
            {
                ReportCleanupError(e);
            }
        }
    }

    private void ReportCleanupError(Exception exception)
    {
        try
        {
            _logCleanupError?.Invoke(exception);
        }
        catch
        {
            // A logging failure must not skip the remaining cleanup.
        }
    }
}
