namespace Questionable.External;

[RegisterSingleton]
internal sealed class MappingTheRealmIpc : Ipc, IDisposable
{
    private readonly ILogger<MappingTheRealmIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("ApiVersion")] private readonly Func<int> _apiVersion = null!;
    [EzIPC("IsReady")] private readonly Func<bool> _isReady = null!;
    [EzIPC("GetMeshStatus")] private readonly Func<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> _getMeshStatus = null!;
    [EzIPC("GetJumpsEnabled")] private readonly Func<bool> _getJumpsEnabled = null!;
    [EzIPC("IsMoving")] private readonly Func<bool> _isMoving = null!;
    [EzIPC("IsPathfinding")] private readonly Func<bool> _isPathfinding = null!;
    [EzIPC("IsPathing")] private readonly Func<bool> _isPathing = null!;
    [EzIPC("IsPathingForCaller")] private readonly Func<bool> _isPathingForCaller = null!;
    [EzIPC("PathToTerritory")] private readonly Func<uint, MovementOptions?, Task> _pathToTerritory = null!;
    [EzIPC("PathTo")] private readonly Func<uint, Vector3, MovementOptions?, Task> _pathTo = null!;
    [EzIPC("PathToArea")] private readonly Func<uint, Vector3, float, bool, MovementOptions?, Task> _pathToArea = null!;
    [EzIPC("PathToInteractable")] private readonly Func<uint, Vector3, uint, float, MovementOptions?, Task> _pathToInteractable = null!;
    [EzIPC("PathToInteractableById")] private readonly Func<uint, uint, float, MovementOptions?, Task> _pathToInteractableById = null!;
    [EzIPC("PathToNearestInteractable")] private readonly Func<uint[], MovementOptions?, Task> _pathToNearestInteractable = null!;
    [EzIPC("BuildJumps")] private readonly Func<Task> _buildJumps = null!;
    [EzIPC("BuildZone")] private readonly Func<uint, Task<bool>> _buildZone = null!;
    [EzIPC("GetPathDistance")] private readonly Func<Vector3, Vector3, bool, CancellationToken, Task<float?>> _getPathDistance = null!;
    [EzIPC("CanFly")] private readonly Func<bool> _canFly = null!;
    [EzIPC("CalculatePath")] private readonly Func<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>> _calculatePath = null!;
    [EzIPC("CanReach")] private readonly Func<uint, Vector3, CancellationToken, MovementOptions?, Task<bool>> _canReach = null!;
    [EzIPC("GetFloor")] private readonly Func<Vector3, bool, float, Vector3?> _getFloor = null!;
    [EzIPC("TravelToVesperBay")] private readonly Func<MovementOptions?, Task> _travelToVesperBay = null!;
    [EzIPC("FollowObject")] private readonly Func<ulong, float, float, bool, MovementOptions?, Task> _followObject = null!;
    [EzIPC("GetObjectLocations")] private readonly Func<uint, CancellationToken, Task<(uint TerritoryId, Vector3 Position)[]>> _getObjectLocations = null!;
    [EzIPC("GetLastRouteFailure")] private readonly Func<(string Code, string Message, string Report)> _getLastRouteFailure = null!;
    [EzIPC("GetNavigationStatus")] private readonly Func<string> _getNavigationStatus = null!;
    [EzIPC("GetTravelSettings")] private readonly Func<string> _getTravelSettings = null!;
    [EzIPC("Stop")] private readonly Action _stop = null!;
    [EzIPC("StopAsync")] private readonly Func<Task> _stopAsync = null!;
    [EzIPC("GetUnlocks")] private readonly Func<uint, (byte Kind, uint DataId, uint UnlockId, Vector3 Position, bool Unlocked, bool Available)[]> _getUnlocks = null!;

    internal const uint OwnMount = 0;
    internal const uint RouletteMount = uint.MaxValue;
    internal const string UnknownLocation = "UnknownLocation";
    internal const string TargetNotLoaded = "TargetNotLoaded";
    internal const string RouteBroke = "Failed";
    internal const string NoRoute = "NoRoute";
    private const string CodeKey = "MappingTheRealm.Code";

    private readonly Configuration _configuration;
    private readonly HashSet<uint> _builtZones = [];
    private CancellationTokenSource _beside = new();

    public MappingTheRealmIpc(ILogger<MappingTheRealmIpc> logger, Configuration configuration)
    {
        _logger = logger;
        _configuration = configuration;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "MappingTheRealm";
    // MappingTheRealm's own answer is false in loading screens; only builds that replace vnavmesh answer at all.
    public override bool IsReady() => GetReady() != null;
    public bool IsOutdated() => IsTooOld(GetApiVersion(), GetReady());

    internal static bool IsTooOld(int? apiVersion, bool? ready) => apiVersion != null && ready == null;

    private int? GetApiVersion() => IpcInvoke.SafeFunc<int?>(() => _apiVersion(), null);
    private bool? GetReady() => IpcInvoke.SafeFunc<bool?>(() => _isReady(), null);

    public string LastCall { get; private set; } = "";

    public bool? GetPathing() => IpcInvoke.SafeFunc<bool?>(() => _isPathing(), null);
    public bool? GetMoving() => IpcInvoke.SafeFunc<bool?>(() => _isMoving(), null);
    public bool WaitsForOthers() => GetPathing() == true && !IsOwnRouteRunning();
    public string? GetStatus() => IpcInvoke.SafeFunc<string?>(() => _getNavigationStatus(), null);
    public string? RouteText() => WaitsForOthers() ? WaitingText : StatusText(GetStatus());
    public static string WaitingText => _L("Waiting for another MappingTheRealm route to finish");

    internal static string? StatusText(string? status) => status switch
    {
        "Walking" or "Move" => _L("Walking"),
        "Flying" => _L("Flying"),
        "Pathfinding" or "Planning" => _L("Finding a route"),
        "WaitingForMesh" => _L("Waiting for the zone map"),
        "Teleporting" => _L("Teleporting"),
        "WaitingForTerritory" => _L("Changing zones"),
        "UseAethernet" => _L("Using the aethernet"),
        "UseChocoboPorter" => _L("Taking a chocobo porter"),
        "UseWarp" or "UsePortal" or "UseMoonTravel" or "UseEventPathMove" => _L("Taking a shortcut"),
        _ => null,
    };

    public bool IsOwnRouteRunning() => IpcInvoke.SafeFunc(() => _isPathingForCaller(), false);
    public bool? GetPathfinding() => IpcInvoke.SafeFunc<bool?>(() => _isPathfinding(), null);

    public bool IsMeshBuilding() => GetMeshBuild() is { GroundReady: false };
    public bool IsBusy() => GetPathing() == true || GetPathfinding() == true || GetMoving() == true || IsMeshBuilding();

    // Progress is 0 to 1, or -1 while MappingTheRealm doesn't know it yet.
    public (bool GroundReady, float Progress)? GetMeshBuild() => IpcInvoke.SafeFunc<(bool, float)?>(
        () => _getMeshStatus() is { IsBuilding: true } status ? (status.GroundReady, status.Progress) : null, null);

    public bool AreJumpsOff() => IpcInvoke.SafeFunc(() => !_getJumpsEnabled(), false);
    public bool LacksJumps() => IpcInvoke.SafeFunc(() => _getJumpsEnabled() && !_getMeshStatus().JumpsReady, false);

    public Task BuildJumps()
    {
        _logger.LogInformation("Asking MappingTheRealm to build this zone's jumps");
        return Track(() => _buildJumps());
    }

    // MappingTheRealm loads the zone's whole map again for every request.
    public void BuildZone(uint territoryId)
    {
        if (!_builtZones.Add(territoryId))
            return;

        _logger.LogInformation("Asking MappingTheRealm to build T{TerritoryId} before getting there", territoryId);
        _ = Track(() => _buildZone(territoryId)).Exception;
    }

    // Null when there is no way there on foot.
    public Task<float?> GetWalk(Vector3 from, Vector3 to) =>
        IpcInvoke.SafeFunc(() => _getPathDistance(from, to, false, CancellationToken.None), Task.FromResult<float?>(null));

    public Task Follow(ulong objectId, float min, float max)
    {
        LastCall = "FollowObject";
        return Track(() => _followObject(objectId, min, max, false, Queued(new() { UseJumps = false })));
    }

    public Task Approach(ulong objectId, float distance)
    {
        LastCall = "FollowObject";
        return Track(() => _followObject(objectId, distance * 0.9f, distance, true, Queued(null)));
    }

    public Task TravelToVesperBay()
    {
        LastCall = "TravelToVesperBay";
        return Track(() => _travelToVesperBay(Queued(null)));
    }

    // Above 0 is yalms to the loaded object; 0 is the game's interaction range.
    // A society's quest mount must not be swapped for the travel mount.
    public Task Travel(uint territoryId, Vector3? position, uint? dataId, float range = 0, MovementOptions? options = null,
        bool keepMount = false)
    {
        options = Options(options, keepMount);
        (LastCall, Func<Task> start) = ((string, Func<Task>))((position, dataId) switch
        {
            ({ } at, { } id) => ("PathToInteractable", () => _pathToInteractable(territoryId, at, id, range, options)),
            ({ } at, _) => ("PathTo", () => _pathTo(territoryId, at, options)),
            (_, { } id) => ("PathToInteractableById", () => _pathToInteractableById(territoryId, id, range, options)),
            _ => ("PathToTerritory", () => _pathToTerritory(territoryId, options)),
        });
        _logger.LogDebug("Asking MappingTheRealm ({Call}) for a route to T{TerritoryId}, position {Position}, object {DataId}, range {Range}{Options}",
            LastCall, territoryId, position?.ToString("G5", CultureInfo.InvariantCulture) ?? "-", dataId?.ToString(CultureInfo.InvariantCulture) ?? "-", range,
            $", {options}");
        return Track(start);
    }

    public Task TravelNear(uint territoryId, Vector3 center, float radius, bool withHeight, MovementOptions? options = null,
        bool keepMount = false)
    {
        _logger.LogDebug("Asking MappingTheRealm for ground within {Radius} of {Center} in T{TerritoryId}", radius,
            center.ToString("G5", CultureInfo.InvariantCulture), territoryId);
        options = Options(options, keepMount);
        LastCall = "PathToArea";
        return Track(() => _pathToArea(territoryId, center, radius, withHeight, options));
    }

    public Task TravelBeside(uint territoryId, Vector3 npc, uint dataId, Func<IEnumerable<Vector3>> look, MovementOptions? options,
        bool keepMount = false)
    {
        _beside = new();
        CancellationToken token = _beside.Token;
        _logger.LogDebug("Asking MappingTheRealm for a spot near {Npc} in T{TerritoryId}", npc.ToString("G5", CultureInfo.InvariantCulture), territoryId);
        MovementOptions route = Options(options, keepMount);
        LastCall = "PathToInteractable";
        return Track(() => Svc.Framework.Run(() => StandingSpot.Walk(
            () => Track(() => _pathToInteractable(territoryId, npc, dataId, 0, route)),
            // There is no floor to stand on in the water (2985).
            () => InWater() ? [] : look(),
            spot => WalkTo(spot, route, token),
            spot =>
            {
                LastCall = "PathToArea";
                return _pathToArea(territoryId, spot, StandingSpot.Reach, true, route with { StayInZone = true, LandAndDismount = true });
            }, token), token));
    }

    private static bool InWater() => Svc.Condition[ConditionFlag.Swimming] || Svc.Condition[ConditionFlag.Diving];

    // CanReach says yes to every spot in the zone, also to floor that is cut off.
    private async Task<float?> WalkTo(Vector3 spot, MovementOptions route, CancellationToken token)
    {
        if (Svc.Objects[0]?.Position is not { } here)
            return null;
        bool flies = route is { UseMount: not false, UseFlight: not false } && _canFly();
        float? walk = LengthTo(here, await _calculatePath(here, spot, false, token).ConfigureAwait(true), spot);
        float? flight = flies ? LengthTo(here, await _calculatePath(here, spot, true, token).ConfigureAwait(true), spot) : null;
        return walk is { } onFoot && flight is { } inAir ? MathF.Min(onFoot, inAir) : walk ?? flight;
    }

    internal static float? LengthTo(Vector3 here, Vector3[] path, Vector3 spot) =>
        path.Length > 0 && Vector3.Distance(path[^1], spot) <= StandingSpot.Reach
            ? path.Prepend(here).Zip(path, Vector3.Distance).Sum()
            : null;

    public Vector3? GetFloor(Vector3 point) => IpcInvoke.SafeFunc<Vector3?>(() => _getFloor(point, false, StandingSpot.FloorSearch), null);

    public Task TravelToNearest(uint[] dataIds)
    {
        _logger.LogDebug("Asking MappingTheRealm for a route to the nearest of {Count} targets", dataIds.Length);
        MovementOptions options = Options(null);
        LastCall = "PathToNearestInteractable";
        return Track(() => _pathToNearestInteractable(dataIds, options));
    }

    private MovementOptions Options(MovementOptions? options, bool keepMount = false) =>
        Queued(WithoutFlight(keepMount ? options : WithMount(options, _configuration.General.TravelMount), _configuration.Advanced.NeverFly));

    internal static MovementOptions Queued(MovementOptions? options) =>
        (options ?? new()) with { ReplaceOwnRoute = true, QueueIfBusy = true };

    internal static MovementOptions? WithoutFlight(MovementOptions? options, bool neverFly) =>
        neverFly ? (options ?? new()) with { UseFlight = false } : options;

    internal static MovementOptions? WithMount(MovementOptions? options, uint mount) => mount switch
    {
        OwnMount => (options ?? new()) with { UseMountRoulette = null, MountId = null },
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
        _canReach(territoryId, position, token, new());

    public (byte Kind, uint DataId, uint UnlockId, Vector3 Position, bool Unlocked, bool Available)[] GetUnlocks(uint territoryId) =>
        IpcInvoke.SafeFunc(() => _getUnlocks(territoryId), []);

    public Task<(uint TerritoryId, Vector3 Position)[]> GetLocations(uint dataId) =>
        IpcInvoke.SafeFunc(() => _getObjectLocations(dataId, CancellationToken.None), Task.FromResult<(uint, Vector3)[]>([]));

    public (string Code, string Message, string Report) GetLastFailure() => IpcInvoke.SafeFunc(() => _getLastRouteFailure(), ("", "", ""));

    public string? GetTravelSettings() => IpcInvoke.SafeFunc<string?>(() => _getTravelSettings(), null);

    internal static string? FailureCode(Exception? failure) => failure?.GetBaseException().Data[CodeKey] as string;

    public Task StopAsync()
    {
        Stop();
        return Track(() => _stopAsync());
    }

    public void Stop()
    {
        _beside.Cancel();
        IpcInvoke.SafeAction(() => _stop(), _logger, "Could not stop MappingTheRealm");
    }

    public void Dispose()
    {
        _beside.Cancel();
        _beside.Dispose();
        DisposeAll(_disposalTokens);
    }

    internal sealed record MovementOptions
    {
        public bool? ReplaceOwnRoute { get; init; }
        public bool? QueueIfBusy { get; init; }
        public float? MaxGroundSnapDistance { get; init; }
        public bool? StayInZone { get; init; }
        public bool? LandAndDismount { get; init; }
        // MappingTheRealm's own defaults, or a player who changed one there gets no route.
        public bool? PreferCheapest { get; init; } = false;
        public bool? PreferFastest { get; init; } = false;
        public int? MinimumPaidTravelSavingsSeconds { get; init; } = 0;
        public bool? UseMount { get; init; } = true;
        public bool? UseMountRoulette { get; init; } = true;
        public uint? MountId { get; init; } = 1;
        public bool? UseFlight { get; init; } = true;
        public bool? UseJumps { get; init; } = true;
        public bool? UseSprint { get; init; } = true;
        public uint? MinMountDistance { get; init; } = 0;
        public uint? MinRunDistance { get; init; } = 30;
        public bool? UseAetherytes { get; init; } = true;
        public bool? UseAethernet { get; init; } = true;
        public bool? UseWarps { get; init; } = true;
        public bool? UseChocoboPorter { get; init; } = true;
        public bool? UseConnectionCheck { get; init; } = true;
        public int? MinimumGilReserve { get; init; } = 0;
        public uint[]? ExcludedAetheryteIds { get; init; } = [];
    }
}
