using System.Reflection;
using Dalamud.Plugin.Ipc.Exceptions;

namespace Questionable.External;

internal abstract class Ipc
{
    public abstract string InternalName { get; }
    public abstract bool IsReady();
    public bool IsLoaded() => IsPluginLoaded(InternalName);

    internal static bool IsPluginLoaded(string pluginName) =>
        Svc.PluginInterface.InstalledPlugins.Any(p => string.Equals(p.InternalName, pluginName, StringComparison.Ordinal) && p.IsLoaded);

    internal static void DisposeAll(EzIPCDisposalToken[] tokens)
    {
        foreach (EzIPCDisposalToken token in tokens)
        {
            try
            {
                token.Dispose();
            }
            catch (Exception ex)
            {
                Svc.Log.Error($"Error while unregistering IPC: {ex}");
            }
        }
    }
}

internal static class IpcInvoke
{
    public static T SafeFunc<T>(Func<T> func, T fallback)
    {
        try
        {
            return func();
        }
        catch (Exception e) when (IsSafeFailure(e))
        {
            return fallback;
        }
    }

    public static T SafeFunc<T>(Func<T> func, T fallback, ILogger logger, string message)
    {
        try
        {
            return func();
        }
        catch (IpcNotReadyError)
        {
            return fallback;
        }
        catch (Exception e) when (IsSafeFailure(e))
        {
            logger.LogWarning(e, "{Message}", message);
            return fallback;
        }
    }

    public static void SafeAction(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e) when (IsSafeFailure(e))
        {
        }
    }

    public static void SafeAction(Action action, ILogger logger, string message)
    {
        try
        {
            action();
        }
        catch (IpcNotReadyError)
        {
        }
        catch (Exception e) when (IsSafeFailure(e))
        {
            logger.LogWarning(e, "{Message}", message);
        }
    }

    public static void TryOnFrameworkThread(IFramework framework, Action action, ILogger? logger = null)
    {
        try
        {
            if (framework.IsInFrameworkUpdateThread)
            {
                action();
                return;
            }

            if (framework.IsFrameworkUnloading)
                return;

            framework.RunOnFrameworkThread(action).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            logger?.LogDebug(e, "Game-thread call failed");
        }
    }

    // While the game closes the framework runs nothing anymore, which left the hook behind.
    public static void DisposeHook(IFramework framework, IDisposable? hook, ILogger logger)
    {
        if (framework.IsFrameworkUnloading)
            hook?.Dispose();
        else
            TryOnFrameworkThread(framework, () => hook?.Dispose(), logger);
    }

    // Subscriber exceptions come back as TargetInvocationException, not IpcError.
    internal static bool IsSafeFailure(Exception e) =>
        e is IpcError or TargetInvocationException;

    // EzIPC can't ask whether an endpoint exists.
    internal static bool IsMissing(Exception e) => e is IpcNotReadyError || e.InnerException is IpcNotReadyError;
}

internal enum ExternalOperationStatus
{
    Unknown = 0,
    Running = 1,
    CancelRequested = 2,
    Succeeded = 3,
    Failed = 4,
    Cancelled = 5,
}
