using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Serialization;

public sealed class RemovedCombatPluginTests
{
    private const int RotationSolver = 3;

    private static Configuration Load(int module) =>
        new JObject { ["General"] = new JObject { ["CombatModule"] = module } }.ToObject<Configuration>()!;

    [Theory]
    [InlineData(RotationSolver, ECombatModule.BossMod, true)]
    [InlineData((int)ECombatModule.None, ECombatModule.None, false)]
    [InlineData((int)ECombatModule.WrathCombo, ECombatModule.WrathCombo, false)]
    public void SavedPlugin_MovesOnlyWhenRemoved(int saved, ECombatModule expected, bool moved)
    {
        Configuration configuration = Load(saved);

        Assert.Equal(expected, configuration.General.CombatModule);
        Assert.Equal(moved, configuration.General.CombatPluginRemoved);
    }

    [Fact]
    public void Notice_SurvivesSavingUntilShown()
    {
        Configuration configuration = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(Load(RotationSolver)))!;
        Assert.True(configuration.General.CombatPluginRemoved);

        configuration.General.CombatPluginRemoved = false;
        configuration = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(configuration))!;
        Assert.False(configuration.General.CombatPluginRemoved);
    }

    [Fact]
    public void Profile_MovesAndShowsNoticeOnce()
    {
        Configuration configuration = Load((int)ECombatModule.WrathCombo);
        configuration.Profiles["a"] = new() { ["General"] = new JObject { ["CombatModule"] = RotationSolver } };

        configuration.ActivateProfile("a");
        Assert.Equal(ECombatModule.BossMod, configuration.General.CombatModule);
        Assert.True(configuration.General.CombatPluginRemoved);

        configuration.General.CombatPluginRemoved = false;
        configuration.ClearActiveProfile();
        Assert.Equal(ECombatModule.WrathCombo, configuration.General.CombatModule);

        configuration.ActivateProfile("a");
        Assert.Equal(ECombatModule.BossMod, configuration.General.CombatModule);
        Assert.False(configuration.General.CombatPluginRemoved);
    }
}
