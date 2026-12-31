using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using BattleNpcSubKind = Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class CombatController : IDisposable
{
    public enum EStatus
    {
        NotStarted,
        InCombat,
        Moving,
        Complete
    }

    private const float MaxTargetRange = 55f;
    private const float MaxNameplateRange = 50f;
    private static readonly TimeSpan NoTargetGrace = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AmbushWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SpawnWait = TimeSpan.FromSeconds(4);
    private readonly ChatFunctions _chatFunctions;
    private readonly GameFunctions _gameFunctions;
    private readonly IClientState _clientState;

    private readonly List<ICombatModule> _modules;
    private readonly ICondition _condition;
    private readonly ILogger<CombatController> _logger;
    private readonly MovementController _movementController;
    private readonly IObjectTable _objectTable;
    private readonly QuestFunctions _questFunctions;
    private readonly IFramework _framework;
    private readonly ITargetManager _targetManager;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;

    private CurrentFight? _currentFight;
    private ICombatModule? _pendingCleanup;
    private bool _cleanupFailureLogged;
    private ulong? _lastTargetId;
    private List<byte>? _previousQuestVariables;
    private bool _wasInCombat;
    private DateTime? _noTargetSince;
    private bool _noTargetLogged;

    public CombatController(
        IEnumerable<ICombatModule> combatModules,
        MovementController movementController,
        ITargetManager targetManager,
        IObjectTable objectTable,
        ICondition condition,
        IClientState clientState,
        QuestFunctions questFunctions,
        ChatFunctions chatFunctions,
        GameFunctions gameFunctions,
        IFramework framework,
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        ILogger<CombatController> logger)
    {
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _modules = [.. combatModules];
        _movementController = movementController;
        _targetManager = targetManager;
        _objectTable = objectTable;
        _condition = condition;
        _clientState = clientState;
        _questFunctions = questFunctions;
        _chatFunctions = chatFunctions;
        _gameFunctions = gameFunctions;
        _framework = framework;
        _logger = logger;

        _clientState.TerritoryChanged += OnTerritoryChanged;
    }

    public bool IsRunning => _currentFight != null;
    public bool PlayerFights => _currentFight is { Module: null };

    private static readonly Dictionary<ECombatModule, (string Name, string InternalName)> CombatPlugins = new()
    {
        [ECombatModule.BossMod] = ("Boss Mod", "BossMod"),
        [ECombatModule.WrathCombo] = ("Wrath Combo", "WrathCombo"),
    };

    internal static LocalText CantFightMessage =>
        _LE("This step is a fight, but you're on a crafter or gatherer. Switch to a combat job, then press Start.");

    internal static bool CantFight(Job job) => job is >= Job.CRP and <= Job.FSH;

    internal static LocalText NoModuleMessage(ECombatModule picked) =>
        _LE("{0} is the combat plugin, but it didn't take this fight. Check that it's installed and loaded on the Plugins page.",
            CombatPlugins[picked].Name);

    private void LogNoModule()
    {
        ECombatModule picked = _configuration.General.CombatModule;
        if (!CombatPlugins.TryGetValue(picked, out var plugin))
            return;

        IExposedPlugin? installed = _pluginInterface.InstalledPlugins.FirstOrDefault(x => x.InternalName == plugin.InternalName);
        _logger.LogWarning("Combat plugin {Plugin} didn't take the fight: installed {Installed}, loaded {Loaded}, version {Version}",
            plugin.Name, installed != null, installed?.IsLoaded == true, installed?.Version);
    }
    public bool HasPendingCleanup => _pendingCleanup != null;
    private LocalText? _block;
    public string? BlockReason => _block?.Shown;

    public void Dispose()
    {
        _clientState.TerritoryChanged -= OnTerritoryChanged;
        IpcInvoke.TryOnFrameworkThread(_framework, () => Stop("Dispose"), _logger);
    }

    public bool Start(CombatData combatData)
    {
        Stop("Starting combat");
        if (HasPendingCleanup)
            throw new TaskException(_block!.Value);
        if (combatData.SpawnType == EEnemySpawnType.FinishCombatIfAny && !_condition[ConditionFlag.InCombat])
            return false;
        if (_objectTable[0] is IPlayerCharacter player && CantFight((Job)player.ClassJob.RowId))
            throw new NeedsPlayerException(CantFightMessage);

        ICombatModule? combatModule = _configuration.General.CombatModule == ECombatModule.None ? null : PickModule(combatData);
        _logger.LogInformation("Combat module: {CombatModule}", combatModule?.ToString() ?? "the player");

        // Record cleanup first: a throwing start can still hold resources.
        _pendingCleanup = combatModule;
        try
        {
            if (combatModule != null && !combatModule.Start(combatData))
                throw new TaskException(_LE("{0} refused to start the fight.", combatModule.Name));

            _currentFight = new()
            {
                Module = combatModule,
                Data = combatData,
                StartedAt = DateTime.Now,
                LastDistanceCheck = DateTime.Now
            };
            _wasInCombat =
                combatData.SpawnType is EEnemySpawnType.QuestInterruption or EEnemySpawnType.FinishCombatIfAny;
            _noTargetSince = null;
            _noTargetLogged = false;
            ResetTracking();
            _pendingCleanup = null;
            return true;
        }
        catch
        {
            Stop("Combat startup failed");
            throw;
        }
    }

    private ICombatModule PickModule(CombatData combatData)
    {
        ICombatModule? combatModule = null;
        if (combatData.CombatItemUse != null)
            combatModule = _modules.OfType<ItemUseModule>().FirstOrDefault(x => x.CanHandleFight(combatData));
        // Combat plugins only use job skills, and those don't work from the armor (2639).
        combatModule ??= _modules.OfType<MagitekArmorModule>().FirstOrDefault(x => x.CanHandleFight(combatData));
        combatModule ??= _modules.FirstOrDefault(x => x.CanHandleFight(combatData));
        if (combatModule == null)
        {
            LogNoModule();
            throw new NeedsPlayerException(NoModuleMessage(_configuration.General.CombatModule));
        }

        return combatModule;
    }

    public EStatus Update()
    {
        if (HasPendingCleanup)
            throw new TaskException(_block ?? _LE("Waiting for combat cleanup."));
        if (_currentFight == null)
            return EStatus.Complete;

        try
        {
            _currentFight.Module?.VerifyActive();
            return UpdateCurrentFight();
        }
        catch (Exception e)
        {
            Stop("Combat interrupted");
            if (e is TaskException)
                throw;
            throw new TaskException(_LE("Combat provider failed; quest execution stopped."), e);
        }
    }

    private EStatus UpdateCurrentFight()
    {
        if (_currentFight == null)
            return EStatus.Complete;
        CountKillOfLastTarget();

        if (_movementController.IsPathRunning ||
            _movementController.StartedAt > DateTime.Now.AddSeconds(-1))
            return EStatus.Moving;

        // Combat plugins never attack from a mount (1121).
        if (_currentFight.Rode && _condition[ConditionFlag.Mounted])
        {
            if (EzThrottler.Throttle("Combat.GetOff", 1000))
                _gameFunctions.Unmount();
            return EStatus.Moving;
        }

        if (_currentFight.Data.SpawnType is EEnemySpawnType.OverworldEnemies)
        {
            if (_targetManager.Target != null)
                _lastTargetId = _targetManager.Target?.GameObjectId;
            else
            {
                if (_lastTargetId != null)
                {
                    IGameObject? lastTarget = _objectTable.FirstOrDefault(x => x.GameObjectId == _lastTargetId);
                    if (lastTarget != null)
                    {
                        if (lastTarget.IsDead)
                        {
                            ElementId? elementId = _currentFight.Data.ElementId;
                            QuestProgressInfo? questProgressInfo = elementId != null
                                ? _questFunctions.GetQuestProgressInfo(elementId)
                                : null;

                            if (questProgressInfo != null &&
                                questProgressInfo.Sequence == _currentFight.Data.Sequence &&
                                QuestWorkUtils.HasCompletionFlags(_currentFight.Data.CompletionQuestVariablesFlags) &&
                                QuestWorkUtils.Matches(_currentFight.Data.CompletionQuestVariablesFlags,
                                    questProgressInfo))
                                return EStatus.InCombat;

                            if (questProgressInfo != null &&
                                                                 questProgressInfo.Sequence == _currentFight.Data.Sequence &&
                                                                 _previousQuestVariables != null &&
                                                                 !questProgressInfo.Variables.SequenceEqual(_previousQuestVariables))
                                ResetTracking();
                            else
                                return EStatus.InCombat;
                        }
                    }
                    else
                        _lastTargetId = null;
                }
            }
        }

        if (_currentFight.Module is { } module)
            UpdateTarget(module);

        if (_condition[ConditionFlag.InCombat])
        {
            _wasInCombat = true;
            return EStatus.InCombat;
        }

        if (_wasInCombat)
            return EStatus.Complete;

        bool hasTarget = PlayerFights ? FindNextTarget() != null : _targetManager.Target != null;
        if (NobodyComes(_currentFight.Data.SpawnType, hasTarget, DateTime.Now - _currentFight.StartedAt, IsCounted(_currentFight.Data), PlayerFights))
        {
            _logger.LogInformation("Nothing attacked here, so there is no fight");
            return EStatus.Complete;
        }

        return EStatus.InCombat;
    }

    private void UpdateTarget(ICombatModule module)
    {
        IGameObject? target = _targetManager.Target;
        if (target != null)
        {
            int currentTargetPriority = GetKillPriority(target).Priority;
            IGameObject? nextTarget = FindNextTarget();
            int nextTargetPriority = nextTarget != null ? GetKillPriority(nextTarget).Priority : 0;

            if (nextTarget != null && nextTarget.Equals(target))
            {
                if (!IsMovingOrShouldMove(target))
                    module.Update(target);
            }
            else if (nextTarget != null)
            {
                if (nextTargetPriority > currentTargetPriority || currentTargetPriority == 0)
                    SetTarget(nextTarget);
            }
            else
                SetTarget(target: null);
        }
        else
        {
            IGameObject? nextTarget = FindNextTarget();
            if (nextTarget is { IsDead: false })
            {
                SetTarget(nextTarget);
                _noTargetSince = null;
            }
            else if (_condition[ConditionFlag.InCombat])
                LogNoTarget();
        }
    }

    // An ambush that starts while still riding in is fought as an interruption and never comes back (939).
    // Only some of the objects a quest lists bring an enemy (1235).
    // A player can win before the step starts counting; enemies out in the field may just be further away.
    internal static bool NobodyComes(EEnemySpawnType spawnType, bool hasTarget, TimeSpan waited, bool counted, bool playerFights) =>
        !hasTarget && (counted
            ? waited >= SpawnWait
            : waited >= AmbushWait && (spawnType == EEnemySpawnType.AutoOnEnterArea ||
                                       playerFights && spawnType is not (EEnemySpawnType.OverworldEnemies or EEnemySpawnType.FateEnemies)));

    private bool IsCounted(CombatData data) =>
        data.ElementId is { } id && _questFunctions.GetQuestProgressInfo(id) is { } progress &&
        QuestWorkUtils.Matches(data.CompletionQuestVariablesFlags, progress);

    // A fight that never picks a target leaves no trace otherwise (5220).
    private void LogNoTarget()
    {
        _noTargetSince ??= DateTime.Now;
        if (_noTargetLogged || DateTime.Now - _noTargetSince < NoTargetGrace || _currentFight == null)
            return;

        _noTargetLogged = true;
        Vector3 own = _objectTable[0]?.Position ?? Vector3.Zero;
        List<string> nearby = [.. _objectTable.OfType<IBattleNpc>()
            .Where(x => Vector3.Distance(x.Position, own) < MaxTargetRange)
            .Select(x => Describe(x, own))];
        IEnumerable<uint> wanted = _currentFight.Data.KillEnemyDataIds
            .Concat(_currentFight.Data.ComplexCombatDatas.Select(x => x.DataId));
        _logger.LogWarning("In combat for {Seconds} s with nothing to target; wanted {Wanted}; nearby: {Nearby}",
            (int)NoTargetGrace.TotalSeconds, string.Join(",", wanted), nearby.Count > 0 ? string.Join("; ", nearby) : "none");
    }

    private unsafe string Describe(IBattleNpc npc, Vector3 own)
    {
        GameObject* gameObject = (GameObject*)npc.Address;
        (int priority, string reason) = GetKillPriority(npc);
        return string.Create(CultureInfo.InvariantCulture,
            $"{npc.Name} base {GameFunctions.GetBaseId(npc)} kind {npc.BattleNpcKind} marker {gameObject->NamePlateIconId} fate {gameObject->FateId} targetable {npc.IsTargetable} on me {npc.TargetObjectId == _objectTable[0]?.GameObjectId} {Vector3.Distance(npc.Position, own):0} y: {priority} {reason}");
    }

    private IGameObject? FindNextTarget()
    {
        if (_currentFight == null)
            return null;

        List<ComplexCombatData> complexCombatData = _currentFight.Data.ComplexCombatDatas;
        if (complexCombatData.Count > 0)
        {
            for (int i = 0; i < complexCombatData.Count; ++i)
            {
                if (_currentFight.Data.CompletedComplexDatas.Contains(i))
                    continue;

                ComplexCombatData condition = complexCombatData[i];
                if (condition.RewardItemId != null && condition.RewardItemCount != null)
                {
                    unsafe
                    {
                        InventoryManager* inventoryManager = InventoryManager.Instance();
                        if (inventoryManager->GetInventoryItemCount(condition.RewardItemId.Value) >=
                            condition.RewardItemCount.Value)
                        {
                            _logger.LogInformation(
                                "Complex combat condition fulfilled: itemCount({ItemId}) >= {ItemCount}",
                                condition.RewardItemId, condition.RewardItemCount);
                            _currentFight.Data.CompletedComplexDatas.Add(i);
                            continue;
                        }
                    }
                }

                if (QuestWorkUtils.HasCompletionFlags(condition.CompletionQuestVariablesFlags) &&
                    _currentFight.Data.ElementId is QuestId questId)
                {
                    QuestProgressInfo? questWork = _questFunctions.GetQuestProgressInfo(questId);
                    if (questWork != null &&
                        QuestWorkUtils.Matches(condition.CompletionQuestVariablesFlags, questWork))
                    {
                        _logger.LogInformation("Complex combat condition fulfilled: QuestWork matches");
                        _currentFight.Data.CompletedComplexDatas.Add(i);
                    }
                }
            }
        }

        Vector3? playerPosition = _objectTable[0]?.Position;
        if (playerPosition == null)
            return null;

        return _objectTable.Select(x => new
        {
            GameObject = x,
            GetKillPriority(x).Priority,
            Distance = Vector3.Distance(x.Position, playerPosition.Value)
        })
            .Where(x => x.Priority > 0)
            .OrderBy(x => x.Distance)
            .ThenByDescending(x => x.Priority)
            .Select(x => x.GameObject)
            .FirstOrDefault();
    }

    public unsafe (int Priority, string Reason) GetKillPriority(IGameObject gameObject)
    {
        (int? rawPriority, string reason) = GetRawKillPriority(gameObject);
        if (rawPriority == null)
            return (0, reason);

        if (gameObject is IBattleNpc battleNpc && battleNpc.StatusFlags.HasFlag(StatusFlags.InCombat))
        {
            if (gameObject.TargetObjectId == _objectTable[0]?.GameObjectId)
                return (rawPriority.Value + 150, reason + "/" + "Targeted");

            Hater haters = UIState.Instance()->Hater;
            for (int i = 0; i < haters.HaterCount; ++i)
            {
                HaterInfo hater = haters.Haters[i];
                if (hater.EntityId == gameObject.GameObjectId)
                    return (rawPriority.Value + 125, reason + "/" + "Enmity");
            }
        }

        return (rawPriority.Value, reason);
    }

    private unsafe (int? Priority, string Reason) GetRawKillPriority(IGameObject gameObject)
    {
        if (_currentFight == null)
            return (null, "Not Fighting");

        if (gameObject is IBattleNpc battleNpc)
        {
            if (_currentFight.Module?.CanAttack(battleNpc) == false)
                return (null, "Can't attack");

            if (battleNpc.IsDead)
                return (null, "Dead");

            if (!battleNpc.IsTargetable)
                return (null, "Untargetable");

            List<ComplexCombatData> complexCombatData = _currentFight.Data.ComplexCombatDatas;
            GameObject* gameObjectStruct = (GameObject*)gameObject.Address;
            if (gameObjectStruct->FateId != 0 &&
                gameObject.TargetObjectId != _objectTable[0]?.GameObjectId &&
                _currentFight.Data.SpawnType != EEnemySpawnType.FateEnemies)
                return (null, "FATE mob");

            // The same enemy also roams outside the FATE, where kills don't count.
            if (_currentFight.Data.SpawnType == EEnemySpawnType.FateEnemies && gameObjectStruct->FateId == 0)
                return (0, "Not in FATE");

            Vector3 ownPosition = _objectTable[0]?.Position ?? Vector3.Zero;
            bool expectQuestMarker;
            if (_currentFight.Data.SpawnType == EEnemySpawnType.FinishCombatIfAny)
                expectQuestMarker = false;
            else if (_currentFight.Data.SpawnType == EEnemySpawnType.OverworldEnemies &&
                     Vector3.Distance(ownPosition, battleNpc.Position) >= MaxNameplateRange)
                expectQuestMarker = false;
            else
                expectQuestMarker = true;

            if (complexCombatData.Count > 0)
            {
                for (int i = 0; i < complexCombatData.Count; ++i)
                {
                    if (_currentFight.Data.CompletedComplexDatas.Contains(i))
                        continue;

                    if (expectQuestMarker &&
                        !complexCombatData[i].IgnoreQuestMarker &&
                        gameObjectStruct->NamePlateIconId == 0)
                        continue;

                    if (complexCombatData[i].DataId == GameFunctions.GetBaseId(battleNpc) &&
                        (complexCombatData[i].NameId == null || complexCombatData[i].NameId == battleNpc.NameId))
                    {
                        return (100, "CCD");
                    }
                }
            }
            else
            {
                if ((!expectQuestMarker || gameObjectStruct->NamePlateIconId != 0 || _currentFight.Data.SpawnType == EEnemySpawnType.FateEnemies) &&
                    _currentFight.Data.KillEnemyDataIds.Contains(GameFunctions.GetBaseId(battleNpc)))
                {
                    if (_currentFight.Data.SpawnType == EEnemySpawnType.FateEnemies && !PlayerState.Instance()->IsLevelSynced && EzThrottler.Throttle("lsync", miliseconds: 1000))
                        _chatFunctions.ExecuteCommand("/lsync");
                    return (90, "KED");
                }
            }

            if (battleNpc.BattleNpcKind is BattleNpcSubKind.BNpcPart or BattleNpcSubKind.Combatant)
            {
                if (gameObjectStruct->NamePlateIconId is 60093 or 60732)
                    return (null, "FATE NPC");

                return (0, "Not part of quest");
            }

            return (null, "Wrong BattleNpcKind");
        }

        return (null, "Not BattleNpc");
    }

    private void CountKillOfLastTarget()
    {
        if (_currentFight?.LastTargetId is not { } lastTargetId)
            return;

        if (_objectTable.FirstOrDefault(x => x.GameObjectId == lastTargetId) is not IBattleNpc { IsDead: true } battleNpc ||
            !_currentFight.CountedKills.Add(lastTargetId))
            return;

        List<ComplexCombatData> complexCombatData = _currentFight.Data.ComplexCombatDatas;
        for (int i = 0; i < complexCombatData.Count; ++i)
        {
            ComplexCombatData condition = complexCombatData[i];
            if (!condition.IgnoreQuestMarker || condition.MinimumKillCount is not { } minimumKillCount ||
                _currentFight.Data.CompletedComplexDatas.Contains(i))
                continue;

            if (condition.DataId != GameFunctions.GetBaseId(battleNpc) ||
                (condition.NameId != null && condition.NameId != battleNpc.NameId))
                continue;

            int kills = _currentFight.KillCounts.GetValueOrDefault(i) + 1;
            _currentFight.KillCounts[i] = kills;
            _logger.LogInformation("Killed {DataId} ({Kills}/{MinimumKillCount})", condition.DataId, kills,
                minimumKillCount);
            if (kills >= minimumKillCount)
            {
                _logger.LogInformation("Complex combat condition fulfilled: killed {Kills}x {DataId}", kills,
                    condition.DataId);
                _currentFight.Data.CompletedComplexDatas.Add(i);
            }

            return;
        }
    }

    private void SetTarget(IGameObject? target)
    {
        if (target == null)
        {
            if (_targetManager.Target != null)
            {
                _logger.LogInformation("Clearing target");
                _targetManager.Target = null;
            }

            return;
        }

        Vector3? playerPosition = _objectTable[0]?.Position;
        if (playerPosition == null)
            return;

        float distance = Vector3.Distance(playerPosition.Value, target.Position);
        if (distance > MaxTargetRange)
        {
            _logger.LogInformation("Moving to target, distance: {Distance:N2}", distance);
            MoveToTarget(target);
        }
        else
        {
            _logger.LogInformation("Setting target to {TargetName} ({TargetId:X8})", target.Name.ToString(),
                target.GameObjectId);
            _targetManager.Target = target;
            if (_currentFight != null)
                _currentFight.LastTargetId = target.GameObjectId;
            MoveToTarget(target);
        }
    }

    private bool IsMovingOrShouldMove(IGameObject gameObject)
    {
        if (_movementController.IsPathRunning)
            return true;

        if (DateTime.Now > _currentFight!.LastDistanceCheck.AddSeconds(10))
        {
            MoveToTarget(gameObject);
            _currentFight!.LastDistanceCheck = DateTime.Now;
            return true;
        }

        return false;
    }

    // Boss Mod only plans 30y around the player (1122), but all of a FATE, where a route of ours fights its movement and fails (1204).
    internal static float ModuleRange(bool fate) => fate ? MaxTargetRange : 30f;

    internal static bool ModuleWalks(bool movesPlayer, bool fate, float distance) => movesPlayer && distance <= ModuleRange(fate);

    // Already mounted here means a quest's own mount, which must stay.
    internal static bool MayRide(bool inCombat, bool mounted, bool mountBlocked) => !inCombat && !mounted && !mountBlocked;

    private void MoveToTarget(IGameObject gameObject)
    {
        IGameObject? player = _objectTable[0];
        if (player == null)
            return;

        float hitboxOffset = player.HitboxRadius + gameObject.HitboxRadius;
        float actualDistance = Vector3.Distance(player.Position, gameObject.Position);
        bool movesPlayer = _currentFight?.Module?.MovesPlayer == true;
        bool fate = _currentFight?.Data.SpawnType == EEnemySpawnType.FateEnemies;
        if (ModuleWalks(movesPlayer, fate, actualDistance))
            return;

        bool inArmor = _currentFight?.Module is MagitekArmorModule;
        float maxDistance = movesPlayer ? ModuleRange(fate) - 5f
            : inArmor || ((IPlayerCharacter)player).ClassJob.ValueNullable?.Role is 3 or 4 ? 20f : 2.9f;
        bool outOfRange = actualDistance - hitboxOffset >= maxDistance;
        bool isInLineOfSight = IsInLineOfSight(gameObject);
        if (outOfRange || !isInLineOfSight)
        {
            if (!outOfRange && !isInLineOfSight)
                maxDistance = Math.Min(maxDistance, actualDistance) / 2;

            MovementController.NavigationOptions options = new()
            {
                StopDistance = maxDistance + hitboxOffset - 0.25f,
                VerticalStopDistance = float.MaxValue,
                MayRide = MayRide(_condition[ConditionFlag.InCombat], _condition[ConditionFlag.Mounted], _gameFunctions.IsMountOrSprintBlocked()),
                MayLand = !_condition.Any(ConditionFlag.Swimming, ConditionFlag.Diving),
                TargetId = inArmor ? null : gameObject.GameObjectId,
            };
            if (_currentFight != null)
                _currentFight.Rode |= options.MayRide;
            _logger.LogInformation("Moving to {TargetName} ({DataId}) to attack", gameObject.Name,
                GameFunctions.GetBaseId(gameObject));
            // A combat route gets off the armor.
            _movementController.NavigateTo(inArmor ? EMovementType.Quest : EMovementType.Combat, dataId: null, gameObject.Position, options);
        }
    }

    internal unsafe bool IsInLineOfSight(IGameObject target)
    {
        Vector3 sourcePos = _objectTable[0]!.Position;
        sourcePos.Y += 2;

        Vector3 targetPos = target.Position;
        targetPos.Y += 2;

        Vector3 direction = targetPos - sourcePos;
        float distance = direction.Length();

        direction = Vector3.Normalize(direction);

        Vector3 origin = new(sourcePos.X, sourcePos.Y, sourcePos.Z);
        Vector3 rayDirection = new(direction.X, direction.Y, direction.Z);

        RaycastHit hit;
        int* flags = stackalloc int[] { 0x4000, 0, 0x4000, 0 };
        bool isBlocked =
            Framework.Instance()->BGCollisionModule->RaycastMaterialFilter(&hit, &origin, &rayDirection, distance,
                1, flags);

        return !isBlocked;
    }

    private void ResetTracking()
    {
        _lastTargetId = null;
        _previousQuestVariables = _currentFight!.Data.ElementId != null
            ? _questFunctions.GetQuestProgressInfo(_currentFight.Data.ElementId)?.Variables
            : null;
    }

    public void Stop(string label)
    {
        using IDisposable? scope = _logger.BeginScope(label);
        CurrentFight? fight = _currentFight;
        _currentFight = null;
        _wasInCombat = false;
        if (fight != null)
        {
            _logger.LogInformation("Stopping current fight");
            _pendingCleanup = fight.Module;
        }
        RetryCleanup();
    }

    public void RetryCleanup()
    {
        if (_pendingCleanup == null)
            return;

        try
        {
            if (_pendingCleanup.Stop())
            {
                _pendingCleanup = null;
                _cleanupFailureLogged = false;
                _block = null;
                return;
            }
            _block = _LE("Waiting for {0} to give back combat control.", _pendingCleanup.Name);
        }
        catch (Exception e)
        {
            _block = _LE("Combat cleanup failed: {0}", e.Message);
            if (!_cleanupFailureLogged)
            {
                _logger.LogWarning(e, "Could not release combat control; keeping cleanup for retry");
                _cleanupFailureLogged = true;
            }
        }
    }

    private void OnTerritoryChanged(uint territoryId) => Stop("TerritoryChanged");

    private sealed class CurrentFight
    {
        // Without one the player fights.
        public required ICombatModule? Module { get; init; }
        public required CombatData Data { get; init; }
        public required DateTime StartedAt { get; init; }
        public required DateTime LastDistanceCheck { get; set; }
        public ulong? LastTargetId { get; set; }
        public bool Rode { get; set; }
        public HashSet<ulong> CountedKills { get; } = [];
        public Dictionary<int, int> KillCounts { get; } = [];
    }

    public sealed class CombatData
    {
        public required ElementId? ElementId { get; init; }
        public required int Sequence { get; init; }
        public required IList<QuestWorkValue?> CompletionQuestVariablesFlags { get; init; }
        public required EEnemySpawnType SpawnType { get; init; }
        public required List<uint> KillEnemyDataIds { get; init; }
        public required List<ComplexCombatData> ComplexCombatDatas { get; init; }
        public required CombatItemUse? CombatItemUse { get; init; }

        public HashSet<int> CompletedComplexDatas { get; } = [];
    }
}
