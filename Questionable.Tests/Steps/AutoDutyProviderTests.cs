using Questionable.Controller.Steps.Interactions;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AutoDutyProviderTests
{
    [Theory]
    [InlineData(nameof(Duty.Mode.Support), "True")]
    [InlineData(nameof(Duty.Mode.NoviceHall), "False")]
    public void PlaylistMode_StillSetsDutyMode(string modeName, string waitsForCompletion)
    {
        using var fixture = new ExternalOperationFixture();
        var settings = new Dictionary<string, string>
        {
            ["Meta.Unsynced"] = "True",
            ["Meta.AutoDutyModeEnum"] = "Playlist",
            ["Meta.DutyModeEnum"] = "None",
            ["DutyConfig.AutoExitDuty"] = "False",
            ["DutyConfig.OnlyExitWhenDutyDone"] = string.Equals(waitsForCompletion, "True", StringComparison.Ordinal) ? "False" : "True",
            ["DutyConfig.LootTreasure"] = "False",
            ["DutyConfig.LootBossTreasureOnly"] = "True",
        };
        Set(fixture.AutoDuty, nameof(AutoDutyIpc.GetConfig), new Func<string, string>(key =>
            string.Equals(key, "Meta.DutyModeEnum", StringComparison.Ordinal) && string.Equals(settings["Meta.AutoDutyModeEnum"], "Playlist", StringComparison.Ordinal) ? "Trust" : settings[key]));
        Set(fixture.AutoDuty, nameof(AutoDutyIpc.SetConfig), new Action<string, object>((key, value) => settings[key] = (string)value));

        fixture.Provider<AutoDutyProvider>().ApplySettings(Enum.Parse<Duty.Mode>(modeName), loot: true);

        Assert.Equal(modeName, settings["Meta.DutyModeEnum"]);
        Assert.Equal(waitsForCompletion, settings["DutyConfig.OnlyExitWhenDutyDone"]);
    }

    private static void Set(AutoDutyIpc ipc, string name, object value) =>
        typeof(AutoDutyIpc).GetProperty(name)!.SetValue(ipc, value);
}
