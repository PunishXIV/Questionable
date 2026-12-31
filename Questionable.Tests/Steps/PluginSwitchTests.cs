using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller;
using Questionable.External;
using Questionable.Model.Common;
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

    [Fact]
    public void RebornOff_WaitsForBossMod()
    {
        Assert.True(PluginSwitch.Waits(TimeSpan.FromSeconds(2), bossModBack: false));
        Assert.False(PluginSwitch.Waits(TimeSpan.FromSeconds(2), bossModBack: true));
        Assert.False(PluginSwitch.Waits(TimeSpan.FromSeconds(20), bossModBack: false));
    }

    [Fact]
    public void Swap_WaitsForTheUnload()
    {
        Assert.False(PluginSwitch.IsUnloaded(loaded: true, ipcGone: true, TimeSpan.FromSeconds(3)));
        Assert.False(PluginSwitch.IsUnloaded(loaded: false, ipcGone: false, TimeSpan.FromSeconds(3)));
        Assert.False(PluginSwitch.IsUnloaded(loaded: false, ipcGone: true, TimeSpan.FromSeconds(1)));
        Assert.True(PluginSwitch.IsUnloaded(loaded: false, ipcGone: true, TimeSpan.FromSeconds(3)));
        Assert.True(PluginSwitch.IsUnloaded(loaded: true, ipcGone: false, TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, null, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, null, true, false)]
    public void Start_SwapsRebornForBossMod(bool rebornOn, bool? bossModOn, bool starts, bool turnsBossModOn)
    {
        using ExternalOperationFixture fixture = new();
        IExposedPlugin[] plugins = bossModOn is { } on
            ? [Plugin("BossModReborn", rebornOn), Plugin("BossMod", on)]
            : [Plugin("BossModReborn", rebornOn)];
        IDalamudPluginInterface pluginInterface = Substitute.For<IDalamudPluginInterface>();
        pluginInterface.InstalledPlugins.Returns(plugins);
        ICommandManager commands = Substitute.For<ICommandManager>();
        Configuration configuration = new();
        using PluginSwitch pluginSwitch = new(null!, configuration, pluginInterface, commands, fixture.Framework,
            Substitute.For<IChatGui>(), NullLogger<PluginSwitch>.Instance, fixture.BossMod);

        Assert.Equal(starts, pluginSwitch.PrepareBossMod());

        bool swaps = rebornOn && starts;
        commands.Received(swaps ? 1 : 0).ProcessCommand("/xldisableplugintemp \"BossModReborn\"");
        Assert.Equal(swaps, fixture.BossMod.IsSwitching);
        Assert.Equal(turnsBossModOn ? Environment.ProcessId : 0, configuration.BossModOnIn);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void PlayerFights_LeavesRebornOn(bool bossModDoesBattles, bool swaps)
    {
        using ExternalOperationFixture fixture = new();
        IExposedPlugin[] plugins = [Plugin("BossModReborn", true), Plugin("BossMod", false)];
        IDalamudPluginInterface pluginInterface = Substitute.For<IDalamudPluginInterface>();
        pluginInterface.InstalledPlugins.Returns(plugins);
        ICommandManager commands = Substitute.For<ICommandManager>();
        Configuration configuration = new();
        configuration.General.CombatModule = ECombatModule.None;
        configuration.SinglePlayerDuties.RunSoloInstancesWithBossMod = bossModDoesBattles;
        using PluginSwitch pluginSwitch = new(null!, configuration, pluginInterface, commands, fixture.Framework,
            Substitute.For<IChatGui>(), NullLogger<PluginSwitch>.Instance, fixture.BossMod);

        Assert.True(pluginSwitch.PrepareBossMod());

        commands.Received(swaps ? 1 : 0).ProcessCommand("/xldisableplugintemp \"BossModReborn\"");
        Assert.Equal(swaps, fixture.BossMod.IsSwitching);
    }

    private static IExposedPlugin Plugin(string name, bool loaded)
    {
        IExposedPlugin plugin = Substitute.For<IExposedPlugin>();
        plugin.InternalName.Returns(name);
        plugin.IsLoaded.Returns(loaded);
        return plugin;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Hook_DisposedAlsoOnGameClose(bool closing)
    {
        IFramework framework = Substitute.For<IFramework>();
        framework.IsFrameworkUnloading.Returns(closing);
        framework.IsInFrameworkUpdateThread.Returns(!closing);
        IDisposable hook = Substitute.For<IDisposable>();

        IpcInvoke.DisposeHook(framework, hook, NullLogger.Instance);

        hook.Received(1).Dispose();
    }
}
