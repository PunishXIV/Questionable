using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using Questionable.Controller.Steps.Interactions;
using static Questionable.Controller.Steps.ITaskExecutor;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;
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
        sequence.Steps.Any(x => x.InteractionType == EInteractionType.WaitForNpcAtPosition || KeepBehind(x) > 0);

    // The NPC notices a player within 50 yalms and gives up on one about 100 behind (4405, 4939).
    internal static float KeepBehind(QuestStep step) =>
        step is
        {
            InteractionType: EInteractionType.WalkTo, Mount: false, DataId: >= 1_000_000 and < 2_000_000,
            StopDistance: { } distance,
        }
            ? distance
            : 0;

    internal static bool Leads(QuestSequence sequence, QuestStep step) =>
        step is { InteractionType: EInteractionType.Interact, DataId: { } id } &&
        sequence.Steps.ElementAtOrDefault(sequence.Steps.IndexOf(step) + 1) is { } next && next.DataId == id && KeepBehind(next) > 0;

    // A teleport leaves the NPC behind, which fails the quest objective (4257).
    internal static bool StaysWithNpc(QuestSequence sequence, QuestStep step) =>
        step.Mount == false && Escorts(sequence) || Follows(step) && sequence.Steps.Count(Follows) > 1;

    // The object marking the spot never turns targetable (787).
    private static bool IsGroundSpot(QuestStep step) =>
        step is { GroundTarget: true, Position: not null, DataId: >= 2_000_000 };

    // MappingTheRealm only arrives once the enemy itself is in reach, and that one walks around (1516).
    private static bool IsItemOnEnemy(QuestStep step) =>
        step is { DataId: < 1_000_000, Position: not null } &&
        (step.InteractionType == EInteractionType.UseItem || step.EnemySpawnType == EEnemySpawnType.AfterItemUse);

    // MappingTheRealm finds no floor more than 2 y below an object.
    private static readonly Dictionary<uint, float> HighObjects = new()
    {
        [2003157] = 2.2f, // 1257
        [2006655] = 8.7f, // 2175
        [2006656] = 6f, // 2175
        [2006657] = 8.4f, // 2175
        // No mount can land below it, and the trip only ends in the air with no floor within 10 y of its end.
        [1016220] = 0.5f, // 2182
        [1016221] = 8f, // 2182
        [2013623] = 2.2f, // 4866
        [2014647] = 3.1f, // 5310
    };

    internal static float AboveFloor(QuestStep step) =>
        step is { DataId: { } id, Position: not null } ? HighObjects.GetValueOrDefault(id) : 0;

    internal static uint? InteractTarget(QuestStep step) => step.InteractionType switch
    {
        _ when IsGroundSpot(step) || IsItemOnEnemy(step) || AboveFloor(step) > 0 => null,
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
        _ when AboveFloor(step) > 0 => 0,
        // These reach 15 y, and some of their targets hang in the air (2173).
        { Action: EAction.BuffetSanuwa or EAction.Roar, DataId: not null } => step.StopDistance ?? 15f,
        { InteractionType: EInteractionType.Action, DataId: not null } => step.StopDistance ?? 3f,
        // Nobody can stand in the middle of an object, so an exact route to it never ends (939).
        _ when IsGroundSpot(step) => 2f,
        { EnemySpawnType: EEnemySpawnType.AutoOnEnterArea } when sequence.Steps.Any(x => x.DataId != null && x.Position == step.Position) => 2f,
        _ when AnyHeight(step) => step.StopDistance!.Value,
        _ => 0,
    };

    // The game's marker for these fights is usually below the ground (3352).
    internal static bool AnyHeight(QuestStep step) =>
        step is { EnemySpawnType: EEnemySpawnType.OverworldEnemies, StopDistance: not null };

    // A fight can end out of reach, and no step moves closer on its own (4875, 952).
    internal static bool RedoAfterFight(QuestStep step) => InteractTarget(step) != null || IsGroundSpot(step) || IsItemOnEnemy(step) || AboveFloor(step) > 0 ||
        step.InteractionType is EInteractionType.UseItem or EInteractionType.Emote or EInteractionType.Say;

    // A mounted jump misses the landing and never ends (3360).
    internal static bool OnFoot(QuestStep step) =>
        step.Mount == false || step is { InteractionType: EInteractionType.Jump, Mount: null };

    // The game refuses it in the air, and landing just above the ground takes the quest mount away (3061).
    internal static bool StaysGrounded(QuestStep step) => step.Action == EAction.Trample;

    internal static bool NeedsIcon(QuestStep step) =>
        step.InteractionType is EInteractionType.Interact or EInteractionType.CompleteQuest && !Interact.SkipsMarkerCheck(step);

    // MappingTheRealm drops from any height, and the fight then starts at 1 HP (939).
    internal static bool LeadsToFight(QuestStep step) => step.Ambush || step.InteractionType == EInteractionType.Combat;

    // Walking onto the NPC's waypoint gets the player seen (4886).
    // There is no ground to walk to near a target that hangs high (68).
    internal static float HoldBack(QuestStep step) =>
        step is
        {
            InteractionType: EInteractionType.WalkTo or EInteractionType.WaitForNpcAtPosition or EInteractionType.Action,
            StopDistance: { } distance,
        } && KeepBehind(step) == 0
            ? distance
            : 0;

    // Most quest items only reach 3 yalms, and no step moves closer on its own.
    internal static float StandRange(QuestStep step) =>
        step.InteractionType is EInteractionType.Interact or EInteractionType.AcceptQuest or EInteractionType.CompleteQuest
            or EInteractionType.SinglePlayerDuty or EInteractionType.PurchaseItem or EInteractionType.UnlockTaxiStand
            ? StandingSpot.Farthest
            : 2f;

    internal sealed record Task(uint TerritoryId, Vector3? Position, uint? DataId, float Range = 0, bool Walk = false,
        uint? Leader = null, bool OnFoot = false, uint[]? AnyOf = null, float StopWithin = 0, bool Redo = false,
        bool StayInZone = false, float StandWithin = StandingSpot.Farthest, float KeepBehind = 0,
        bool NeedsIcon = false, bool Fight = false, bool AnyHeight = false, bool Grounded = false) : ITask
    {
        public bool ShouldRedoOnInterrupt() => Redo;

        public override string ToString() => AnyOf != null
            ? $"Travel(nearest of {AnyOf.Length})"
            : $"Travel({TerritoryData.GetNameAndId(TerritoryId)})";
    }

    internal sealed class Executor(MappingTheRealmIpc mappingTheRealm, IClientState clientState,
        ICondition condition, IObjectTable objectTable, GameFunctions gameFunctions,
        ILogger<Executor> logger)
        : TaskExecutor<Task>, IStoppable, IDebugStateProvider
    {
        private static readonly TimeSpan SpotWait = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan StandStill = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan TargetWait = TimeSpan.FromSeconds(30);
        private static readonly MappingTheRealmIpc.MovementOptions WalkOptions = new() { UseMount = false, UseSprint = false };
        // A teleport takes away a society's quest mount (2178); carrying blocks teleports (5204).
        internal static readonly MappingTheRealmIpc.MovementOptions QuestMountOptions = new()
        {
            UseMount = true,
            UseAetherytes = false,
            UseAethernet = false,
            UseWarps = false,
            UseChocoboPorter = false,
        };
        internal static readonly MappingTheRealmIpc.MovementOptions CarryOptions = new()
        {
            UseMount = false,
            UseSprint = false,
            UseAetherytes = false,
            UseAethernet = false,
            UseWarps = false,
            UseChocoboPorter = false,
        };
        // A teleport leaves the area where a quest's borrowed outfit lasts (4403).
        internal static readonly MappingTheRealmIpc.MovementOptions GuiseOptions = new()
        {
            UseAetherytes = false,
            UseAethernet = false,
            UseWarps = false,
            UseChocoboPorter = false,
            StayInZone = true,
        };
        private const uint VesperBayTicket = 30362;
        internal static readonly Vector3 VesperBay = new(-408.92343f, 23.167036f, -351.16223f);

        private Route? _route;
        private Route? _walk;
        private DateTime _walkSince;
        private int _walkFails;
        private Task<(uint TerritoryId, Vector3 Position)[]>? _spots;
        private Vector3? _stoodAt;
        private DateTime _stoodSince;
        private bool _started;
        private uint _zone;
        private bool _byPosition;
        private bool _escort;
        private bool _escortTried;
        private DateTime? _catchUpSince;
        private bool _pace;
        private (float Min, float Max) _range;
        private Vector3? _leaderAt;
        private DateTime _leaderMoved;
        private bool _waiting;
        private DateTime _readyAfter;
        private bool _following;
        private bool _ticketTried;
        private bool _onTicket;
        private bool _standTried;
        private bool _standing;
        private bool _needsJumps;
        private bool _withoutJumps;
        private bool _mayJump;
        private Route? _jumps;
        private DateTime? _leftOpening;
        private DateTime? _missingSince;

        protected override bool Start()
        {
            _route = null;
            _started = false;
            _following = false;
            _walk = null;
            _walkFails = 0;
            _ticketTried = false;
            _standTried = false;
            _needsJumps = false;
            _mayJump = !Task.Fight;
            _jumps = null;
            _leaderAt = null;
            _stoodAt = null;
            _spots = null;
            _missingSince = null;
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
            _pace = Task.KeepBehind > 0 ||
                Task is { Walk: true, Leader: { } leader, Position: { } goal } && _zone == Task.TerritoryId &&
                gameFunctions.FindObjectByDataId(leader) is { } npc && Vector3.Distance(npc.Position, goal) > 8;
            if (_pace)
                logger.LogInformation("Walking behind {Leader}", Task.Leader);

            if (!mappingTheRealm.IsReady())
                throw NeedsPlayerException.PluginMissing("MappingTheRealm", _LE("travel between zones"));

            // A route from a stopped run can still be moving.
            mappingTheRealm.Stop();
            if (Task is { DataId: { } id, Position: not null })
                _spots = mappingTheRealm.GetLocations(id);
            Restart(TimeSpan.Zero);
            return true;
        }

        private string Call => mappingTheRealm.LastCall;

        // By id MappingTheRealm goes to the first spot it knows, not where the NPC or object stands during the quest (4358).
        private bool UseId => Task.DataId != null && !_byPosition &&
            (Task.Position is not { } spot ||
             _spots is { IsCompletedSuccessfully: true } known && IsOnlySpot(known.Result, Task.TerritoryId, spot));

        internal static bool IsOnlySpot((uint TerritoryId, Vector3 Position)[] known, uint zone, Vector3 at) =>
            known.Where(x => x.TerritoryId == zone).ToArray() is [var only] && Vector3.Distance(only.Position, at) <= 1;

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
            WalksAlong(Vector3.Distance(target.Position, player.Position), Vector3.Distance(target.Position, spot),
                Task.NeedsIcon && target.ObjectKind == ObjectKind.EventNpc && !GameFunctions.HasIcon(target));

        // A guide only gets its quest icon at the goal, other NPCs can stand up to 9 off their spot (4358, 5199).
        internal static bool WalksAlong(float toPlayer, float toSpot, bool lacksIcon) =>
            toPlayer < 10 && toSpot > (lacksIcon ? 3 : 10);

        private bool Followed(uint id) =>
            gameFunctions.FindObjectByDataId(id) is not { } target || objectTable[0] is not { } player ||
            Vector3.Distance(target.Position, player.Position) < 10;

        private void Restart(TimeSpan settle)
        {
            _route = null;
            _started = false;
            _onTicket = false;
            _standing = false;
            _withoutJumps = false;
            _waiting = true;
            _readyAfter = DateTime.Now + settle;
        }

        // A route started while the ground mesh is still building can fail.
        private void TryGo()
        {
            if (DateTime.Now < _readyAfter || mappingTheRealm.IsMeshBuilding() ||
                _spots is { IsCompleted: false } && DateTime.Now - _readyAfter < SpotWait || _needsJumps && AwaitsJumps())
                return;
            // There is no route out of a duty (261, 1640).
            if (WaitsInDuty(condition[ConditionFlag.BoundByDuty], clientState.TerritoryType == Task.TerritoryId))
            {
                if (FieldZone.CanLeave(clientState.TerritoryType, condition[ConditionFlag.InCombat]))
                {
                    logger.LogInformation("Leaving {Zone}, the next step is in {Target}", clientState.TerritoryType, Task.TerritoryId);
                    EventFramework.LeaveCurrentContent(forced: false);
                    _readyAfter = DateTime.Now.AddSeconds(5);
                }
                return;
            }

            _waiting = false;
            if (Task.AnyOf is { } targets)
            {
                _route = mappingTheRealm.TravelToNearest(targets);
                return;
            }

            bool questMount = OnQuestMount;
            bool here = clientState.TerritoryType == Task.TerritoryId;
            if (!here)
                mappingTheRealm.BuildZone(Task.TerritoryId);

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
                _onTicket = true;
                logger.LogInformation("Using a Vesper Bay aetheryte ticket");
                _route = mappingTheRealm.TravelToVesperBay();
                return;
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
                _leaderMoved = DateTime.Now;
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
                options = MappingTheRealmIpc.WithoutFlight(QuestMountOptions, Task.Grounded || !gameFunctions.CanFly(GameFunctions.GetMountId()));
            else if (WalksCarrying(here, gameFunctions.IsMountOrSprintBlocked()))
                options = CarryOptions;
            else if (KeepsGuise(here, gameFunctions.HasStatus(EStatus.Guise), Task.Walk))
                options = GuiseOptions;
            // Follow steps fail when you outrun the NPC.
            else if (Task.Walk && here)
                options = WalkOptions;
            if (HasCompany(Task, _escort) || !_mayJump)
                options = (options ?? new()) with { UseJumps = false };
            _withoutJumps = options?.UseJumps == false;
            if (Task.StayInZone)
                options = (options ?? new()) with { UseAetherytes = false, UseWarps = false, UseChocoboPorter = false, StayInZone = here };
            if (FloorRange(Task, _escort) is > 0 and var floorRange)
                options = (options ?? new()) with { MaxGroundSnapDistance = floorRange };
            if (!_standTried && !_escort && Stands(Task, _withoutJumps, questMount))
            {
                _standTried = true;
                _standing = true;
                if (here && StandsBeside())
                {
                    _route = Route.CompletedTask;
                    return;
                }

                logger.LogInformation("Going to a spot near {DataId}", Task.DataId);
                _route = mappingTheRealm.TravelBeside(Task.TerritoryId, Task.Position!.Value, Task.DataId!.Value, Spots, options, questMount);
                return;
            }

            // With a position MappingTheRealm only looks for the id on the way.
            _route = _escort
                ? mappingTheRealm.Travel(Task.TerritoryId, Task.Position, null, options: options, keepMount: questMount)
                : Task is { DataId: null, Range: > 0, Position: { } spot }
                ? mappingTheRealm.TravelNear(Task.TerritoryId, spot, Task.Range, withHeight: !Task.AnyHeight, options, questMount)
                : mappingTheRealm.Travel(Task.TerritoryId, UseId ? null : Task.Position, Task.DataId, Task.Range, options, questMount);
        }

        // MappingTheRealm walks a zone before its jumps are known, and then finds no route that needs one.
        private bool AwaitsJumps()
        {
            if (!mappingTheRealm.LacksJumps())
                return false;
            if (mappingTheRealm.GetMeshBuild() != null)
                return true;

            _jumps ??= mappingTheRealm.BuildJumps();
            return !_jumps.IsCompleted;
        }

        // A drop leaves the NPC behind.
        internal static bool HasCompany(Task task, bool escort) => escort || task.Walk && (task.Leader != null || task.StayInZone);

        // The game's own spots can hang above the ground or a cut-off ledge (3461, 98).
        // Someone who walks along is led to a trigger area, and its marker can be 15 y below the ground (4838, 4313, 4444).
        internal static float FloorRange(Task task, bool escort) =>
            escort ? 16 : task is { DataId: null, Position: not null, Range: 0 } ? 10 : 0;

        // MappingTheRealm measures the way to a spot with jumps, also when the trip can't use them.
        // The walk to a spot ends the ride, and items and actions still need a society's quest mount (3061).
        internal static bool Stands(Task task, bool withoutJumps = false, bool questMount = false) =>
            !withoutJumps && (!questMount || task.StandWithin >= StandingSpot.Farthest) &&
            task is { DataId: >= 1_000_000 and < 2_000_000, Position: not null, Range: 0, Walk: false };

        private bool StandsBeside() =>
            !condition[ConditionFlag.Mounted] && objectTable[0] is { } player &&
            gameFunctions.FindObjectByDataId(Task.DataId!.Value) is { } npc &&
            StandingSpot.InReach(npc.Position, player.Position, Task.StandWithin);

        private Vector3[] Spots()
        {
            if (clientState.TerritoryType != Task.TerritoryId || objectTable[0]?.Position is not { } here || Goal is not { } npc ||
                Vector3.Distance(here, npc) > StandingSpot.LookRange)
                return [];
            return StandingSpot.Around(npc, here, StandingSpot.Others(objectTable, here), mappingTheRealm.GetFloor,
                spot => StandingSpot.Sees(spot, npc), spot => StandingSpot.CanLand(spot, here), Task.StandWithin);
        }

        // Passing the NPC fails the step, and a resting one waits until the player is close (4798).
        internal static (float Min, float Max) FollowRange(bool resting, float behind) =>
            behind > 5 ? (behind - 10, behind) : resting ? (1.8f, 2) : (3, 5);

        // The goal only counts once the guide has finished its walk (4288).
        internal static bool LeaderDone(float gap, bool resting, float behind) => gap <= 8 && (resting || behind is 0 or > 5);

        // An NPC that lost the player jumps back to its start, turns invisible or stays put.
        internal static bool LostLeader(bool loaded, float jump, TimeSpan still) =>
            jump > 20 || still > TimeSpan.FromSeconds(loaded ? 60 : 10);

        private ETaskResult Pace(Vector3 goal, IGameObject leader)
        {
            Vector3 npc = leader.Position;
            if (_leaderAt is not { } last || Vector3.Distance(last, npc) > 0.5f)
            {
                _leaderAt = npc;
                _leaderMoved = DateTime.Now;
            }

            bool resting = DateTime.Now - _leaderMoved > TimeSpan.FromSeconds(2);
            if (LeaderDone(Vector3.Distance(npc, goal), resting, Task.KeepBehind))
            {
                mappingTheRealm.Stop();
                return ETaskResult.TaskComplete;
            }

            if (_walk is { IsFaulted: true } failed)
            {
                if (!EzThrottler.Throttle("Travel.WalkBehind", 1000))
                    return ETaskResult.StillRunning;

                string reason = failed.Exception!.GetBaseException().Message;
                if (DateTime.Now - _walkSince > TimeSpan.FromSeconds(10))
                    _walkFails = 0;
                if (++_walkFails >= 3)
                    throw new TaskException(_LE("MappingTheRealm couldn't walk behind the NPC: {0}", reason));
                logger.LogWarning("MappingTheRealm couldn't walk behind {Leader}, trying again: {Reason}", Task.Leader, reason);
            }

            (float Min, float Max) range = FollowRange(resting, Task.KeepBehind);
            if (_walk is not { IsCompleted: false } || range != _range)
            {
                _range = range;
                _walkSince = DateTime.Now;
                _walk = mappingTheRealm.Follow(leader.GameObjectId, range.Min, range.Max);
            }

            return ETaskResult.StillRunning;
        }

        private ETaskResult FollowLeader()
        {
            Vector3 goal = Task.Position!.Value;
            IGameObject? npc = gameFunctions.FindObjectByDataId(Task.Leader!.Value);
            float jump = npc != null && _leaderAt is { } last ? Vector3.Distance(last, npc.Position) : 0;
            // Some guides vanish or reappear elsewhere as soon as they are done (4885).
            if (_leaderAt is { } seen && Vector3.Distance(seen, goal) <= 8 && (npc == null || jump > 20))
            {
                mappingTheRealm.Stop();
                return ETaskResult.TaskComplete;
            }

            if (Task.KeepBehind > 0 && (npc == null || Vector3.Distance(npc.Position, goal) > 8) &&
                LostLeader(npc != null, jump, DateTime.Now - _leaderMoved))
            {
                logger.LogWarning("Lost {Leader} (at {Position}, jumped {Jump:F1} y), starting over", Task.Leader, npc?.Position, jump);
                mappingTheRealm.Stop();
                return ETaskResult.RestartSequence;
            }

            return npc != null ? Pace(goal, npc) : ETaskResult.StillRunning;
        }

        internal static bool UsesVesperTicket(uint targetZone, Vector3? target, uint currentZone) =>
            currentZone is not (140 or 212) && // Western Thanalan, The Waking Sands
            (targetZone == 212 || targetZone == 140 && target is { } at && Vector3.Distance(at, VesperBay) < 200);

        private static unsafe bool HasTicket() =>
            InventoryManager.Instance()->GetInventoryItemCount(VesperBayTicket) > 0;

        internal static bool KeepsGuise(bool inStepZone, bool guised, bool walk) => inStepZone && guised && !walk;

        internal static bool WalksCarrying(bool inStepZone, bool mountBlocked) => inStepZone && mountBlocked;

        internal static bool KeepsRoute(bool routeOpen, bool pathing) => routeOpen && pathing;

        internal static bool LeftOpening(uint target, uint here) => target != here && QuestFunctions.IsOpeningZone(target);

        private Vector3? Goal => GoalOf(_escort,
            Task.DataId is { } id ? gameFunctions.FindObjectByDataId(id)?.Position : null, Task.Position);

        // A follower is always beside the player, so reaching them says nothing about the step's spot (4934).
        internal static Vector3? GoalOf(bool escort, Vector3? target, Vector3? spot) =>
            escort ? spot ?? target : target ?? spot;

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
                if (KeepsRoute(_route is { IsCompleted: false }, mappingTheRealm.IsOwnRouteRunning()))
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

            if (mappingTheRealm.IsOwnRouteRunning())
            {
                _started = true;
                return ETaskResult.StillRunning;
            }

            if (_route is not { IsCompleted: true })
                return ETaskResult.StillRunning;

            if (_onTicket && !_route.IsCanceled)
            {
                if (_route.Exception?.GetBaseException() is { } refused)
                    logger.LogWarning("Couldn't use the Vesper Bay ticket, travelling normally: {Reason}", refused.Message);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_standing && _route.IsCompletedSuccessfully && gameFunctions.FindObjectByDataId(Task.DataId!.Value) == null)
            {
                _missingSince ??= DateTime.Now;
                if (AwaitTarget(here: false, DateTime.Now - _missingSince.Value) == null)
                    Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            // Some targets have no known location; only the step's position works for them (1516).
            if (_route is { IsFaulted: true } byId && UseId && Task.Position != null &&
                string.Equals(MappingTheRealmIpc.FailureCode(byId.Exception), MappingTheRealmIpc.UnknownLocation, StringComparison.Ordinal))
            {
                logger.LogInformation("MappingTheRealm couldn't route to {DataId} ({Reason}), trying the step's position",
                    Task.DataId, byId.Exception!.GetBaseException().Message);
                _byPosition = true;
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_route is { IsFaulted: true } missing && Task.DataId is { } target && _zone == Task.TerritoryId &&
                string.Equals(MappingTheRealmIpc.FailureCode(missing.Exception), MappingTheRealmIpc.TargetNotLoaded, StringComparison.Ordinal))
            {
                if (_missingSince == null)
                    logger.LogInformation("Arrived, but {DataId} isn't there yet, waiting for it", target);
                _missingSince ??= DateTime.Now;
                if (AwaitTarget(gameFunctions.FindObjectByDataId(target)?.IsTargetable == true, DateTime.Now - _missingSince.Value) is { } result)
                    return result;
            }

            if (_route is { IsFaulted: true } walled && !_mayJump &&
                string.Equals(MappingTheRealmIpc.FailureCode(walled.Exception), MappingTheRealmIpc.NoRoute, StringComparison.Ordinal))
            {
                _mayJump = true;
                logger.LogInformation("No way to the fight without jumps, allowing them: {Reason}", walled.Exception!.GetBaseException().Message);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_route is { IsFaulted: true } unreached && !_needsJumps && !_withoutJumps &&
                string.Equals(MappingTheRealmIpc.FailureCode(unreached.Exception), MappingTheRealmIpc.NoRoute, StringComparison.Ordinal) && mappingTheRealm.LacksJumps())
            {
                _needsJumps = true;
                if (_standing)
                    _standTried = false;
                logger.LogInformation("No route without this zone's jumps, waiting for them: {Reason}", unreached.Exception!.GetBaseException().Message);
                Restart(TimeSpan.Zero);
                return ETaskResult.StillRunning;
            }

            if (_route is { IsFaulted: true } faulted)
                throw new TaskException(_LE("MappingTheRealm couldn't reach {0} ({1}): {2}", TerritoryData.GetNameAndId(Task.TerritoryId),
                    Call, faulted.Exception!.GetBaseException().Message), faulted.Exception.GetBaseException());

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

        internal static ETaskResult? AwaitTarget(bool here, TimeSpan waited) =>
            here ? ETaskResult.TaskComplete : waited < TargetWait ? ETaskResult.StillRunning : null;

        internal static bool GetsOff(bool onFoot, bool mounted, bool inStepZone, bool questMount) =>
            onFoot && mounted && inStepZone && !questMount;

        private void LogArrival()
        {
            if (Task.AnyHeight || Goal is not { } goal || objectTable[0]?.Position is not { } here || clientState.TerritoryType != Task.TerritoryId)
                return;

            float across = Vector2.Distance(new(here.X, here.Z), new(goal.X, goal.Z));
            float height = MathF.Abs(here.Y - goal.Y);
            if (height > 5 || across > 10)
                logger.LogWarning("MappingTheRealm finished {Across:F1} y across and {Height:F1} y above/below the target", across, height);
        }

        public string? GetDebugState() =>
            (_route ?? _walk) is not { IsCompleted: false } ? null
            : _following && !mappingTheRealm.WaitsForOthers() ? _L("Following the NPC")
            : mappingTheRealm.RouteText();

        public void StopNow()
        {
            if (_route != null || _walk != null)
                mappingTheRealm.Stop();
        }

        internal static bool BeforeRoute(bool started, bool following) => !started && !following;

        // Fighting back takes away the quest mount the next step needs (3061).
        public override bool ShouldInterruptOnDamage() => BeforeRoute(_started, _following) && !OnQuestMount;

        // MappingTheRealm doesn't retry a route a fight broke; on a quest mount the fight's dismount loses the mount (3061).
        internal static bool FightBrokeRoute(bool faulted, bool inCombat, bool questMount) => faulted && inCombat && !questMount;

        public override bool WasInterrupted() =>
            (BeforeRoute(_started, _following) && !OnQuestMount && (condition[ConditionFlag.InCombat] || base.WasInterrupted())) ||
            FightBrokeRoute(_route is { IsFaulted: true }, condition[ConditionFlag.InCombat], OnQuestMount) ||
            StandsInFight();

        // MappingTheRealm waits for combat to end before it teleports, however long that takes.
        private bool StandsInFight()
        {
            if (objectTable[0]?.Position is not { } here || _stoodAt is not { } spot || Vector3.Distance(here, spot) > 0.5f ||
                !condition[ConditionFlag.InCombat] ||
                condition.Any(ConditionFlag.Casting, ConditionFlag.Casting87, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51))
            {
                _stoodAt = objectTable[0]?.Position;
                _stoodSince = DateTime.Now;
                return false;
            }

            return FightsBack(_started, _following, OnQuestMount, DateTime.Now - _stoodSince);
        }

        internal static bool FightsBack(bool started, bool following, bool questMount, TimeSpan stood) =>
            started && !following && !questMount && stood >= StandStill;
    }
}
