using Dalamud.Game.ClientState.Objects.Enums;
using Questionable.Controller;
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
}
