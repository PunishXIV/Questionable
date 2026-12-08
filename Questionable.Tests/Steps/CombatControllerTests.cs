using ECommons.ExcelServices;
using Questionable.Controller;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CombatControllerTests
{
    [Theory]
    [InlineData(ECombatModule.BossMod, "Boss Mod is the combat plugin")]
    [InlineData(ECombatModule.WrathCombo, "Wrath Combo is the combat plugin")]
    [InlineData(ECombatModule.RotationSolverReborn, "Rotation Solver Reborn is the combat plugin")]
    [InlineData(ECombatModule.None, "No combat plugin is set up")]
    public void NoModuleMessage_NamesPickedPlugin(ECombatModule picked, string start) =>
        Assert.StartsWith(start, CombatController.NoModuleMessage(picked).English, StringComparison.Ordinal);

    [Theory]
    [InlineData(Job.MIN, true)]
    [InlineData(Job.CRP, true)]
    [InlineData(Job.FSH, true)]
    [InlineData(Job.WAR, false)]
    [InlineData(Job.BLU, false)]
    public void HandOrLandJob_CantFight(Job job, bool expected) =>
        Assert.Equal(expected, CombatController.CantFight(job));
}
