namespace Questionable.Controller.Steps.Shared;

[RegisterSingleton]
internal sealed class ExtraConditionUtils(IClientState clientState, IObjectTable objectTable, RedoUtil redoUtil,
    GameFunctions gameFunctions)
{
    private readonly IClientState _clientState = clientState;
    private readonly IObjectTable _objectTable = objectTable;

    public bool Matches(EExtraSkipCondition skipCondition)
    {
        Vector3? position = _objectTable[0]?.Position;
        return position != null &&
               _clientState.TerritoryType != 0 &&
               Matches(skipCondition, position.Value, _clientState.TerritoryType);
    }

    public bool Matches(EExtraSkipCondition skipCondition, Vector3 position, uint territoryType)
    {
        return skipCondition switch
        {
            EExtraSkipCondition.WakingSandsMainArea => territoryType == 212 && position.X < 24,
            EExtraSkipCondition.WakingSandsSolar => territoryType == 212 && position.X >= 24,
            EExtraSkipCondition.RisingStonesSolar => territoryType == 351 && position.Z <= -28,
            EExtraSkipCondition.RoguesGuild => territoryType == 129 && position.Y <= -115,
            EExtraSkipCondition.NotRoguesGuild => territoryType == 129 && position.Y > -115,
            EExtraSkipCondition.DockStorehouse => territoryType == 137 && position.Y <= -20,
            EExtraSkipCondition.CostaDelSol => territoryType == 137 && position.Z > 55 && position.X > 165,
            EExtraSkipCondition.NewGamePlus => redoUtil.IsActive(),
            EExtraSkipCondition.NotNewGamePlus => !redoUtil.IsActive(),
            EExtraSkipCondition.Guise => gameFunctions.HasStatus(EStatus.Guise),
            var _ => throw new ArgumentOutOfRangeException(nameof(skipCondition), skipCondition, message: null),
        };
    }
}
