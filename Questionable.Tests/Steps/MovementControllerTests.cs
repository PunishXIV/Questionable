using Dalamud.Game.ClientState.Objects.Enums;
using Questionable.Controller;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class MovementControllerTests
{
    [Theory]
    [InlineData(ObjectKind.EventNpc, true)]
    [InlineData(ObjectKind.EventObj, true)]
    [InlineData(ObjectKind.Aetheryte, true)]
    [InlineData(ObjectKind.BattleNpc, false)]
    [InlineData(null, false)]
    public void TargetKind_PicksRoute(ObjectKind? kind, bool byId) =>
        Assert.Equal(byId, MovementController.ById(kind));

    [Theory]
    [InlineData(EMovementType.Combat, false, true, false, true, null)]
    [InlineData(EMovementType.Combat, true, true, true, true, true)]
    [InlineData(EMovementType.Combat, true, false, true, false, null)]
    [InlineData(EMovementType.Quest, false, true, null, null, null)]
    public void FightWalk_RidesWhenAllowed(EMovementType type, bool mayRide, bool mayLand, bool? useMount, bool? useFlight, bool? lands)
    {
        var options = MovementController.OptionsFor(type, mayRide, mayLand);
        Assert.Equal((useMount, useFlight, lands), (options?.UseMount, options?.UseFlight, options?.LandAndDismount));
        Assert.True(options?.MinMountDistance is null or 0);
        Assert.NotEqual(false, options?.UseSprint);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void FightWalk_RidesOutOfCombat(bool inCombat, bool mounted, bool mountBlocked, bool expected) =>
        Assert.Equal(expected, CombatController.MayRide(inCombat, mounted, mountBlocked));
}
