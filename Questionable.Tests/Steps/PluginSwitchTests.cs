using Questionable.Controller;
using Xunit;
using EReload = Questionable.Controller.PluginSwitch.EReload;

namespace Questionable.Tests.Steps;

public sealed class PluginSwitchTests
{
    [Fact]
    public void RebornOff_ReloadsBossMod()
    {
        Assert.Equal((EReload.Pending, (string?)null), PluginSwitch.Reload(EReload.Pending, rebornLoaded: true, bossModLoaded: true));
        Assert.Equal((EReload.Disabled, "/xldisableplugintemp \"BossMod\""),
            PluginSwitch.Reload(EReload.Pending, rebornLoaded: false, bossModLoaded: true));
        Assert.Equal((EReload.Disabled, (string?)null), PluginSwitch.Reload(EReload.Disabled, false, bossModLoaded: true));
        Assert.Equal((EReload.None, "/xlenableplugintemp \"BossMod\""),
            PluginSwitch.Reload(EReload.Disabled, false, bossModLoaded: false));
    }

    [Fact]
    public void GiveBack_SwitchesBossModOffOnce()
    {
        Assert.True(PluginSwitch.ParksBossMod(rebornOff: true, bossModLoaded: true, bossModParked: false));
        Assert.False(PluginSwitch.ParksBossMod(rebornOff: true, bossModLoaded: true, bossModParked: true));
        Assert.False(PluginSwitch.ParksBossMod(rebornOff: false, bossModLoaded: true, bossModParked: false));
        Assert.False(PluginSwitch.ParksBossMod(rebornOff: true, bossModLoaded: false, bossModParked: false));
    }

    [Fact]
    public void NoBossMod_NothingToReload() =>
        Assert.Equal((EReload.None, (string?)null), PluginSwitch.Reload(EReload.Pending, false, bossModLoaded: false));
}
