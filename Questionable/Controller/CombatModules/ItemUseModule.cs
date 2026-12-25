using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
namespace Questionable.Controller.CombatModules;

[RegisterSingleton<ICombatModule, ItemUseModule>(Duplicate = DuplicateStrategy.Append)]
internal sealed class ItemUseModule(IServiceProvider serviceProvider, ICondition condition, MovementController movementController, ILogger<ItemUseModule> logger) : ICombatModule
{
    private const int MaxEarlyKills = 3;

    private CombatController.CombatData? _combatData;
    private DateTime _continueAt;

    private ICombatModule? _delegate;
    private bool _rotationRunning;
    private ulong? _weakeningId;
    private int _earlyKills;
    private (ElementId?, int) _earlyKillsStep;

    public string Name => _delegate?.Name ?? "Item use";

    public bool MovesPlayer => _delegate?.MovesPlayer ?? false;

    public bool CanHandleFight(CombatController.CombatData combatData)
    {
        if (combatData.CombatItemUse == null)
            return false;

        _delegate = serviceProvider.GetRequiredService<IEnumerable<ICombatModule>>()
            .FirstOrDefault(x => x is not ItemUseModule && x.CanHandleFight(combatData));
        logger.LogInformation("ItemUse delegate: {Delegate}", _delegate?.GetType().Name);
        return _delegate != null;
    }

    public bool Start(CombatController.CombatData combatData)
    {
        _combatData = combatData;
        if (_delegate == null || !_delegate.Start(combatData))
            throw new TaskException(_LE("Unable to start rotation for combat item use."));
        _rotationRunning = true;
        _continueAt = DateTime.Now;
        _weakeningId = null;
        if (_earlyKillsStep != (combatData.ElementId, combatData.Sequence))
        {
            _earlyKillsStep = (combatData.ElementId, combatData.Sequence);
            _earlyKills = 0;
        }
        return true;
    }

    public bool Stop()
    {
        if (_delegate != null && !_delegate.Stop())
            return false;
        _rotationRunning = false;
        _combatData = null;
        _delegate = null;
        _continueAt = DateTime.Now;
        return true;
    }

    public void VerifyActive()
    {
        if (_combatData == null)
            return;

        _delegate!.VerifyActive();
        if (_combatData.CombatItemUse?.Condition == ECombatItemUseCondition.HealthPercent)
            CheckEarlyKill(_combatData);
    }

    private static bool IsQuestEnemy(CombatController.CombatData data, IGameObject enemy) =>
        data.KillEnemyDataIds.Contains(GameFunctions.GetBaseId(enemy)) ||
        data.ComplexCombatDatas.Exists(x => x.DataId == GameFunctions.GetBaseId(enemy) &&
                                         (x.NameId == null || (enemy is ICharacter character && x.NameId == character.NameId)));

    private void CheckEarlyKill(CombatController.CombatData data)
    {
        if (_weakeningId is { } id && Svc.Objects.Any(x => x.GameObjectId == id && x.IsDead))
        {
            _weakeningId = null;
            CountEarlyKill();
        }

        // Not while the item is being used: a captured enemy would count as killed.
        if (_rotationRunning && Svc.Targets.Target is { IsDead: false } target && IsQuestEnemy(data, target))
            _weakeningId = target.GameObjectId;
    }

    internal void CountEarlyKill()
    {
        ++_earlyKills;
        logger.LogInformation("Enemy died before the item was used ({Kills}/{Max})", _earlyKills, MaxEarlyKills);
        if (_earlyKills < MaxEarlyKills)
            return;

        _earlyKills = 0;
        throw new NeedsPlayerException(_LE("Your attacks kill the enemy before Questionable can use the quest item on it. Weaken it and use the item yourself (a low-level job helps), then restart Questionable."));
    }

    internal void StartRotation()
    {
        if (_delegate == null || _combatData == null || !_delegate.Resume())
            throw new TaskException(_LE("Unable to start rotation for combat item use."));
        _rotationRunning = true;
    }

    internal void StopRotation()
    {
        if (_delegate == null || !_delegate.Pause())
            throw new TaskException(_LE("Waiting for rotation to stop before using a combat item."));
        _rotationRunning = false;
    }

    public bool Pause()
    {
        StopRotation();
        return true;
    }

    public bool Resume()
    {
        StartRotation();
        return true;
    }

    public void Update(IGameObject nextTarget)
    {
        if (_delegate == null)
            return;

        if (_continueAt > DateTime.Now)
            return;

        if (_combatData?.CombatItemUse == null)
        {
            _delegate.Update(nextTarget);
            return;
        }

        if (IsQuestEnemy(_combatData, nextTarget))
        {
            if (nextTarget.Position.DistanceToXZ(Svc.Objects[0]!.Position) > 3f)
            {
                logger.LogInformation("Too far from target, moving closer");
                movementController.NavigateTo(EMovementType.Combat, nextTarget.BaseId, nextTarget.Position,
                    new() { StopDistance = 3f, TargetId = nextTarget.GameObjectId });
                _continueAt = DateTime.Now.AddSeconds(1);
                return;
            }
            if (_rotationRunning)
            {
                unsafe
                {
                    InventoryManager* inventoryManager = InventoryManager.Instance();
                    if (inventoryManager->GetInventoryItemCount(_combatData.CombatItemUse.ItemId) == 0)
                    {
                        StopRotation();
                        return;
                    }
                }

                if (ShouldUseItem(nextTarget))
                {
                    StopRotation();
                    // The item goes to the current target, which a paused rotation can change (1228).
                    Svc.Targets.Target = nextTarget;
                    unsafe
                    {
                        logger.LogInformation("Using item {ItemId}", _combatData.CombatItemUse.ItemId);
                        AgentInventoryContext.Instance()->UseItem(_combatData.CombatItemUse.ItemId);
                    }

                    _weakeningId = null;
                    _earlyKills = 0;
                    _continueAt = DateTime.Now.AddSeconds(2);
                }
                else
                    _delegate.Update(nextTarget);
            }
            else if (condition[ConditionFlag.Casting])
            {
                DateTime alternativeContinueAt = DateTime.Now.AddSeconds(0.5);
                if (alternativeContinueAt > _continueAt)
                    _continueAt = alternativeContinueAt;
            }
            else
            {
                StartRotation();
            }
        }
        else if (_rotationRunning)
            _delegate.Update(nextTarget);
    }

    public bool CanAttack(IBattleNpc target) => _delegate!.CanAttack(target);

    private unsafe bool ShouldUseItem(IGameObject gameObject)
    {
        if (_combatData?.CombatItemUse == null)
            return false;

        if (gameObject is IBattleChara)
        {
            BattleChara* battleChara = (BattleChara*)gameObject.Address;
            if (_combatData.CombatItemUse.Condition == ECombatItemUseCondition.Incapacitated)
                return (battleChara->ActorControlFlags & 0x40) != 0;

            if (_combatData.CombatItemUse.Condition == ECombatItemUseCondition.HealthPercent)
                return (100f * battleChara->Health / battleChara->MaxHealth) < _combatData.CombatItemUse.Value;

            if (_combatData.CombatItemUse.Condition == ECombatItemUseCondition.MissingStatus)
                return !battleChara->StatusManager.HasStatus((uint)_combatData.CombatItemUse.Value);
        }

        return false;
    }
}
