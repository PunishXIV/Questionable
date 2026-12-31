using Dalamud.Game.ClientState.Conditions;
using ECommons.ExcelServices;
using NSubstitute;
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
        Assert.Equal(expected, CombatController.NobodyComes(type, hasTarget, TimeSpan.FromSeconds(seconds), counted, playerFights: false));

    [Theory]
    [InlineData(EEnemySpawnType.AfterInteraction, false, 15, true)]
    [InlineData(EEnemySpawnType.AfterInteraction, false, 14, false)]
    [InlineData(EEnemySpawnType.AfterInteraction, true, 60, false)]
    [InlineData(EEnemySpawnType.OverworldEnemies, false, 600, false)]
    public void PlayerFight_OverWhenAlreadyWon(EEnemySpawnType type, bool hasTarget, int seconds, bool expected) =>
        Assert.Equal(expected, CombatController.NobodyComes(type, hasTarget, TimeSpan.FromSeconds(seconds), counted: false, playerFights: true));

    [Fact]
    public async Task NoCombatPlugin_WaitsForThePlayer()
    {
        Configuration configuration = new();
        configuration.General.CombatModule = ECombatModule.None;
        using ExternalOperationFixture fixture = new(configuration: configuration);

        Assert.True(fixture.Combat.Start(new()
        {
            ElementId = null,
            Sequence = 0,
            CompletionQuestVariablesFlags = [],
            SpawnType = EEnemySpawnType.OverworldEnemies,
            KillEnemyDataIds = [],
            ComplexCombatDatas = [],
            CombatItemUse = null,
        }));
        Assert.True(fixture.Combat.PlayerFights);
        // The first second still counts as walking there.
        await Task.Delay(1100);
        Assert.Equal(CombatController.EStatus.InCombat, fixture.Combat.Update());

        fixture.Condition[ConditionFlag.InCombat].Returns(true);
        Assert.Equal(CombatController.EStatus.InCombat, fixture.Combat.Update());

        fixture.Condition[ConditionFlag.InCombat].Returns(false);
        Assert.Equal(CombatController.EStatus.Complete, fixture.Combat.Update());

        fixture.Combat.Stop("Test");
        Assert.False(fixture.Combat.HasPendingCleanup);
    }

    [Theory]
    [InlineData(ECombatModule.BossMod, "Boss Mod is the combat plugin")]
    [InlineData(ECombatModule.WrathCombo, "Wrath Combo is the combat plugin")]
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
