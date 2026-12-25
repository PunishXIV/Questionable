using Questionable.Controller;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class PluginSwitchTests
{
    [Fact]
    public void MissingIpc_ReloadsBossModOnce()
    {
        TimeSpan later = TimeSpan.FromMinutes(10);
        Assert.True(PluginSwitch.RepairsBossMod(true, ipcGone: true, reloading: false, later));
        Assert.False(PluginSwitch.RepairsBossMod(false, ipcGone: true, reloading: false, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, ipcGone: false, reloading: false, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, ipcGone: true, reloading: true, later));
        Assert.False(PluginSwitch.RepairsBossMod(true, ipcGone: true, reloading: false, TimeSpan.FromMinutes(1)));
    }
}
