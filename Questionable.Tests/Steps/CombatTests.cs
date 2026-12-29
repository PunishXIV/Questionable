using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.AutoGen;
using Questionable.Controller.Steps.Interactions;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CombatTests
{
    [Fact]
    public void FightAfterTalk_StillInteracts()
    {
        QuestStep step = new(EInteractionType.Combat, 2010249, null, 814) { EnemySpawnType = EEnemySpawnType.AfterInteraction };

        Assert.Equal(2010249u, Assert.IsType<Interact.Task>(Combat.Factory.Opener(null!, null!, step)).DataId);
    }

    [GameDataFact]
    public void BridgeFight_StartsWithSay()
    {
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var gameData = new QuestGameData(directory!);
        QuestStep step = Assert.Single(GameStages.Create(gameData).For(3358, 1)).ToStep();
        var manager = Substitute.For<IDataManager>();
        manager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().ReturnsForAnyArgs(gameData.GameData.GetExcelSheet<Lumina.Excel.Sheets.Quest>()!);
        manager.GetExcelSheet<QuestDialogueText>().ReturnsForAnyArgs(gameData.GameData.Excel.GetSheet<QuestDialogueText>(name: "quest/033/LucKza016_03358"));
        ExcelFunctions excel = new(manager, Substitute.For<ISeStringEvaluator>(), NullLogger<ExcelFunctions>.Instance);

        Assert.Equal(new Say.Task("Ismella"), Combat.Factory.Opener(excel, QuestTestData.CreateQuest(new QuestId(3358)), step));
    }
}
