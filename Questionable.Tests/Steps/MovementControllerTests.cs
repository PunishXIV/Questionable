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
    [InlineData(EMovementType.Combat, false, false, null)]
    [InlineData(EMovementType.Combat, true, null, false)]
    [InlineData(EMovementType.Quest, false, null, null)]
    public void FightWalk_RidesWhenAllowed(EMovementType type, bool mayRide, bool? useMount, bool? useFlight)
    {
        var options = MovementController.OptionsFor(type, mayRide);
        Assert.Equal((useMount, useFlight), (options?.UseMount, options?.UseFlight));
        Assert.Null(options?.MinMountDistance);
        Assert.Null(options?.UseSprint);
    }

    [Theory]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    public void FightWalk_RidesOutOfCombat(bool inCombat, bool mounted, bool mountBlocked, bool expected) =>
        Assert.Equal(expected, CombatController.MayRide(inCombat, mounted, mountBlocked));
}
