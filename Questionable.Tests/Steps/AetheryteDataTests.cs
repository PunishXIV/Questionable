using Questionable.Data;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AetheryteDataTests
{
    [Fact]
    public void Aetheryte_UsesItsOwnName() =>
        Assert.Equal("Gridania", AetheryteData.NameOf(EAetheryteLocation.Gridania));

    [Fact]
    public void Shard_UsesAethernetName() =>
        Assert.Equal("[Gridania] Archers' Guild",
            AetheryteData.NameOf(EAetheryteLocation.GridaniaArcher));

    [Fact]
    public void Unnamed_FallsBackToEnumName() =>
        Assert.Equal("None", AetheryteData.NameOf(EAetheryteLocation.None));
}
