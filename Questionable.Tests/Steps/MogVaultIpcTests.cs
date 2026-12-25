using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class MogVaultIpcTests
{
    [Fact]
    public void Count_SkipsMarketAndSaddlebag() =>
        Assert.Equal(12, MogVaultIpc.CountInRetainers("""
            {"contractVersion":1,"locations":[
              {"itemId":5,"hq":false,"quantity":10,"containerType":"RetainerBag"},
              {"itemId":5,"hq":true,"quantity":2,"containerType":"RetainerCrystals"},
              {"itemId":5,"hq":false,"quantity":7,"containerType":"RetainerMarket"},
              {"itemId":5,"hq":false,"quantity":3,"containerType":"Saddlebag"}],"truncated":false}
            """));

    [Fact]
    public void Count_ErrorAnswerIsZero() =>
        Assert.Equal(0, MogVaultIpc.CountInRetainers("""{"contractVersion":1,"error":"bad","locations":[],"truncated":false}"""));
}
