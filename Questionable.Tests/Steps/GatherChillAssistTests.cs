using System.Collections.Generic;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class GatherChillAssistTests
{
    private readonly TestClock _clock = new();
    private readonly HashSet<string> _pausers = [];
    private int _calls;

    private GatherChillAssist.Pause Create() => new(
        () =>
        {
            _calls++;
            _pausers.Add("Questionable");
        },
        () =>
        {
            _calls++;
            _pausers.Remove("Questionable");
        }, _clock);

    [Fact]
    public void Run_PausesThenResumesOnce()
    {
        var pause = Create();

        pause.Update(true);
        pause.Update(true);
        Assert.Contains("Questionable", _pausers);
        Assert.Equal(1, _calls);

        pause.Update(false);
        pause.Update(false);
        Assert.Empty(_pausers);
        Assert.Equal(2, _calls);
    }

    [Fact]
    public void NoRun_LeavesAssistAlone()
    {
        Create().Update(false);

        Assert.Equal(0, _calls);
    }

    [Fact]
    public void GatherChillReload_PausesAgain()
    {
        var pause = Create();
        pause.Update(true);
        _pausers.Clear();

        _clock.Advance(GatherChillAssist.Pause.RepeatInterval);
        pause.Update(true);

        Assert.Contains("Questionable", _pausers);
    }
}
