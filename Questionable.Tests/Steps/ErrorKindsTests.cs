using Questionable.Controller;
using Questionable.Controller.Steps;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ErrorKindsTests
{
    [Theory]
    [InlineData("MappingTheRealm couldn't reach Ul'dah", "MappingTheRealm")]
    [InlineData("Gather & Chill ended (Failed) without completing 3x 38305", "GatherChill")]
    [InlineData("Knightshopper finished, but the inventory does not contain 1x 6017", "Knightshopper")]
    [InlineData("AutoDuty stopped without verified duty completion", "AutoDuty")]
    [InlineData("Feesh stopped before the fishing objective was met: x", "Feesh")]
    [InlineData("Artisan stopped without meeting the craft count/quality or quest objective", "Artisan")]
    [InlineData("MappingTheRealm couldn't reach Azys Lla (402): Step 1/1 (Moving, T402 -> T402): vnavmesh stopped following the path at <353,03815. 28,534077. 529,6349>, 298,27 yalms from the move target <573,447. 13,07. 329,272>.", "MappingTheRealm")]
    [InlineData("MappingTheRealm couldn't reach X: Step 1/3 (Moving, T212 -> T212): vnavmesh stopped following the path at <25.2, 1.0, 0.4>, 0.19 yalms from the move target <25.1, 1.0, 0.4>. Live target 2001716 was untargetable.", "MappingTheRealm")]
    [InlineData("vnavmesh couldn't find a path on foot", "Vnavmesh")]
    [InlineData("MappingTheRealm couldn't reach X: An infinite loop occurred during the pathfind operation. (from=1 / <1, 1, 1>)", "Vnavmesh")]
    [InlineData("Still too far away to interact with 1006438", "Step")]
    [InlineData("Crafting from an Artisan quest list requires a normal quest ID", "Step")]
    public void Message_PicksPluginKind(string message, string kind) =>
        Assert.Equal(kind, ErrorKinds.FromMessage(message).ToString());

    [Fact]
    public void TaskKind_BeatsMessage()
    {
        const string message = "MappingTheRealm couldn't reach X: the route stopped short of the target.";
        Assert.Equal(EErrorKind.Path, ErrorKinds.Of(new TaskException(message) { Kind = EErrorKind.Path }));
        Assert.Equal(EErrorKind.MappingTheRealm, ErrorKinds.Of(new TaskException(message)));
    }
}
