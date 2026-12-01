using Questionable.Controller;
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
    [InlineData("MappingTheRealm couldn't reach Ul'dah: Step 1/1 (Moving, T145 -> T145): vnavmesh stopped following the path", "Vnavmesh")]
    [InlineData("vnavmesh couldn't find a path on foot", "Vnavmesh")]
    [InlineData("Still too far away to interact with 1006438", "Step")]
    [InlineData("Crafting from an Artisan quest list requires a normal quest ID", "Step")]
    public void Message_PicksPluginKind(string message, string kind) =>
        Assert.Equal(kind, ErrorKinds.FromMessage(message).ToString());
}
