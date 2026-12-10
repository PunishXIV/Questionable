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

    [Fact]
    public void GiveBack_WaitsForBossModCleanup()
    {
        Assert.False(PluginSwitch.GivesRebornBack(bossModLoaded: false, ipcGone: false, TimeSpan.FromSeconds(1)));
        Assert.False(PluginSwitch.GivesRebornBack(bossModLoaded: false, ipcGone: true, TimeSpan.FromSeconds(1)));
        Assert.True(PluginSwitch.GivesRebornBack(bossModLoaded: false, ipcGone: true, TimeSpan.FromSeconds(2)));
        Assert.True(PluginSwitch.GivesRebornBack(bossModLoaded: true, ipcGone: false, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void MissingIpc_ReloadsBossModOnce()
    {
        TimeSpan later = TimeSpan.FromMinutes(10);
        Assert.True(PluginSwitch.RepairsBossMod(true, rebornLoaded: false, ipcGone: true, EReload.None, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, rebornLoaded: true, ipcGone: true, EReload.None, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, false, ipcGone: false, EReload.None, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, false, true, EReload.Disabled, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, false, true, EReload.None, TimeSpan.FromMinutes(1)));
    }
}
