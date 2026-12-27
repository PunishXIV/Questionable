namespace Questionable.Controller.CombatModules;

[RegisterSingleton<ICombatModule, MagitekArmorModule>(Duplicate = DuplicateStrategy.Append)]
internal sealed class MagitekArmorModule(GameFunctions gameFunctions) : ICombatModule
{
    public const ushort MountId = 128;

    public string Name => "Magitek armor";

    public bool CanHandleFight(CombatController.CombatData combatData) => GameFunctions.GetMountId() == MountId;

    public bool Start(CombatController.CombatData combatData) => true;

    public bool Stop() => true;

    public bool Pause() => true;

    public bool Resume() => true;

    public void Update(IGameObject nextTarget)
    {
        if (!EzThrottler.Throttle("Combat.MagitekArmor", 500))
            return;

        if (!gameFunctions.UseAction(nextTarget, EAction.MagitekThunder, checkCanUse: false))
            gameFunctions.UseAction(nextTarget, EAction.MagitekPulse, checkCanUse: false);
    }

    public bool CanAttack(IBattleNpc target) => true;
}
