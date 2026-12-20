using FFXIVClientStructs.FFXIV.Client.Game;
using static Questionable.Controller.Steps.ITaskExecutor;
using Route = System.Threading.Tasks.Task;

namespace Questionable.Controller.Steps.Movement;

internal static class Travel
{
    // Territory 1 marks steps that must not travel.
    internal static bool CanTravel(QuestStep step) => step.TerritoryId != 1;

    internal static bool Follows(QuestStep step) =>
        step is { Mount: false, InteractionType: EInteractionType.WalkTo or EInteractionType.WaitForNpcAtPosition };

    // Mounting between the fights leaves the escorted NPC behind (1190).
    internal static bool Escorts(QuestSequence sequence) =>
        sequence.Steps.Any(x => x.InteractionType == EInteractionType.WaitForNpcAtPosition);

    internal static uint? InteractTarget(QuestStep step) => step.InteractionType switch
    {
        EInteractionType.AttuneAetheryte or EInteractionType.RegisterFreeOrFavoredAetheryte => (uint?)step.Aetheryte,
        EInteractionType.AttuneAethernetShard => (uint?)step.AethernetShard,
        // The NPC walks off and turns untargetable (4885).
        EInteractionType.WalkTo or EInteractionType.Jump or EInteractionType.WaitForNpcAtPosition => null,
        // The fight only spawns inside its area (799).
        EInteractionType.Combat when step.EnemySpawnType == EEnemySpawnType.AutoOnEnterArea => null,
        _ => step.DataId,
    };

    // MappingTheRealm otherwise stops at interaction range (2001481).
    internal static float StopRange(QuestStep step) => step.InteractionType == EInteractionType.Action ? step.StopDistance ?? 3f : 0;

    // A fight can end out of reach, and attuning doesn't move closer on its own (4875).
    internal static bool RedoAfterFight(QuestStep step) => step.InteractionType is EInteractionType.AttuneAetherCurrent
        or EInteractionType.AttuneAethernetShard or EInteractionType.AttuneAetheryte
        or EInteractionType.RegisterFreeOrFavoredAetheryte;

    // A mounted jump misses the landing and never ends (3360).
    internal static bool OnFoot(QuestStep step) =>
        step.Mount == false || step is { InteractionType: EInteractionType.Jump, Mount: null };

    // Walking onto the NPC's waypoint gets the player seen (4886).
    internal static float HoldBack(QuestStep step) =>
        step is { InteractionType: EInteractionType.WalkTo or EInteractionType.WaitForNpcAtPosition, StopDistance: { } distance }
            ? distance
            : 0;

    internal sealed record Task(uint TerritoryId, Vector3? Position, uint? DataId, float Range = 0, bool Walk = false,
        uint? Leader = null, bool OnFoot = false, uint[]? AnyOf = null, float StopWithin = 0, bool Redo = false) : ITask
    {
        public bool ShouldRedoOnInterrupt() => Redo;

        public override string ToString() => AnyOf != null
            ? $"Travel(nearest of {string.Join(", ", AnyOf)})"
            : $"Travel({TerritoryData.GetNameAndId(TerritoryId)})";
    }

    internal sealed class Executor(MappingTheRealmIpc mappingTheRealm, NavmeshIpc navmesh, IClientState clientState,
        ICondition condition, IObjectTable objectTable, GameFunctions gameFunctions,
        ILogger<Executor> logger)
        : TaskExecutor<Task>, IStoppable
    {
        private const float NearTarget = 3.5f;
        private static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(15);
        private static readonly MappingTheRealmIpc.MovementOptions OnFootOptions = new() { MinMountDistance = 30 };
        private static readonly MappingTheRealmIpc.MovementOptions WalkOptions = new() { UseMount = false, UseSprint = false };
        // A teleport takes away a society's quest mount (2178); carrying blocks teleports (5204).
        internal static readonly MappingTheRealmIpc.MovementOptions QuestMountOptions = new()
        {
            UseMount = true, UseAetherytes = false, UseAethernet = false, UseWarps = false, UseChocoboPorter = false,
        };
        internal static readonly MappingTheRealmIpc.MovementOptions CarryOptions = new()
        {
            UseMount = false, UseSprint = false, UseAetherytes = false, UseAethernet = false, UseWarps = false,
            UseChocoboPorter = false,
        };
        // A teleport leaves the area where a quest's borrowed outfit lasts (4403).
        internal static readonly MappingTheRealmIpc.MovementOptions GuiseOptions = new()
        {
            UseAetherytes = false, UseAethernet = false, UseWarps = false, UseChocoboPorter = false,
        };
        private const uint VesperBayTicket = 30362;
        internal static readonly Vector3 VesperBay = new(-408.92343f, 23.167036f, -351.16223f);

        private bool _oldMtr;
        private Route? _route;
        private Route? _walk;
        private int _walkFails;
        private bool _started;
        private uint _zone;
        private bool _byPosition;
        private string? _noRoute;
        private DateTime? _straightSince;
        private bool _escort;
        private bool _escortTried;
        private DateTime? _catchUpSince;
        private bool _pace;
        private bool _paused;
        private Vector3? _heading;
        private Vector3? _leaderAt;
        private DateTime _leaderMoved;
        private bool _waiting;
        private DateTime _readyAfter;
        private int _retries;
        private bool _resumed;
        private bool _closedIn;
        private bool _vnav;
        private bool _ticketTried;
        private DateTime? _leftOpening;
        private DateTime? _idleSince;

        internal bool RouteBusy => _route is { IsCompleted: false } && !_vnav && _straightSince == null;

        protected override bool Start()
        {
            _oldMtr = !MappingTheRealmIpc.ReplacesVnavmesh;
            _route = null;
            _walk = null;
            _walkFails = 0;
            _started = false;
            _retries = 0;
            _resumed = false;
            _closedIn = false;
            _vnav = false;
            _ticketTried = false;
            _paused = false;
            _heading = null;
            _leaderAt = null;
            _zone = clientState.TerritoryType;
            if (Task.Position == null && _zone == Task.TerritoryId)
                return false;
            // A straight walk ends off the navmesh, and routing to where the player stands walks them off it (1001).
            if (objectTable[0] is { } self && Arrived(Task, _zone, self.Position))
                return false;
            // No route leads back into an opening zone; the opening quest finishes a moment after leaving it (39).
            _leftOpening = LeftOpening(Task.TerritoryId, _zone) ? DateTime.Now : null;
            if (_leftOpening != null)
            {
                logger.LogInformation("{Zone} is an opening zone the player has left, waiting for the quest to move on", Task.TerritoryId);
                return true;
            }
            if (HeldBack())
                return false;

            _byPosition = false;
            _noRoute = null;
            _straightSince = null;
            _escort = Task.DataId is { } escorted && NearPlayer(escorted);
            _escortTried = _escort;
            _catchUpSince = null;
            if (_escort)
                logger.LogInformation("{DataId} walks with the player, travelling to the step's position", Task.DataId);
            // The leader waits ahead of the player (4798).
            _pace = Task is { Walk: true, Leader: { } leader, Position: { } goal } && _zone == Task.TerritoryId &&
                gameFunctions.FindObjectByDataId(leader) is { } npc && Vector3.Distance(npc.Position, goal) > 8;
            if (_pace)
                logger.LogInformation("Walking behind {Leader}", Task.Leader);

            if (!mappingTheRealm.IsReady())
                throw NeedsPlayerException.PluginMissing("MappingTheRealm", _LE("travel between zones"));

            // A route from a stopped run can still be moving.
            mappingTheRealm.Stop();
            Restart(TimeSpan.Zero);
            return true;
        }

        internal string Call => mappingTheRealm.LastCall;

        private bool UseId => Task.DataId != null && !_byPosition;

        private bool OnQuestMount => gameFunctions.IsQuestMount(GameFunctions.GetMountId());

        private bool HeldBack() =>
            Task.Position is { } spot && objectTable[0] is { } player &&
            IsHeldBack(Task.StopWithin, _zone == Task.TerritoryId, Vector3.Distance(player.Position, spot));

        internal static bool WaitsInDuty(bool inDuty, bool inStepZone) => inDuty && !inStepZone;

        internal static bool IsHeldBack(float stopWithin, bool inStepZone, float gap) =>
            stopWithin > 0 && inStepZone && gap <= stopWithin;

        // A route to an escorted NPC ends where the player stands (4797).
        private bool NearPlayer(uint id) =>
            Task is { Position: { } spot } && _zone == Task.TerritoryId &&
            gameFunctions.FindObjectByDataId(id) is { } target && objectTable[0] is { } player &&
            Vector3.Distance(target.Position, player.Position) < 10 && Vector3.Distance(target.Position, spot) > 10;

        private bool Followed(uint id) =>
            gameFunctions.FindObjectByDataId(id) is not { } target || objectTable[0] is not { } player ||
            Vector3.Distance(target.Position, player.Position) < 10;

        private void Restart(TimeSpan settle)
        {
            _route = null;
            _started = false;
            _straightSince = null;
            _idleSince = null;
            _waiting = true;
            _readyAfter = DateTime.Now + settle;
        }

        // A route started while the mesh is loading fails.
        private void TryGo()
        {
            if (DateTime.Now < _readyAfter || (_oldMtr ? !navmesh.IsReady() : mappingTheRealm.IsMeshBuilding()) ||
                WaitsForOldRoute(mappingTheRealm.GetPathing() == true, DateTime.Now - _readyAfter))
                return;
            // There is no route out of a duty (261, 1640).
            if (WaitsInDuty(condition[ConditionFlag.BoundByDuty], clientState.TerritoryType == Task.TerritoryId))
                return;

            _waiting = false;
            if (Task.AnyOf is { } objects)
            {
                _route = mappingTheRealm.TravelToNearest(objects);
                return;
            }

            bool questMount = OnQuestMount;
            bool here = clientState.TerritoryType == Task.TerritoryId;

            // shortcut: MappingTheRealm doesn't use the free Vesper Bay ticket yet; drop this once it does.
            if (!_ticketTried && !questMount && !gameFunctions.IsMountOrSprintBlocked() && HasTicket() &&
                UsesVesperTicket(Task.TerritoryId, Task.Position, clientState.TerritoryType))
            {
                if (condition[ConditionFlag.Mounted])
                {
                    gameFunctions.Unmount();
                    Restart(TimeSpan.FromSeconds(1));
                    return;
                }

                _ticketTried = true;
                if (gameFunctions.UseItem(VesperBayTicket))
                {
                    logger.LogInformation("Using a Vesper Bay aetheryte ticket");
                    Restart(TimeSpan.FromSeconds(8));
                    return;
                }
            }
            // MappingTheRealm starts too slowly to follow a leader.
            if (_pace && here && !questMount)
            {
                if (condition[ConditionFlag.Mounted])
                {
                    gameFunctions.Unmount();
                    _waiting = true;
                    _readyAfter = DateTime.Now.AddSeconds(1);
                    return;
                }

                _vnav = true;
                return;
            }

            if (Task.Walk && !here && !questMount)
            {
                _route = mappingTheRealm.Travel(Task.TerritoryId, null, null);
                return;
            }

            MappingTheRealmIpc.MovementOptions? options = null;
            // MappingTheRealm plans flights on the Amalj'aa mount, which can't fly (1226).
            if (questMount)
                options = MappingTheRealmIpc.WithoutFlight(QuestMountOptions, !gameFunctions.CanFly(GameFunctions.GetMountId()));
            else if (WalksCarrying(here, gameFunctions.IsMountOrSprintBlocked()))
                options = CarryOptions;
            else if (KeepsGuise(here, gameFunctions.HasStatus(EStatus.Guise), Task.Walk, _noRoute != null))
                options = Task.OnFoot ? GuiseOptions with { MinMountDistance = OnFootOptions.MinMountDistance } : GuiseOptions;
            // Follow steps fail when you outrun the NPC.
            else if (WalksHere(Task.Walk, Task.OnFoot, here))
                options = Task.Walk ? WalkOptions : OnFootOptions;
            // With a position MappingTheRealm only looks for the id on the way.
            _route = _escort || _noRoute != null
                ? mappingTheRealm.Travel(Task.TerritoryId, Task.Position, null, options: options, keepMount: questMount,
                    allowPartial: _noRoute != null)
                : mappingTheRealm.Travel(Task.TerritoryId, UseId ? null : Task.Position, Task.DataId, Task.Range, options, questMount);
        }

        // Passing the NPC fails the step, and a resting one waits until the player is close (4798).
        internal static bool KeepWalking(bool walking, float gap, bool resting)
        {
            float stop = resting ? 2 : 3;
            return walking ? gap > stop : gap > (resting ? stop : 5);
        }

        private ETaskResult Pace(Vector3 goal, Vector3 player, Vector3 npc)
        {
            if (Vector3.Distance(npc, goal) <= 8)
            {
                if (_oldMtr)
                    navmesh.Stop();
                else
                    mappingTheRealm.Stop();
                return ETaskResult.TaskComplete;
            }

            if (_leaderAt is not { } last || Vector3.Distance(last, npc) > 0.5f)
            {
                _leaderAt = npc;
                _leaderMoved = DateTime.Now;
            }

            bool resting = DateTime.Now - _leaderMoved > TimeSpan.FromSeconds(2);
            _paused = !KeepWalking(!_paused, Vector3.Distance(player, npc), resting);
            if (!_oldMtr)
                WalkBehind(npc);
            else if (!_paused)
            {
                // vnavmesh rejects a new route while it is still pathfinding.
                if (navmesh.GetSimpleMoveInProgress() == true)
                    return ETaskResult.StillRunning;
                if (_heading is not { } heading || Vector3.Distance(heading, npc) > 2)
                {
                    if (!navmesh.WalkTo(npc))
                        throw new TaskException(_LE("vnavmesh couldn't find a path on foot"));
                    _heading = npc;
                }
            }
            else
            {
                _heading = null;
                // A stop sent while vnavmesh is pathfinding is ignored.
                if (navmesh.GetSimpleMoveInProgress() == true || navmesh.GetPathRunning() == true)
                    navmesh.Stop();
            }

            return ETaskResult.StillRunning;
        }

        private void WalkBehind(Vector3 npc)
        {
            if (_paused)
            {
                _heading = null;
                if (_walk is { IsCompleted: false })
                    mappingTheRealm.Stop();
                return;
            }

            // MappingTheRealm refuses a new walk until the last one has ended.
            if (_walk is { IsCompleted: false })
                return;

            if (_walk is { IsFaulted: true } failed)
            {
                if (!EzThrottler.Throttle("Travel.WalkBehind", 1000))
                    return;

                string reason = failed.Exception!.GetBaseException().Message;
                if (++_walkFails >= 3)
                    throw new TaskException(_LE("MappingTheRealm couldn't walk behind the NPC: {0}", reason));
                logger.LogWarning("MappingTheRealm couldn't walk behind {Leader}, trying again: {Reason}", Task.Leader, reason);
                _walk = null;
                // A resting leader waits for the player, so the same spot must be tried again.
                _heading = null;
            }
            else if (_walk != null)
                _walkFails = 0;

            if (_heading is not { } heading || Vector3.Distance(heading, npc) > 2)
            {
                _walk = mappingTheRealm.WalkTo(npc);
                _heading = npc;
            }
        }

        private ETaskResult FollowLeader() =>
            objectTable[0] is { } player && gameFunctions.FindObjectByDataId(Task.Leader!.Value) is { } npc
                ? Pace(Task.Position!.Value, player.Position, npc.Position)
                : ETaskResult.StillRunning;

        internal static bool Arrived(Task task, uint zone, Vector3 player) =>
            task is { DataId: null, Leader: null, Position: { } goal } && zone == task.TerritoryId &&
            Vector3.Distance(player, goal) <= 1.5f;

        internal static bool WalksHere(bool walk, bool onFoot, bool inStepZone) => (walk || onFoot) && inStepZone;

        internal static bool UsesVesperTicket(uint targetZone, Vector3? target, uint currentZone) =>
            currentZone is not (140 or 212) && // Western Thanalan, The Waking Sands
            (targetZone == 212 || targetZone == 140 && target is { } at && Vector3.Distance(at, VesperBay) < 200);

        private static unsafe bool HasTicket() =>
            InventoryManager.Instance()->GetInventoryItemCount(VesperBayTicket) > 0;

        internal static bool KeepsGuise(bool inStepZone, bool guised, bool walk, bool noRoute) =>
            inStepZone && guised && !walk && !noRoute;

        internal static bool WalksCarrying(bool inStepZone, bool mountBlocked) => inStepZone && mountBlocked;

        internal static bool KeepsRoute(bool routeOpen, bool pathing) => routeOpen && pathing;

        internal static bool LeftOpening(uint target, uint here) => target != here && QuestFunctions.IsOpeningZone(target);

        internal static bool CloseEnough(Vector3 here, Vector3 target, float reach = NearTarget) =>
            Vector3.Distance(here, target) <= reach;

        internal static bool IsNoRoute(string message) =>
            message.Contains("No MappingTheRealm route", StringComparison.Ordinal) ||
            message.Contains("No alternative route", StringComparison.Ordinal);

        internal static bool IsUnindexed(string message) => message.Contains("no indexed location", StringComparison.Ordinal);

        private Vector3? Goal => GoalOf(_escort,
            Task.DataId is { } id ? gameFunctions.FindObjectByDataId(id)?.Position : null, Task.Position);

        // A follower is always beside the player, so reaching them says nothing about the step's spot (4934).
        internal static Vector3? GoalOf(bool escort, Vector3? target, Vector3? spot) =>
            escort ? spot ?? target : target ?? spot;

        private float Reach => Math.Max(Task.Range, NearTarget);

        // Range 0 means the game's own interaction range; an escorted NPC is always close by.
        private bool? InInteractRange =>
            !_escort && Task.Range == 0 && Task.DataId is { } id && gameFunctions.FindObjectByDataId(id) is { } target
                ? gameFunctions.IsInInteractRange(target)
                : null;

        private bool AtTarget(float reach = NearTarget) =>
            clientState.TerritoryType == Task.TerritoryId &&
            (InInteractRange ?? (Goal is { } goal && objectTable[0]?.Position is { } here && CloseEnough(here, goal, reach)));

        internal static bool CanWalkStraight(Vector3 here, Vector3 goal) =>
            Vector2.Distance(new(here.X, here.Z), new(goal.X, goal.Z)) <= 20 && MathF.Abs(here.Y - goal.Y) <= 10;

        // A partial route ends at the last walkable point, not at the target.
        private bool WalkStraight(string reason)
        {
            if (clientState.TerritoryType != Task.TerritoryId || Goal is not { } goal ||
                objectTable[0]?.Position is not { } here || !CanWalkStraight(here, goal) || !navmesh.MoveStraight(goal))
                return false;

            logger.LogInformation("Walking the last {Distance:F0} y straight to the target ({Reason})",
                Vector3.Distance(here, goal), reason);
            _straightSince = DateTime.Now;
            return true;
        }

        private ETaskResult FinishStraight(TimeSpan walked)
        {
            bool arrived = AtTarget(Reach);
            if (!arrived && (walked < TimeSpan.FromSeconds(1) ||
                (navmesh.GetPathRunning() == true && walked < TimeSpan.FromSeconds(10))))
                return ETaskResult.StillRunning;

            navmesh.Stop();
            if (!arrived && _noRoute != null)
                throw Unreachable(_LE("walking straight to the target didn't get there."));

            _straightSince = null;
            _route = Route.CompletedTask;
            return ETaskResult.StillRunning;
        }

        // MappingTheRealm refuses a new route until the stopped one's teleport ends.
        internal static bool WaitsForOldRoute(bool pathing, TimeSpan waited) => pathing && waited < BusyWait;

        public override ETaskResult Update()
        {
            if (_leftOpening is { } leftAt)
                return DateTime.Now - leftAt < TimeSpan.FromSeconds(10)
                    ? ETaskResult.StillRunning
                    : throw new NeedsPlayerException(_LE("This step is in the opening area, which you can't go back to. Press Start once the next quest shows up."));

            // MappingTheRealm fails a route once a zone gate moves the player.
            if (clientState.TerritoryType != _zone)
            {
                _zone = clientState.TerritoryType;
                // A restart here cancelled MappingTheRealm's next aethernet step.
                if (KeepsRoute(_route is { IsCompleted: false }, mappingTheRealm.GetPathing() == true))
                    return ETaskResult.StillRunning;

                mappingTheRealm.Stop();
                if (_zone == Task.TerritoryId && Task.Position == null && Task.DataId == null)
                    return ETaskResult.TaskComplete;

                if (_oldMtr || _route is not { IsFaulted: true })
                {
                    // The old zone's mesh can still count as ready for a moment.
                    Restart(TimeSpan.FromSeconds(1));
                    return ETaskResult.StillRunning;
                }
            }

            if (HeldBack())
            {
                mappingTheRealm.Stop();
                navmesh.Stop();
                return ETaskResult.TaskComplete;
            }

            if (_waiting)
            {
                TryGo();
                return ETaskResult.StillRunning;
            }

            if (_vnav)
                return FollowLeader();
            if (_straightSince is { } straightSince)
                return FinishStraight(DateTime.Now - straightSince);

            if (mappingTheRealm.GetPathing() == true)
            {
                _started = true;
                _idleSince = null;
                return ETaskResult.StillRunning;
            }

            if (!_oldMtr && _route is not { IsCompleted: true })
                return ETaskResult.StillRunning;

            // IsPathing drops before a failed route's task faults.
            if (_started && _route is { IsCompleted: false })
            {
                _idleSince ??= DateTime.Now;
                if (DateTime.Now - _idleSince < TimeSpan.FromSeconds(3))
                    return ETaskResult.StillRunning;
            }

            // The quest can be handed in on the way, or the NPC turns untargetable (2490, 4252).
            if (_oldMtr && _route is { IsFaulted: true } beside && AtTarget())
            {
                logger.LogInformation("MappingTheRealm's route failed next to the target, carrying on ({Reason})",
                    beside.Exception!.GetBaseException().Message);
                return ETaskResult.TaskComplete;
            }

            // Some targets have no known location; only the step's position works for them (1516).
            if (_route is { IsFaulted: true } byId && UseId && Task.Position != null &&
                ((_oldMtr && !_started) || IsUnindexed(byId.Exception!.GetBaseException().Message)) && _retries++ < 1)
            {
                logger.LogInformation("MappingTheRealm couldn't route to {DataId} ({Reason}), trying the step's position",
                    Task.DataId, byId.Exception!.GetBaseException().Message);
                _byPosition = true;
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_oldMtr && _route is { IsFaulted: true } failed && !_started && _retries++ < 1)
            {
                logger.LogWarning("MappingTheRealm route failed ({Reason}), waiting for the navmesh and trying again",
                    failed.Exception!.GetBaseException().Message);
                Restart(TimeSpan.FromSeconds(1));
                return ETaskResult.StillRunning;
            }

            if (_oldMtr && _route is { IsFaulted: true } noRoute && _noRoute == null && Task.Position != null &&
                (!Task.Walk || clientState.TerritoryType == Task.TerritoryId) &&
                IsNoRoute(noRoute.Exception!.GetBaseException().Message))
            {
                _noRoute = noRoute.Exception!.GetBaseException().Message;
                logger.LogWarning("MappingTheRealm found no full route ({Reason}), trying PathToAllowPartial", _noRoute);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_oldMtr && _route is { IsFaulted: true } broken && _started && !_resumed &&
                !IsNoRoute(broken.Exception!.GetBaseException().Message))
            {
                _resumed = true;
                logger.LogWarning("MappingTheRealm's route broke on the way ({Reason}), trying it once more",
                    broken.Exception!.GetBaseException().Message);
                Restart(TimeSpan.FromSeconds(1));
                return ETaskResult.StillRunning;
            }

            if (_route is { IsFaulted: true } faulted)
            {
                string reason = faulted.Exception!.GetBaseException().Message;
                return _noRoute != null && WalkStraight(reason) ? ETaskResult.StillRunning : throw Unreachable(new(reason, reason));
            }

            if (_route is { IsCanceled: true })
                throw new NeedsPlayerException(_LE("The route was cancelled in MappingTheRealm. Press Start to carry on."));

            // IsPathing reads false for a moment before the route starts.
            if (!_started && _route is not { IsCompleted: true })
                return ETaskResult.StillRunning;

            if (_noRoute != null && !AtTarget(Reach))
            {
                LocalText reason = _LE("the route stopped short of the target.");
                return WalkStraight(reason.English) ? ETaskResult.StillRunning : throw Unreachable(reason);
            }

            // A route can end below an aethernet shard (2473); in the air the player lands first.
            if (_oldMtr && _noRoute == null && !_closedIn && InInteractRange == false &&
                !condition[ConditionFlag.InFlight] && !condition[ConditionFlag.Diving])
            {
                _closedIn = true;
                if (WalkStraight("the route ended out of reach."))
                    return ETaskResult.StillRunning;
            }

            // An escort away from the step only walks once the player reaches it (4797).
            if (!_escortTried && Task.DataId is { } escorted && NearPlayer(escorted))
            {
                _escort = _escortTried = true;
                logger.LogInformation("{DataId} walks with the player, travelling on to the step's position", escorted);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_escort && Task.DataId is { } left && !Followed(left))
            {
                _catchUpSince ??= DateTime.Now;
                if (DateTime.Now - _catchUpSince < TimeSpan.FromSeconds(3))
                    return ETaskResult.StillRunning;

                _escort = false;
                logger.LogInformation("{DataId} didn't follow, going back to it", left);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            // A society quest mount is lost on dismount.
            if (GetsOff(Task.OnFoot, condition[ConditionFlag.Mounted], clientState.TerritoryType == Task.TerritoryId, OnQuestMount))
            {
                if (EzThrottler.Throttle("Travel.GetOff", 1000))
                    gameFunctions.Unmount();
                return ETaskResult.StillRunning;
            }

            LogArrival();
            return ETaskResult.TaskComplete;
        }

        // A walk that ends close to the target is a gap in vnavmesh's mesh; anything further is MappingTheRealm's to plan.
        internal static EErrorKind? NoRouteKind(bool noRoute, bool inTargetZone, float? left) =>
            noRoute && inTargetZone && left <= 80 ? EErrorKind.Vnavmesh : null;

        private TaskException Unreachable(LocalText reason) => new(_noRoute == null
            ? _LE("MappingTheRealm couldn't reach {0} ({1}): {2}", TerritoryData.GetNameAndId(Task.TerritoryId), Call, reason)
            : _LE("MappingTheRealm couldn't reach {0} ({1}): {2} Full route: {3}", TerritoryData.GetNameAndId(Task.TerritoryId), Call, reason, _noRoute))
        {
            Kind = NoRouteKind(_noRoute != null, clientState.TerritoryType == Task.TerritoryId,
                Goal is { } goal && objectTable[0] is { } player ? Vector3.Distance(player.Position, goal) : null),
        };

        internal static bool GetsOff(bool onFoot, bool mounted, bool inStepZone, bool questMount) =>
            onFoot && mounted && inStepZone && !questMount;

        private void LogArrival()
        {
            if (Goal is not { } goal || objectTable[0]?.Position is not { } here || clientState.TerritoryType != Task.TerritoryId)
                return;

            float across = Vector2.Distance(new(here.X, here.Z), new(goal.X, goal.Z));
            float height = MathF.Abs(here.Y - goal.Y);
            if (height > 5 || across > 10)
                logger.LogWarning("MappingTheRealm finished {Across:F1} y across and {Height:F1} y above/below the target", across, height);
        }

        public void StopNow()
        {
            if (_route != null || _walk != null)
                mappingTheRealm.Stop();
            if (_vnav || _straightSince != null)
                navmesh.Stop();
        }

        // MappingTheRealm refuses to teleport in combat.
        internal static bool BeforeRoute(bool started, bool vnav) => !started && !vnav;

        // Fighting back takes away the quest mount the next step needs (3061).
        public override bool ShouldInterruptOnDamage() => BeforeRoute(_started, _vnav) && !OnQuestMount;

        // MappingTheRealm doesn't retry a route a fight broke; on a quest mount the fight's dismount loses the mount (3061).
        internal static bool FightBrokeRoute(bool faulted, bool inCombat, bool questMount) => faulted && inCombat && !questMount;

        public override bool WasInterrupted() =>
            (BeforeRoute(_started, _vnav) && !OnQuestMount && (condition[ConditionFlag.InCombat] || base.WasInterrupted())) ||
            FightBrokeRoute(_route is { IsFaulted: true }, condition[ConditionFlag.InCombat], OnQuestMount);
    }
}
