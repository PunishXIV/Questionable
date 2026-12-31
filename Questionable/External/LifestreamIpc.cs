namespace Questionable.External;

[RegisterSingleton]
internal sealed class LifestreamIpc : Ipc, IDisposable
{
    private readonly ILogger<LifestreamIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("IsBusy")] private readonly Func<bool> _isBusy = null!;
    [EzIPC("CanAutoLogin")] private readonly Func<bool> _canAutoLogin = null!;
    [EzIPC("ChangeCharacter")] private readonly Func<string, string, ErrorCode> _changeCharacter = null!;
    [EzIPC("ChangeWorldById")] private readonly Func<uint, bool> _changeWorld = null!;
    [EzIPC("EnqueueInnShortcut")] private readonly Action<int?> _innShortcut = null!;
    [EzIPC("EnqueuePropertyShortcut")] private readonly Action<EPropertyType, EHouseEnterMode?> _propertyShortcut = null!;
    [EzIPC("HasApartment")] private readonly Func<bool?> _hasApartment = null!;
    [EzIPC("HasPrivateHouse")] private readonly Func<bool?> _hasPrivateHouse = null!;
    [EzIPC("HasFreeCompanyHouse")] private readonly Func<bool?> _hasFreeCompanyHouse = null!;

    // Lifestream's PropertyType and HouseEnterMode, only for the calls' signatures.
    internal enum EPropertyType
    {
        Auto,
        Home,
        FC,
        Apartment,
        Inn,
    }

    internal enum EHouseEnterMode
    {
        None,
        WalkToDoor,
        EnterHouse,
    }

    public LifestreamIpc(ILogger<LifestreamIpc> logger)
    {
        _logger = logger;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "Lifestream";
    public override bool IsReady() => IpcInvoke.SafeFunc(() => IsLoaded() && !_isBusy(), fallback: false);

    public bool IsBusy => IpcInvoke.SafeFunc(() => _isBusy(), fallback: false);

    public bool IsAtTitleScreen => IpcInvoke.SafeFunc(() => _canAutoLogin(), fallback: false);

    // Lifestream is done as soon as the login queue shows.
    public bool IsLoggingIn(IClientState clientState) => IsBusy || (!clientState.IsLoggedIn && !IsAtTitleScreen);

    public void GoHome()
    {
        bool started = IpcInvoke.SafeFunc(() => _changeWorld(Svc.PlayerState.HomeWorld.RowId), false, _logger,
            "Unable to ask Lifestream for the home world");
        _logger.LogInformation("Asked Lifestream to go to the home world: {Started}", started);
    }

    public bool GoInside(EPropertyType type)
    {
        _logger.LogInformation("Asking Lifestream to go to {Type}", type);
        return IpcInvoke.SafeFunc(() =>
        {
            if (type == EPropertyType.Inn)
                _innShortcut(null);
            else
                _propertyShortcut(type, EHouseEnterMode.EnterHouse);
            return true;
        }, false, _logger, "Unable to ask Lifestream for the trip");
    }

    public bool? HasProperty(EPropertyType type) => IpcInvoke.SafeFunc<bool?>(() => type switch
    {
        EPropertyType.Apartment => _hasApartment(),
        EPropertyType.Home => _hasPrivateHouse(),
        EPropertyType.FC => _hasFreeCompanyHouse(),
        _ => true,
    }, fallback: null);

    // AutoRetainer's own relog call only works at the title screen.
    public bool ChangeCharacter(string name, string world)
    {
        ErrorCode result = IpcInvoke.SafeFunc(() => _changeCharacter(name, world), ErrorCode.Plugin_is_busy, _logger,
            "Unable to ask Lifestream to change character");
        _logger.LogInformation("Asked Lifestream to change to {Name}@{World}: {Result}", name, world, result);
        return result == ErrorCode.Success;
    }

    public void Dispose() => DisposeAll(_disposalTokens);
}
