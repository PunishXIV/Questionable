using Dalamud.Plugin.Ipc.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class PandorasBoxSuppressionTests
{
    private readonly TestClock _clock = new();
    private readonly Dictionary<string, bool> _enabled = new() { ["A"] = true, ["B"] = false };
    private bool _available = true;

    private PandorasBoxIpc.FeatureSuppression Create() => new(_enabled.Keys.ToList(), NullLogger.Instance, _clock);

    private bool? IsEnabled(string feature) => _available ? _enabled[feature] : throw new IpcNotReadyError("PandorasBox");

    private void SetEnabled(string feature, bool enabled)
    {
        if (!_available)
            throw new IpcNotReadyError("PandorasBox");
        _enabled[feature] = enabled;
    }

    private void Update(PandorasBoxIpc.FeatureSuppression suppression, bool active) =>
        suppression.Update(active, isInstalled: () => true, IsEnabled, SetEnabled);

    [Fact]
    public void EnabledFeatures_PausedThenRestored()
    {
        var suppression = Create();

        Update(suppression, active: true);
        Assert.False(_enabled["A"]);
        Assert.False(_enabled["B"]);
        Assert.Equal(["A"], suppression.TurnedOff);

        Update(suppression, active: false);
        Assert.True(_enabled["A"]);
        Assert.False(_enabled["B"]);
        Assert.Empty(suppression.TurnedOff);
        Assert.False(suppression.HasWork(false));
    }

    [Fact]
    public void UnavailableAtStart_IsRetried()
    {
        var suppression = Create();
        _available = false;

        Update(suppression, active: true);
        Assert.True(suppression.HasWork(true));

        _available = true;
        Update(suppression, active: true);
        Assert.True(_enabled["A"]);

        _clock.Advance(TimeSpan.FromSeconds(5));
        Update(suppression, active: true);
        Assert.False(_enabled["A"]);
        Assert.Equal(["A"], suppression.TurnedOff);
        Assert.False(suppression.HasWork(true));
    }

    [Fact]
    public void NotInstalled_CheckedEveryFiveSeconds()
    {
        var suppression = Create();
        int checks = 0;
        bool NotInstalled() => ++checks == 0;

        suppression.Update(true, NotInstalled, IsEnabled, SetEnabled);
        suppression.Update(true, NotInstalled, IsEnabled, SetEnabled);
        Assert.Equal(1, checks);

        _clock.Advance(TimeSpan.FromSeconds(5));
        Update(suppression, active: true);
        Assert.Equal(["A"], suppression.TurnedOff);
    }

    [Fact]
    public void FailedRestore_IsKeptAndRetried()
    {
        var suppression = Create();
        Update(suppression, active: true);

        _available = false;
        Update(suppression, active: false);
        Assert.Equal(["A"], suppression.TurnedOff);
        Assert.True(suppression.HasWork(false));

        _available = true;
        _clock.Advance(TimeSpan.FromSeconds(5));
        Update(suppression, active: false);
        Assert.True(_enabled["A"]);
        Assert.Empty(suppression.TurnedOff);
    }

    [Fact]
    public void NextRun_PausedFeatureIsNotUserChoice()
    {
        var suppression = Create();
        Update(suppression, active: true);
        _available = false;
        Update(suppression, active: false);

        _available = true;
        Update(suppression, active: true);
        Assert.Equal(["A"], suppression.TurnedOff);

        Update(suppression, active: false);
        Assert.True(_enabled["A"]);
    }
}
