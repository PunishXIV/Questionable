namespace Questionable.External;

[RegisterSingleton]
internal sealed class MappingTheRealmIpc : Ipc, IDisposable
{
    private readonly ILogger<MappingTheRealmIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("ApiVersion")] private readonly Func<int> _apiVersion = null!;
    [EzIPC("GetMeshStatus")] private readonly Func<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> _getMeshStatus = null!;
    [EzIPC("MoveTo")] private readonly Func<Vector3, bool, Task> _moveTo = null!;
    [EzIPC("IsPathing")] private readonly Func<bool> _isPathing = null!;
    [EzIPC("PathToTerritory")] private readonly Func<uint, MovementOptions?, Task> _pathToTerritory = null!;
    [EzIPC("PathTo")] private readonly Func<uint, Vector3, MovementOptions?, Task> _pathTo = null!;
    [EzIPC("PathToAllowPartial")] private readonly Func<uint, Vector3, MovementOptions?, Task<(bool ReachedDestination, uint TerritoryId, Vector3 Position)>> _pathToAllowPartial = null!;
    [EzIPC("PathToArea")] private readonly Func<uint, Vector3, float, bool, MovementOptions?, Task> _pathToArea = null!;
    [EzIPC("PathToInteractable")] private readonly Func<uint, Vector3, uint, float, MovementOptions?, Task> _pathToInteractable = null!;
    [EzIPC("PathToInteractableById")] private readonly Func<uint, uint, float, MovementOptions?, Task> _pathToInteractableById = null!;
    [EzIPC("PathToNearestEobj")] private readonly Func<uint[], MovementOptions?, Task> _pathToNearestEobj = null!;
    [EzIPC("CanReach")] private readonly Func<uint, Vector3, CancellationToken, MovementOptions?, Task<bool>> _canReach = null!;
    [EzIPC("Stop")] private readonly Action _stop = null!;

    internal const uint OwnMount = 0;
    internal const uint RouletteMount = uint.MaxValue;
    private const int MinApiVersion = 8;

    private readonly Configuration _configuration;

    public MappingTheRealmIpc(ILogger<MappingTheRealmIpc> logger, Configuration configuration)
    {
        _logger = logger;
        _configuration = configuration;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "MappingTheRealm";
    public override bool IsReady() => ReplacesVnavmesh || GetApiVersion() >= MinApiVersion;
    public bool IsOutdated() => !ReplacesVnavmesh && IsTooOld(GetApiVersion());

    // ApiVersion went from 10 back to 1 with MappingTheRealm 1.2.3.4, so only the new endpoint tells them apart.
    internal static bool ReplacesVnavmesh =>
        Svc.PluginInterface.GetIpcSubscriber<object>("MappingTheRealm.GetMeshStatus").HasFunction;

    internal static bool IsTooOld(int? apiVersion) => apiVersion < MinApiVersion;

    private int? GetApiVersion() => IpcInvoke.SafeFunc<int?>(() => _apiVersion(), null);

    public string LastCall { get; private set; } = "";

    public bool? GetPathing() => IpcInvoke.SafeFunc<bool?>(() => _isPathing(), null);

    public bool IsMeshBuilding() => IpcInvoke.SafeFunc(() => _getMeshStatus() is { IsBuilding: true, GroundReady: false }, false);

    public Task WalkTo(Vector3 destination) => Track(() => _moveTo(destination, false));

    // Above 0 is yalms to the loaded object; 0 is the game's interaction range.
    // A society's quest mount must not be swapped for the travel mount.
    public Task Travel(uint territoryId, Vector3? position, uint? dataId, float range = 0, MovementOptions? options = null,
        bool keepMount = false, bool allowPartial = false)
    {
        options = keepMount ? WithoutFlight(options, _configuration.Advanced.NeverFly) : Options(options);
        (LastCall, Func<Task> start) = ((string, Func<Task>))((position, dataId) switch
        {
            ({ } at, { } id) => ("PathToInteractable", () => _pathToInteractable(territoryId, at, id, range, options)),
            ({ } at, _) when allowPartial => ("PathToAllowPartial", () => _pathToAllowPartial(territoryId, at, options)),
            ({ } at, _) => ("PathTo", () => _pathTo(territoryId, at, options)),
            (_, { } id) => ("PathToInteractableById", () => _pathToInteractableById(territoryId, id, range, options)),
            _ => ("PathToTerritory", () => _pathToTerritory(territoryId, options)),
        });
        _logger.LogDebug("Asking MappingTheRealm ({Call}) for a route to T{TerritoryId}, position {Position}, object {DataId}, range {Range}{Options}",
            LastCall, territoryId, position?.ToString("G5", CultureInfo.InvariantCulture) ?? "-", dataId?.ToString(CultureInfo.InvariantCulture) ?? "-", range,
            options is null ? "" : $", {options}");
        return Track(start);
    }

    public Task TravelNear(uint territoryId, Vector3 center, float radius, bool withHeight)
    {
        _logger.LogDebug("Asking MappingTheRealm for ground within {Radius} of {Center} in T{TerritoryId}", radius,
            center.ToString("G5", CultureInfo.InvariantCulture), territoryId);
        MovementOptions? options = Options(null);
        LastCall = "PathToArea";
        return Track(() => _pathToArea(territoryId, center, radius, withHeight, options));
    }

    public Task TravelToNearest(uint[] objectIds)
    {
        _logger.LogDebug("Asking MappingTheRealm for a route to the nearest of {Objects}", string.Join(", ", objectIds));
        MovementOptions? options = Options(null);
        LastCall = "PathToNearestEobj";
        return Track(() => _pathToNearestEobj(objectIds, options));
    }

    private MovementOptions? Options(MovementOptions? options) =>
        WithoutFlight(WithMount(options, _configuration.General.TravelMount), _configuration.Advanced.NeverFly);

    internal static MovementOptions? WithoutFlight(MovementOptions? options, bool neverFly) =>
        neverFly ? (options ?? new()) with { UseFlight = false } : options;

    internal static MovementOptions? WithMount(MovementOptions? options, uint mount) => mount switch
    {
        OwnMount => options,
        _ when options?.UseMount == false => options,
        RouletteMount => (options ?? new()) with { UseMountRoulette = true },
        _ => (options ?? new()) with { MountId = mount, UseMountRoulette = false },
    };

    private static Task Track(Func<Task> start)
    {
        Task route;
        try
        {
            route = start();
        }
        catch (Exception e)
        {
            return Task.FromException(e);
        }

        // Otherwise a replaced route logs "Unobserved exception in Task".
        route.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
        return route;
    }

    public Task<bool> CanReach(uint territoryId, Vector3 position, CancellationToken token) =>
        _canReach(territoryId, position, token, null);

    public void Stop() => IpcInvoke.SafeAction(() => _stop(), _logger, "Could not stop MappingTheRealm");

    public void Dispose() => DisposeAll(_disposalTokens);

    // From MappingTheRealm's docs/MovementOptions.cs; null leaves MappingTheRealm's own settings.
    internal sealed record MovementOptions
    {
        public bool? UseMount { get; init; }
        public bool? UseMountRoulette { get; init; }
        public uint? MountId { get; init; }
        public bool? UseFlight { get; init; }
        public bool? UseSprint { get; init; }
        public uint? MinMountDistance { get; init; }
        public uint? MinRunDistance { get; init; }
        public bool? UseAetherytes { get; init; }
        public bool? UseAethernet { get; init; }
        public bool? UseWarps { get; init; }
        public bool? UseChocoboPorter { get; init; }
        public bool? UseConnectionCheck { get; init; }
        public int? MinimumGilReserve { get; init; }
        public uint[]? ExcludedAetheryteIds { get; init; }
    }
}
