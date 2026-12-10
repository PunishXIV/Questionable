using System.Reflection;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.External;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class BossModIpcTests : IDisposable
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    private readonly BossModIpc _ipc;
    private readonly Dictionary<string, string> _presets = [];
    private readonly List<string> _active = [];
    private readonly List<string> _created = [];
    private readonly List<string> _deleted = [];

    public void Dispose() => _ipc.Dispose();

    public BossModIpcTests()
    {
        NoPluginsInstalled.Ensure();
        _ipc = new(new Configuration(), null!, Substitute.For<ICommandManager>(), NullLogger<BossModIpc>.Instance, Substitute.For<IChatGui>());
        Set("_getPreset", new Func<string, string?>(name => _presets.GetValueOrDefault(name)));
        Set("_createPreset", new Func<string, bool, bool>((content, _) =>
        {
            string name = content.Contains("Quest Battles", StringComparison.Ordinal) ? "Questionable - Quest Battles" : "Questionable";
            _presets[name] = content;
            _created.Add(name);
            return true;
        }));
        Set("_deletePreset", new Func<string, bool>(name =>
        {
            _deleted.Add(name);
            return _presets.Remove(name);
        }));
        Set("_getActivePresets", new Func<List<string>>(() => [.. _active]));
    }

    [Fact]
    public void FirstUse_OverwritesLeftover()
    {
        _presets["Questionable"] = "edited by the user";

        Add(BossModIpc.EPreset.Overworld);
        Add(BossModIpc.EPreset.Overworld);

        Assert.Equal(["Questionable"], _created);
        Assert.NotEqual("edited by the user", _presets["Questionable"]);
    }

    [Fact]
    public void MissingPreset_IsCreatedAgain()
    {
        Add(BossModIpc.EPreset.Overworld);
        _presets.Remove("Questionable");

        Add(BossModIpc.EPreset.Overworld);

        Assert.Equal(["Questionable", "Questionable"], _created);
    }

    [Fact]
    public void Remove_KeepsActivePreset()
    {
        Add(BossModIpc.EPreset.Overworld);
        Add(BossModIpc.EPreset.QuestBattle);
        _active.Add("Questionable");

        _ipc.RemovePresets();

        Assert.Equal(["Questionable - Quest Battles"], _deleted);
    }

    [Fact]
    public void Remove_WaitsForCleanup()
    {
        Add(BossModIpc.EPreset.Overworld);
        Type session = typeof(BossModIpc).GetNestedType("Session", BindingFlags.NonPublic)!;
        Set("_session", session.GetConstructors()[0].Invoke([false]));

        _ipc.RemovePresets();
        Assert.Empty(_deleted);

        Set("_session", null);
        typeof(BossModIpc).GetMethod("TryRemovePresets", Flags)!.Invoke(_ipc, null);
        Assert.Equal(["Questionable"], _deleted);
    }

    [Fact]
    public void Restart_CancelsRemoval()
    {
        Add(BossModIpc.EPreset.Overworld);
        Type session = typeof(BossModIpc).GetNestedType("Session", BindingFlags.NonPublic)!;
        Set("_session", session.GetConstructors()[0].Invoke([false]));
        _ipc.RemovePresets();

        _ipc.KeepPresets();
        Set("_session", null);
        typeof(BossModIpc).GetMethod("TryRemovePresets", Flags)!.Invoke(_ipc, null);

        Assert.Empty(_deleted);
    }

    [Fact]
    public void RemovedPreset_IsRewrittenOnNextUse()
    {
        Add(BossModIpc.EPreset.Overworld);
        _ipc.RemovePresets();

        Add(BossModIpc.EPreset.Overworld);

        Assert.Equal(["Questionable", "Questionable"], _created);
        Assert.True(_presets.ContainsKey("Questionable"));
    }

    [Theory]
    [InlineData(new[] { "Questionable" }, false, 0)]
    [InlineData(new[] { "AutoDuty" }, false, 1)]
    [InlineData(new[] { "Questionable", "Mine" }, false, 1)]
    [InlineData(new[] { "AutoDuty" }, true, 2)]
    [InlineData(new string[0], false, 1)]
    public void ChangedPreset_SwitchesBackOnce(string[] active, bool switchedBack, int expected) =>
        Assert.Equal(expected, (int)BossModIpc.CheckPreset(active, "Questionable", switchedBack));

    [Fact]
    public void ChangedPreset_NamesActivePresets()
    {
        Assert.Equal("'Questionable', 'AutoDuty'", BossModIpc.PresetNames(["Questionable", "AutoDuty"]));
        Assert.Equal("no preset", BossModIpc.PresetNames([]));
    }

    [Fact]
    public void PausedPreset_CannotSwitchBack() =>
        Assert.Equal(BossModIpc.EPresetCheck.Lost, BossModIpc.CheckPreset(["AutoDuty"], null, false));

    private void Add(BossModIpc.EPreset preset) =>
        typeof(BossModIpc).GetMethod("AddPreset", Flags)!.Invoke(_ipc, [preset]);

    [Theory]
    [InlineData(EInteractionType.SinglePlayerDuty, true, true)]
    [InlineData(EInteractionType.SinglePlayerDuty, false, false)]
    [InlineData(EInteractionType.Combat, true, false)]
    [InlineData(null, true, false)]
    public void RebornSoloDuty_OnlyQuestBattles(EInteractionType? step, bool rebornAlone, bool shows) =>
        Assert.Equal(shows, BossModIpc.RebornSoloDuty(step, rebornAlone));

    [Fact]
    public void NoActiveList_RebornUsesActive()
    {
        Func<List<string>> missing = () => throw new IpcNotReadyError("BossMod.Presets.GetActiveList");

        Assert.Equal(["Questionable"], BossModIpc.ActivePresets(missing, () => "Questionable", () => true));
        Assert.Empty(BossModIpc.ActivePresets(missing, () => null, () => true));
        Assert.Throws<IpcNotReadyError>(() => BossModIpc.ActivePresets(missing, () => "Questionable", () => false));
        Assert.Equal(["A", "B"], BossModIpc.ActivePresets(() => ["A", "B"], () => "A", () => true));
    }

    private void Set(string field, object? value) =>
        typeof(BossModIpc).GetField(field, Flags)!.SetValue(_ipc, value);
}
