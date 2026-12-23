using FFXIVClientStructs.FFXIV.Client.Game;
using Questionable.AutoGen;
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

    // A teleport leaves the NPC behind, which fails the quest objective (4257).
    internal static bool StaysWithNpc(QuestSequence sequence, QuestStep step) =>
        step.Mount == false && Escorts(sequence) || Follows(step) && sequence.Steps.Count(Follows) > 1;

    internal static uint? InteractTarget(QuestStep step) => step.InteractionType switch
    {
        EInteractionType.AttuneAetheryte or EInteractionType.RegisterFreeOrFavoredAetheryte => (uint?)step.Aetheryte,
        EInteractionType.AttuneAethernetShard => (uint?)step.AethernetShard,
        // The NPC walks off and turns untargetable (4885).
        EInteractionType.WalkTo or EInteractionType.Jump or EInteractionType.WaitForNpcAtPosition => null,
        // The fight only spawns inside its area (799).
        EInteractionType.Combat when step.EnemySpawnType == EEnemySpawnType.AutoOnEnterArea => null,
        // The id can be the quest's NPC, far from the hunting ground (1958).
        EInteractionType.Combat when step.EnemySpawnType is EEnemySpawnType.OverworldEnemies or EEnemySpawnType.FateEnemies
            or EEnemySpawnType.FinishCombatIfAny => null,
        _ => step.DataId,
    };

    // MappingTheRealm otherwise stops at interaction range (2001481).
    internal static float StopRange(QuestSequence sequence, QuestStep step) => step switch
    {
        { InteractionType: EInteractionType.Action, DataId: not null } => step.StopDistance ?? 3f,
        // Nobody can stand in the middle of an object, so an exact route to it never ends (939).
        { EnemySpawnType: EEnemySpawnType.AutoOnEnterArea } when sequence.Steps.Any(x => x.DataId != null && x.Position == step.Position) => 2f,
        _ => 0,
    };

    // A fight can end out of reach, and no step moves closer on its own (4875, 952).
    internal static bool RedoAfterFight(QuestStep step) => InteractTarget(step) != null ||
        step.InteractionType is EInteractionType.UseItem or EInteractionType.Emote or EInteractionType.Say;

    // A mounted jump misses the landing and never ends (3360).
    internal static bool OnFoot(QuestStep step) =>
        step.Mount == false || step is { InteractionType: EInteractionType.Jump, Mount: null };

    // Walking onto the NPC's waypoint gets the player seen (4886).
    internal static float HoldBack(QuestStep step) =>
        step is { InteractionType: EInteractionType.WalkTo or EInteractionType.WaitForNpcAtPosition, StopDistance: { } distance }
            ? distance
            : 0;

    internal sealed record Task(uint TerritoryId, Vector3? Position, uint? DataId, float Range = 0, bool Walk = false,
        uint? Leader = null, bool OnFoot = false, uint[]? AnyOf = null, float StopWithin = 0, bool Redo = false,
        bool StayInZone = false) : ITask
    {
        public bool ShouldRedoOnInterrupt() => Redo;

        public override string ToString() => AnyOf != null
            ? $"Travel(nearest of {string.Join(", ", AnyOf)})"
            : $"Travel({TerritoryData.GetNameAndId(TerritoryId)})";
    }

    internal sealed class Executor(MappingTheRealmIpc mappingTheRealm, IClientState clientState,
        ICondition condition, IObjectTable objectTable, GameFunctions gameFunctions, QuestGameData gameData,
        ILogger<Executor> logger)
        : TaskExecutor<Task>, IStoppable
    {
        private static readonly TimeSpan BusyWait = TimeSpan.FromSeconds(15);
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

        private Route? _route;
        private Route? _walk;
        private int _walkFails;
        private bool _started;
        private uint _zone;
        private bool _byPosition;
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
        private bool _following;
        private bool _ticketTried;
        private DateTime? _leftOpening;

        internal bool RouteBusy => _route is { IsCompleted: false } && !_following;

        protected override bool Start()
        {
            _route = null;
            _started = false;
            _following = false;
            _walk = null;
            _walkFails = 0;
            _ticketTried = false;
            _paused = false;
            _heading = null;
            _leaderAt = null;
            _zone = clientState.TerritoryType;
            if (Task.Position == null && _zone == Task.TerritoryId)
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

        // By id MappingTheRealm goes to the first spot it knows, not where the NPC or object stands during the quest (4358).
        private bool UseId => Task.DataId is { } id && !_byPosition &&
            (Task.Position is not { } spot || gameData.IsOnlySpot(id, Task.TerritoryId, spot));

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
            _waiting = true;
            _readyAfter = DateTime.Now + settle;
        }

        // A route started while the ground mesh is still building can fail.
        private void TryGo()
        {
            if (DateTime.Now < _readyAfter || mappingTheRealm.IsMeshBuilding() ||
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
            // A full route starts too slowly to follow a leader.
            if (_pace && here && !questMount)
            {
                if (condition[ConditionFlag.Mounted])
                {
                    gameFunctions.Unmount();
                    _waiting = true;
                    _readyAfter = DateTime.Now.AddSeconds(1);
                    return;
                }

                _following = true;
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
            else if (KeepsGuise(here, gameFunctions.HasStatus(EStatus.Guise), Task.Walk))
                options = GuiseOptions;
            // Follow steps fail when you outrun the NPC.
            else if (Task.Walk && here)
                options = WalkOptions;
            if (Task.StayInZone)
                options = (options ?? new()) with { UseAetherytes = false, UseWarps = false, UseChocoboPorter = false };
            // With a position MappingTheRealm only looks for the id on the way.
            _route = _escort
                ? mappingTheRealm.Travel(Task.TerritoryId, Task.Position, null, options: options, keepMount: questMount)
                : Task is { DataId: null, Range: > 0, Position: { } spot }
                ? mappingTheRealm.TravelNear(Task.TerritoryId, spot, Task.Range, withHeight: true, options, questMount)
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
            if (!_paused)
            {
                // MappingTheRealm refuses a new walk until the last one has ended.
                if (_walk is { IsCompleted: false })
                    return ETaskResult.StillRunning;
                if (_walk is { IsFaulted: true } failed)
                {
                    if (!EzThrottler.Throttle("Travel.WalkBehind", 1000))
                        return ETaskResult.StillRunning;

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
            else
            {
                _heading = null;
                if (_walk is { IsCompleted: false })
                    mappingTheRealm.Stop();
            }

            return ETaskResult.StillRunning;
        }

        private ETaskResult FollowLeader() =>
            objectTable[0] is { } player && gameFunctions.FindObjectByDataId(Task.Leader!.Value) is { } npc
                ? Pace(Task.Position!.Value, player.Position, npc.Position)
                : ETaskResult.StillRunning;

        internal static bool UsesVesperTicket(uint targetZone, Vector3? target, uint currentZone) =>
            currentZone is not (140 or 212) && // Western Thanalan, The Waking Sands
            (targetZone == 212 || targetZone == 140 && target is { } at && Vector3.Distance(at, VesperBay) < 200);

        private static unsafe bool HasTicket() =>
            InventoryManager.Instance()->GetInventoryItemCount(VesperBayTicket) > 0;

        internal static bool KeepsGuise(bool inStepZone, bool guised, bool walk) => inStepZone && guised && !walk;

        internal static bool WalksCarrying(bool inStepZone, bool mountBlocked) => inStepZone && mountBlocked;

        internal static bool KeepsRoute(bool routeOpen, bool pathing) => routeOpen && pathing;

        internal static bool LeftOpening(uint target, uint here) => target != here && QuestFunctions.IsOpeningZone(target);

        internal static bool IsUnindexed(string message) => message.Contains("no indexed location", StringComparison.Ordinal);

        private Vector3? Goal => GoalOf(_escort,
            Task.DataId is { } id ? gameFunctions.FindObjectByDataId(id)?.Position : null, Task.Position);

        // A follower is always beside the player, so reaching them says nothing about the step's spot (4934).
        internal static Vector3? GoalOf(bool escort, Vector3? target, Vector3? spot) =>
            escort ? spot ?? target : target ?? spot;

        // MappingTheRealm refuses a new route until the stopped one's teleport ends.
        internal static bool WaitsForOldRoute(bool pathing, TimeSpan waited) => pathing && waited < BusyWait;

        public override ETaskResult Update()
        {
            if (_leftOpening is { } leftAt)
                return DateTime.Now - leftAt < TimeSpan.FromSeconds(10)
                    ? ETaskResult.StillRunning
                    : throw new NeedsPlayerException(_LE("This step is in the opening area, which you can't go back to. Press Start once the next quest shows up."));

            if (clientState.TerritoryType != _zone)
            {
                _zone = clientState.TerritoryType;
                // A restart here cancelled MappingTheRealm's next aethernet step.
                if (KeepsRoute(_route is { IsCompleted: false }, mappingTheRealm.GetPathing() == true))
                    return ETaskResult.StillRunning;

                mappingTheRealm.Stop();
                if (_zone == Task.TerritoryId && Task.Position == null && Task.DataId == null)
                    return ETaskResult.TaskComplete;

                if (_route is not { IsFaulted: true })
                {
                    // The old zone's mesh can still count as ready for a moment.
                    Restart(TimeSpan.FromSeconds(1));
                    return ETaskResult.StillRunning;
                }
            }

            if (HeldBack())
            {
                mappingTheRealm.Stop();
                return ETaskResult.TaskComplete;
            }

            if (_waiting)
            {
                TryGo();
                return ETaskResult.StillRunning;
            }

            if (_following)
                return FollowLeader();

            if (mappingTheRealm.GetPathing() == true)
            {
                _started = true;
                return ETaskResult.StillRunning;
            }

            if (_route is not { IsCompleted: true })
                return ETaskResult.StillRunning;

            // Some targets have no known location; only the step's position works for them (1516).
            if (_route is { IsFaulted: true } byId && UseId && Task.Position != null &&
                IsUnindexed(byId.Exception!.GetBaseException().Message))
            {
                logger.LogInformation("MappingTheRealm couldn't route to {DataId} ({Reason}), trying the step's position",
                    Task.DataId, byId.Exception!.GetBaseException().Message);
                _byPosition = true;
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_route is { IsFaulted: true } faulted)
                throw new TaskException(_LE("MappingTheRealm couldn't reach {0} ({1}): {2}", TerritoryData.GetNameAndId(Task.TerritoryId),
                    Call, faulted.Exception!.GetBaseException().Message));

            if (_route is { IsCanceled: true })
                throw new NeedsPlayerException(_LE("The route was cancelled in MappingTheRealm. Press Start to carry on."));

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
        }

        // MappingTheRealm refuses to teleport in combat.
        internal static bool BeforeRoute(bool started, bool following) => !started && !following;

        // Fighting back takes away the quest mount the next step needs (3061).
        public override bool ShouldInterruptOnDamage() => BeforeRoute(_started, _following) && !OnQuestMount;

        // MappingTheRealm doesn't retry a route a fight broke; on a quest mount the fight's dismount loses the mount (3061).
        internal static bool FightBrokeRoute(bool faulted, bool inCombat, bool questMount) => faulted && inCombat && !questMount;

        public override bool WasInterrupted() =>
            (BeforeRoute(_started, _following) && !OnQuestMount && (condition[ConditionFlag.InCombat] || base.WasInterrupted())) ||
            FightBrokeRoute(_route is { IsFaulted: true }, condition[ConditionFlag.InCombat], OnQuestMount);
    }
}
