using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Questionable.Controller.Steps.Shared;

namespace Questionable.Controller.Steps.Common;

internal static class AttuneNearby
{
    internal const float Range = 50;
    internal const float CurrentRange = 150;
    internal const float LongestWalk = 300;
    private const int PorterLevel = 10;
    private static readonly TimeSpan SkipAfterFailure = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SkipWhenFar = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PorterWait = TimeSpan.FromSeconds(5);
    private static readonly Dictionary<uint, DateTime> Failed = [];
    
    internal enum EKind : byte
    {
        Aetheryte = 0,
        AethernetShard = 1,
        AetherCurrent = 2,
        Porter = 3,
    }

    internal readonly record struct Spot(EKind Kind, uint DataId, uint UnlockId, Vector3 Position);

    // Steps that follow or wait for someone, or hand over control, must not walk off.
    internal static bool Allowed(QuestSequence sequence, QuestStep step) =>
        !Travel.Follows(step) && !Travel.Escorts(sequence) && step.Action?.RequiresMount() != true &&
        step.InteractionType is not (EInteractionType.WalkTo or
            EInteractionType.Jump or EInteractionType.WaitForNpcAtPosition or EInteractionType.WaitForObjectAtPosition or
            EInteractionType.WaitForManualProgress or EInteractionType.Instruction or EInteractionType.Snipe or EInteractionType.Duty or
            EInteractionType.SinglePlayerDuty or EInteractionType.Dive or EInteractionType.AttuneAetheryte or
            EInteractionType.AttuneAethernetShard or EInteractionType.AttuneAetherCurrent or EInteractionType.UnlockTaxiStand);

    internal static List<Spot> Missing(
        IEnumerable<(byte Kind, uint DataId, uint UnlockId, Vector3 Position, bool Unlocked, bool Available)> unlocks,
        bool withCurrents, bool withPorters, Func<uint, bool> skipped) =>
    [
        .. unlocks.Where(x => !x.Unlocked && x.Available && Enum.IsDefined((EKind)x.Kind) && !skipped(x.DataId))
            .Select(x => new Spot((EKind)x.Kind, x.DataId, x.UnlockId, x.Position))
            .Where(x => (withCurrents || x.Kind != EKind.AetherCurrent) && (withPorters || x.Kind != EKind.Porter) &&
                        (x.Kind is not (EKind.Aetheryte or EKind.AethernetShard) || Enum.IsDefined((EAetheryteLocation)x.DataId))),
    ];

    internal static List<Spot> Pick(IEnumerable<Spot> missing, Vector3 player) =>
    [
        .. missing.Where(x => Vector3.Distance(x.Position, player) <= (x.Kind == EKind.AetherCurrent ? CurrentRange : Range))
            .OrderBy(x => Vector3.Distance(x.Position, player))
            .DistinctBy(x => x.DataId),
    ];

    internal static IEnumerable<Spot> OnArrival(IEnumerable<Spot> missing, Vector3 target) =>
        missing.Where(x => x.Kind is EKind.Aetheryte or EKind.Porter)
            .OrderBy(x => Vector3.Distance(x.Position, target))
            .DistinctBy(x => x.Kind);

    internal static bool LeadsToTarget(Spot spot, Vector3 player, Vector3 target) =>
        Vector3.Distance(spot.Position, target) < Vector3.Distance(player, target);

    // MappingTheRealm can find no way off a landing and teleport out of the zone instead (528).
    internal static bool ComesFirst(Spot spot, Vector3 player, QuestStep step, uint zone, bool firstStepHere) =>
        !firstStepHere || step.TerritoryId != zone ||
        (step.Position is { } target && Vector3.Distance(player, spot.Position) < Vector3.Distance(player, target));

    // Without the zone's jumps MappingTheRealm can miss the only way there.
    internal static bool IsTooFar(float? walk, bool lacksJumps) => walk is { } yalms ? yalms > LongestWalk : !lacksJumps;

    // A failed attempt skips its whole group, so an aether current out of reach (2550) must not take the others with it.
    internal static List<Spot> NextGroup(List<Spot> spots) =>
        spots.Exists(x => x.Kind != EKind.AetherCurrent) ? [.. spots.Where(x => x.Kind != EKind.AetherCurrent)] : [.. spots.Take(1)];

    internal static IEnumerable<ushort> ZonesToFinish(IQuestInfo next, uint zone) =>
        QuestData.AetherCurrentZoneQuests
            .Where(x => x.Key == zone || (next.IsMainScenarioQuest && next.PreviousQuests.Any(y => x.Value.Contains(y.QuestId.Value))))
            .Select(x => x.Key);

    // Some story stages have the chocobokeep standing there without letting you talk to it (4384).
    internal static bool GivesUpOn(Interact.Task task, TimeSpan waited) =>
        task is { Quest: null, TaxiStandId: not null } && waited >= PorterWait;

    internal static void SkipForNow(uint dataId) => Failed[dataId] = DateTime.Now + SkipAfterFailure;

    internal static bool IsSkipped(uint dataId, DateTime now) => Failed.TryGetValue(dataId, out DateTime until) && now < until;

    private static unsafe int PlayerLevel() => PlayerState.Instance()->CurrentLevel;

    internal sealed class Factory(
        IObjectTable objectTable,
        IClientState clientState,
        ICondition condition,
        Configuration configuration,
        GameFunctions gameFunctions,
        TerritoryData territoryData,
        MappingTheRealmIpc mappingTheRealm,
        AetherCurrentData aetherCurrents,
        QuestFunctions questFunctions,
        QuestPriorityManager priorityManager,
        ILogger<Factory> logger) : ITaskFactory
    {
        private uint _lastZone;
        private QuestStep? _firstStep;
        private bool _arrived;

        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            uint zone = clientState.TerritoryType;
            if (zone != _lastZone)
                (_lastZone, _firstStep, _arrived) = (zone, step, true);
            if (!Allowed(sequence, step) || objectTable[0] is not { } player || condition[ConditionFlag.InCombat] ||
                territoryData.IsDutyInstance(zone) || gameFunctions.IsQuestMount(GameFunctions.GetMountId()) ||
                gameFunctions.IsMountOrSprintBlocked())
                return [];

            bool withCurrents = !configuration.Advanced.SkipAetherCurrents, withPorters = PlayerLevel() >= PorterLevel;
            bool first = ReferenceEquals(step, _firstStep);
            List<Spot> missing = Missing(mappingTheRealm.GetUnlocks(zone), withCurrents, withPorters, x => IsSkipped(x, DateTime.Now));
            List<Spot> spots = Pick(missing, player.Position);
            if (_arrived && step.TerritoryId == zone && step.Position is { } target)
            {
                List<Spot> arrival = [.. OnArrival(missing, target)];
                spots.AddRange(arrival.Where(x => LeadsToTarget(x, player.Position, target) && spots.TrueForAll(y => y.DataId != x.DataId)));
                _arrived = first || arrival.Exists(x => !LeadsToTarget(x, player.Position, target));
            }

            spots.RemoveAll(x => !ComesFirst(x, player.Position, step, zone, first));
            spots = NextGroup(spots);
            uint spotZone = zone;
            bool leftovers = false;
            if (spots.Count == 0 && withCurrents &&
                BetweenQuests.CanDetour(quest, step, questFunctions, condition, gameFunctions, priorityManager) &&
                LeftoverCurrent(quest, zone, player.Position) is { } leftover)
                (spotZone, spots, leftovers) = (leftover.Zone, [leftover.Spot], true);
            if (spots.Count == 0)
                return [];

            logger.LogInformation("Attuning {Count} on the way: {Spots}", spots.Count, string.Join(", ", spots.Select(x => $"{x.Kind} {x.DataId}")));
            return
            [
                .. spots.Where(x => x.Kind == EKind.AetherCurrent && !leftovers).Select(x => new CheckWalk(x.DataId, x.Position)),
                .. spots.SelectMany(x => (ITask[])
                [
                    new Travel.Task(spotZone, x.Position, x.DataId, StayInZone: !leftovers),
                    x.Kind switch
                    {
                        EKind.Aetheryte => new Aetheryte.Attune((EAetheryteLocation)x.DataId, null),
                        EKind.AethernetShard => new AethernetShard.Attune((EAetheryteLocation)x.DataId),
                        EKind.AetherCurrent => new AetherCurrent.Attune(x.DataId, x.UnlockId),
                        _ => new Interact.Task(x.DataId, null, EInteractionType.UnlockTaxiStand, SkipMarkerCheck: true, TaxiStandId: x.UnlockId),
                    },
                ]),
                new Done([.. spots.Select(x => x.DataId)]),
            ];
        }

        private (uint Zone, Spot Spot)? LeftoverCurrent(Quest quest, uint zone, Vector3 player)
        {
            foreach (ushort id in ZonesToFinish(quest.Info, zone))
            {
                AetherCurrentId zoneId = new(id);
                if (questFunctions.IsQuestLocked(zoneId).isLocked)
                    continue;

                IReadOnlyList<uint> missing = questFunctions.GetMissingAetherCurrents(zoneId);
                List<AetherCurrentData.Spot> left = [.. aetherCurrents.Spots(id).Where(x => missing.Contains(x.Id) && !IsSkipped(x.DataId, DateTime.Now))];
                if (left.Count == 0)
                    continue;

                AetherCurrentData.Spot next = id == zone ? left.MinBy(x => Vector3.Distance(x.Position, player)) : left[0];
                return (id, new(EKind.AetherCurrent, next.DataId, next.Id, next.Position));
            }

            return null;
        }
    }

    internal sealed record CheckWalk(uint DataId, Vector3 Position) : ITask
    {
        public override string ToString() => $"CheckWalk({DataId})";
    }

    internal sealed class CheckWalkExecutor(MappingTheRealmIpc mappingTheRealm, IObjectTable objectTable, ILogger<CheckWalkExecutor> logger)
        : TaskExecutor<CheckWalk>
    {
        private Task<float?>? _walk;

        protected override bool Start()
        {
            _walk = objectTable[0] is { } player ? mappingTheRealm.GetWalk(player.Position, Task.Position) : null;
            return _walk != null;
        }

        public override ETaskResult Update()
        {
            if (_walk is not { IsCompleted: true })
                return ETaskResult.StillRunning;

            float? walk = _walk.GetAwaiter().GetResult();
            if (!IsTooFar(walk, mappingTheRealm.LacksJumps()))
                return ETaskResult.TaskComplete;

            logger.LogInformation("Leaving {DataId} for later, the walk there is {Walk} yalms", Task.DataId, walk);
            Failed[Task.DataId] = DateTime.Now + SkipWhenFar;
            return ETaskResult.RetryStep;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed record Done(uint[] DataIds) : IOptionalGroupEnd
    {
        public bool RetryStep => true;

        public void OnFailed(Exception exception)
        {
            foreach (uint id in DataIds)
                SkipForNow(id);
            Svc.Log.Warning(exception, "Attuning nearby failed; skipping these for {Minutes} minutes", SkipAfterFailure.TotalMinutes);
        }

        public override string ToString() => "AttuneNearbyDone";
    }

    internal sealed class DoneExecutor : TaskExecutor<Done>
    {
        protected override bool Start() => true;
        public override ETaskResult Update() => ETaskResult.TaskComplete;
        public override bool ShouldInterruptOnDamage() => false;
    }
}
