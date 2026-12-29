using ECommons.ExcelServices;
using Questionable.Controller;
using Questionable.Model.Questing;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CombatControllerTests
{
    [Theory]
    [InlineData(EEnemySpawnType.AutoOnEnterArea, false, 15, false, true)]
    [InlineData(EEnemySpawnType.AutoOnEnterArea, false, 14, false, false)]
    [InlineData(EEnemySpawnType.AutoOnEnterArea, true, 60, false, false)]
    [InlineData(EEnemySpawnType.AfterInteraction, false, 60, false, false)]
    [InlineData(EEnemySpawnType.AfterItemUse, false, 4, true, true)]
    [InlineData(EEnemySpawnType.AfterItemUse, false, 3, true, false)]
    [InlineData(EEnemySpawnType.AfterItemUse, true, 60, true, false)]
    public void Fight_OverWhenNobodyComes(EEnemySpawnType type, bool hasTarget, int seconds, bool counted, bool expected) =>
        Assert.Equal(expected, CombatController.NobodyComes(type, hasTarget, TimeSpan.FromSeconds(seconds), counted));

    [Theory]
    [InlineData(ECombatModule.BossMod, "Boss Mod is the combat plugin")]
    [InlineData(ECombatModule.WrathCombo, "Wrath Combo is the combat plugin")]
    [InlineData(ECombatModule.None, "No combat plugin is set up")]
    public void NoModuleMessage_NamesPickedPlugin(ECombatModule picked, string start) =>
        Assert.StartsWith(start, CombatController.NoModuleMessage(picked).English, StringComparison.Ordinal);

    [Theory]
    [InlineData(true, false, 30f, true)]
    [InlineData(true, false, 51f, false)]
    [InlineData(true, true, 51f, true)]
    [InlineData(true, true, 69.88f, false)]
    [InlineData(false, false, 30f, false)]
    public void FarEnemy_QuestionableWalks(bool movesPlayer, bool fate, float distance, bool moduleWalks) =>
        Assert.Equal(moduleWalks, CombatController.ModuleWalks(movesPlayer, fate, distance));

    [Theory]
    [InlineData(Job.MIN, true)]
    [InlineData(Job.CRP, true)]
    [InlineData(Job.FSH, true)]
    [InlineData(Job.WAR, false)]
    [InlineData(Job.BLU, false)]
    public void HandOrLandJob_CantFight(Job job, bool expected) =>
        Assert.Equal(expected, CombatController.CantFight(job));
}
