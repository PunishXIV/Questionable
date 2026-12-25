using System.Collections.Generic;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class YesAlreadyIpcTests
{
    private const string Name = "Questionable";

    [Fact]
    public void Run_PausesOnceThenResumes()
    {
        HashSet<string> requests = [];

        Assert.True(YesAlreadyIpc.SetPaused(requests, Name, true));
        Assert.False(YesAlreadyIpc.SetPaused(requests, Name, true));
        Assert.Contains(Name, requests);

        Assert.True(YesAlreadyIpc.SetPaused(requests, Name, false));
        Assert.False(YesAlreadyIpc.SetPaused(requests, Name, false));
        Assert.Empty(requests);
    }

    [Fact]
    public void Resume_KeepsOtherPluginsPause()
    {
        HashSet<string> requests = ["Other", Name];

        YesAlreadyIpc.SetPaused(requests, Name, false);

        Assert.Equal(["Other"], requests);
    }

    [Fact]
    public void YesAlreadyReload_PausesAgain()
    {
        HashSet<string> requests = [];
        YesAlreadyIpc.SetPaused(requests, Name, true);
        requests.Clear();

        Assert.True(YesAlreadyIpc.SetPaused(requests, Name, true));
        Assert.Contains(Name, requests);
    }
}
