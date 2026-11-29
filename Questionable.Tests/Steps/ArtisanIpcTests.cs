using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ArtisanIpcTests
{
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void LeftoverStop_ClearedOutsideDuties(bool inDutyOrQueue, bool artisanWorking, bool expected) =>
        Assert.Equal(expected, ArtisanIpc.IsLeftoverStop(inDutyOrQueue, artisanWorking));
}
