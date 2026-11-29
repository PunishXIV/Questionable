using Newtonsoft.Json.Linq;
using Questionable.Controller.Steps.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class MailTests
{
    [Fact]
    public void EmptyMailbox_SkipsUntilCountRises()
    {
        Dictionary<ulong, uint> empty = new() { [1] = 3 };

        Assert.False(Mail.Waiting(3, 1, empty));
        Assert.True(Mail.Waiting(3, 2, empty));
        Assert.False(Mail.Waiting(2, 1, empty));
        Assert.Equal(2u, empty[1]);
        Assert.True(Mail.Waiting(4, 1, empty));
        Assert.False(empty.ContainsKey(1));
        Assert.False(Mail.Waiting(0, null, empty));
    }

    [Fact]
    public void TurnOnClaimMail_BaseAndProfiles()
    {
        var configuration = new Configuration();
        configuration.BaseGeneral.ClaimMail = false;
        configuration.Profiles["a"] = new() { ["General"] = new JObject { ["ClaimMail"] = false } };
        configuration.Profiles["b"] = new()
        {
            ["General"] = new JObject { ["ClaimMail"] = false, ["UseEscToCancelQuesting"] = false },
        };

        configuration.TurnOnClaimMail();

        Assert.True(configuration.BaseGeneral.ClaimMail);
        Assert.False(configuration.Profiles["a"].ContainsKey("General"));
        Assert.False(configuration.Profiles["b"]["General"].ContainsKey("ClaimMail"));
        Assert.True(configuration.Profiles["b"]["General"].ContainsKey("UseEscToCancelQuesting"));
    }
}
