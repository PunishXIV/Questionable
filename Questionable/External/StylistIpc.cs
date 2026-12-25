namespace Questionable.External;

[RegisterSingleton]
internal sealed class StylistIpc : Ipc, IDisposable
{
    private const string PluginName = "Stylist";

    public override string InternalName => PluginName;
    public override bool IsReady() => IpcInvoke.SafeFunc(() => IsLoaded() && !_isBusy(), fallback: false);
    private readonly ILogger<StylistIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("IsBusy")] private readonly Func<bool> _isBusy = null!;
    // moveItemsFromInventory, shouldEquip
    [EzIPC("UpdateCurrentGearsetEx")] private readonly Action<bool?, bool?> _updateGearset = null!;

    public StylistIpc(ILogger<StylistIpc> logger)
    {
        _logger = logger;
        _disposalTokens = EzIPC.Init(this, PluginName, SafeWrapper.None);
    }

    private bool _loggedIpcError;

    public static bool IsInstalled => IsPluginLoaded(PluginName);

    public bool WarnedMissing { get; set; }

    public bool? IsBusy => IsInstalled ? IpcInvoke.SafeFunc<bool?>(() => _isBusy(), fallback: null) : null;

    // Without equip, Stylist leaves a quest item on when the saved set needs no update (1122).
    public bool UpdateGearset(bool equip)
    {
        try
        {
            _updateGearset(true, equip ? true : null);
            return true;
        }
        catch (Exception e) when (IpcInvoke.IsSafeFailure(e))
        {
            if (!_loggedIpcError)
            {
                _loggedIpcError = true;
                _logger.LogWarning(e, "Could not query stylist to update gearset, probably not installed");
            }

            return false;
        }
    }

    public void Dispose() => DisposeAll(_disposalTokens);
}
