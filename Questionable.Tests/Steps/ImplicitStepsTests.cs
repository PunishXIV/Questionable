using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Questionable.AutoGen;
using Questionable.Controller;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ImplicitStepsTests
{
    private static readonly StageTarget Near = new(EInteractionType.Interact, 300, 140, new(10, 0, 0));
    private static readonly StageTarget Far = new(EInteractionType.Interact, 400, 140, new(50, 0, 0));

    [Fact]
    public void EmptyStage_TakesTarget()
    {
        QuestRoot root = Root("""{"Sequence":2,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        QuestStep step = Assert.Single(root.QuestSequence[0].Steps);
        Assert.Equal((EInteractionType.Interact, 300u, Near.Position, 140u),
            (step.InteractionType, step.DataId!.Value, step.Position!.Value, step.TerritoryId));
        Assert.Empty(step.CompletionQuestVariablesFlags);
        Assert.True(root.QuestSequence[0].FromGameData);
    }

    [Fact]
    public void SetupSteps_ComeFirstWithoutFlags()
    {
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""");
        StageTarget setup = new(EInteractionType.CreateGearset, 0, 140, default) { Setup = new QuestStep(EInteractionType.CreateGearset, null, null, 140) };

        Assert.True(ImplicitSteps.Fill(root, _ => [setup, Near]));

        Assert.Equal([EInteractionType.CreateGearset, EInteractionType.Interact], root.QuestSequence[0].Steps.Select(x => x.InteractionType));
        Assert.All(root.QuestSequence[0].Steps, x => Assert.Empty(x.CompletionQuestVariablesFlags));
    }

    [Theory]
    [InlineData("{\"Sequence\":1,\"Steps\":[]}", "Complete the trial levequest, by hand or with Battlevest.")]
    [InlineData("{\"Sequence\":1,\"Comment\":\"Remove gear.\",\"Steps\":[]}", "Remove gear.")]
    public void TrialLeve_OwnTipWins(string stage, string comment)
    {
        QuestRoot root = Root(stage);

        Assert.True(ImplicitSteps.Fill(root, _ => [Near with { Type = EInteractionType.Instruction, DataId = 0 }]));

        Assert.Equal((EInteractionType.Instruction, comment),
            (Assert.Single(root.QuestSequence[0].Steps).InteractionType, root.QuestSequence[0].Steps[0].Comment));
    }

    [Fact]
    public void SetupAlone_DoesNotFill() =>
        Assert.False(ImplicitSteps.Fill(Root("""{"Sequence":1,"Steps":[]}"""),
            _ => [new StageTarget(EInteractionType.CreateGearset, 0, 140, default) { Setup = new QuestStep(EInteractionType.CreateGearset, null, null, 140) }]));

    [Theory]
    [InlineData("""{"Sequence":2}""", 0)]
    [InlineData("""{"Sequence":255}""", 1)]
    [InlineData("""{"Sequence":1,"Steps":[{"InteractionType":"None"}]}""", 1)]
    public void MissingOrWrittenSteps_Untouched(string json, int steps)
    {
        QuestRoot root = Root(json);

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        Assert.Equal(steps, root.QuestSequence[0].Steps.Count);
    }

    [Fact]
    public void NoTarget_ReportsUnfilled()
    {
        QuestRoot root = Root("""{"Sequence":2,"Steps":[]}""");

        Assert.False(ImplicitSteps.Fill(root, _ => []));
        Assert.Empty(root.QuestSequence[0].Steps);
    }

    [Fact]
    public void SeveralTargets_NearestFirst()
    {
        QuestRoot root = Root("""{"Sequence":1,"TerritoryId":140,"Steps":[{"InteractionType":"WalkTo","Position":[60,0,0]}]}""",
            """{"Sequence":2,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near, Far]));

        Assert.Equal([(400u, 4), (300u, 8)], Flags(root));
    }

    [Fact]
    public void SeveralTargets_TodoBeforeDistance()
    {
        QuestRoot root = Root("""{"Sequence":1,"TerritoryId":140,"Steps":[{"InteractionType":"WalkTo","Position":[60,0,0]}]}""",
            """{"Sequence":2,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near, Far with { Todo = 1 }]));

        Assert.Equal([(300u, 8), (400u, 4)], Flags(root));
    }

    [Fact]
    public void ShortEntry_MovesToStep()
    {
        QuestRoot root = Root("""{"Sequence":255,"DialogueChoices":[{"Type":"YesNo","Prompt":"TEXT_Q1"}],"NextQuestId":7,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        QuestStep step = Assert.Single(root.QuestSequence[0].Steps);
        Assert.Single(step.DialogueChoices);
        Assert.Equal(new QuestId(7), step.NextQuestId);
        Assert.Empty(root.QuestSequence[0].DialogueChoices);
        Assert.Null(root.QuestSequence[0].NextQuestId);
    }

    [Fact]
    public void StageAnswers_OnEveryTarget()
    {
        QuestRoot root = Root("""{"Sequence":2,"DialogueChoices":[{"Type":"List"},{"Type":"YesNo"}],"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near, Far]));

        Assert.Equal([2, 2], root.QuestSequence[0].Steps.Select(x => x.DialogueChoices.Count));
    }

    [Fact]
    public void StageAnswer_ReachesPersonOnTheWay()
    {
        QuestRoot root = Root("""{"Sequence":2,"DialogueChoices":[{"Type":"List","DataId":300},{"Type":"YesNo","DataId":400}],"Steps":[]}""");
        QuestStep onTheWay = new(EInteractionType.AcceptQuest, 300, Vector3.Zero, 140);

        ImplicitSteps.Fill(root, _ => [new(EInteractionType.AcceptQuest, 0, 140, default) { Setup = onTheWay }, Far]);

        Assert.Equal(EDialogChoiceType.List, Assert.Single(root.QuestSequence[0].Steps[0].DialogueChoices).Type);
    }

    [Fact]
    public void ShortPlace_ReplacesMarker()
    {
        QuestRoot root = Root("""{"Sequence":2,"Position":[7,8,9],"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        Assert.Equal(new Vector3(7, 8, 9), Assert.Single(root.QuestSequence[0].Steps).Position);
        Assert.Null(root.QuestSequence[0].Position);
    }

    [Theory]
    [InlineData(EInteractionType.Interact, true)]
    [InlineData(EInteractionType.WalkTo, true)]
    [InlineData(EInteractionType.Combat, false)]
    public void ShortBattle_StartsAtTalk(EInteractionType type, bool expected)
    {
        QuestRoot root = Root("""{"Sequence":2,"SinglePlayerDutyOptions":{"Enabled":true,"Index":1},"Steps":[]}""");

        Assert.Equal(expected, ImplicitSteps.Fill(root, _ => [Near with { Type = type }]));

        Assert.Equal(expected ? 1 : 0, root.QuestSequence[0].Steps
            .Count(x => x is { InteractionType: EInteractionType.SinglePlayerDuty, DataId: 300, SinglePlayerDutyIndex: 1 }));
    }

    [Fact]
    public void StageSettings_MoveToStep()
    {
        QuestRoot root = Root("""
            {"Sequence":2,"Comment":"Tip","Mount":false,"TargetTerritoryId":198,"DelaySecondsAtStart":2,"PointMenuChoices":[0,1],
             "SkipConditions":{"StepIf":{"Flying":"Locked"}},"Steps":[]}
            """);

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        QuestSequence stage = root.QuestSequence[0];
        QuestStep step = Assert.Single(stage.Steps);
        Assert.Equal((300u, false, (ushort)198, 2f), (step.DataId!.Value, step.Mount!.Value, step.TargetTerritoryId!.Value, step.DelaySecondsAtStart!.Value));
        Assert.Equal("Tip", step.Comment);
        Assert.Equal([0u, 1u], step.PointMenuChoices);
        Assert.NotNull(step.SkipConditions);
        Assert.Equal((null, null, null, null, 0),
            (stage.Mount, stage.TargetTerritoryId, stage.DelaySecondsAtStart, stage.SkipConditions, stage.PointMenuChoices.Count));
    }

    [Theory]
    [InlineData(EInteractionType.Combat, true)]
    [InlineData(EInteractionType.Interact, false)]
    public void StageFight_ReplacesEnemies(EInteractionType type, bool expected)
    {
        QuestRoot root = Root("""
            {"Sequence":2,"ComplexCombatData":[{"DataId":7}],"CombatItemUse":{"ItemId":9,"Condition":"Health%","Value":50},"Steps":[]}
            """);

        Assert.Equal(expected, ImplicitSteps.Fill(root, _ => [Near with { Type = type, Enemies = [5] }]));

        Assert.Equal(expected ? 1 : 0, root.QuestSequence[0].Steps
            .Count(x => x is { KillEnemyDataIds.Count: 0, CombatItemUse.ItemId: 9 } && x.ComplexCombatData.Single().DataId == 7));
    }

    [Theory]
    [InlineData(92, true)]
    [InlineData(93, false)]
    public void StageDuty_MustMatchGame(uint duty, bool expected)
    {
        QuestRoot root = Root("""{"Sequence":2,"DutyOptions":{"ContentFinderConditionId":92,"Enabled":true,"LowPriority":true},"Steps":[]}""");

        Assert.Equal(expected, ImplicitSteps.Fill(root, _ => [new StageTarget(EInteractionType.Duty, 0, 0, default) { Duty = duty }]));

        Assert.Equal(expected ? 1 : 0, root.QuestSequence[0].Steps.Count(x => x.DutyOptions is { LowPriority: true }));
    }

    [Fact]
    public void DutyTarget_StaysInLastZone()
    {
        QuestRoot root = Root("""{"Sequence":1,"TerritoryId":140,"Steps":[{"InteractionType":"WalkTo","Position":[60,0,0]}]}""",
            """{"Sequence":2,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [new StageTarget(EInteractionType.Duty, 0, 0, default) { Duty = 92 }]));

        QuestStep step = Assert.Single(root.QuestSequence[1].Steps);
        Assert.Equal((null, null, 140u, 92u, true),
            (step.DataId, step.Position, step.TerritoryId, step.DutyOptions!.ContentFinderConditionId, step.DutyOptions.Enabled));
    }

    [Theory]
    [InlineData("""{"Sequence":2,"Position":[7,8,9],"Steps":[]}""")]
    [InlineData("""{"Sequence":2,"SinglePlayerDutyOptions":{"Enabled":true},"Steps":[]}""")]
    [InlineData("""{"Sequence":2,"TargetTerritoryId":130,"Steps":[]}""")]
    public void ShortEntryWithSeveralTargets_Unfilled(string json) =>
        Assert.False(ImplicitSteps.Fill(Root(json), _ => [Near, Far]));

    [Fact]
    public void MountAndDelay_GoOnEveryTarget()
    {
        QuestRoot root = Root("""{"Sequence":2,"Mount":false,"DelaySecondsAtStart":3,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near, Far]));

        Assert.Equal([(false, 3f), (false, 3f)], root.QuestSequence[0].Steps.Select(x => (x.Mount, x.DelaySecondsAtStart)));
        Assert.Null(root.QuestSequence[0].Mount);
    }

    [Fact]
    public void NamedTargets_TalkFirstWithoutWaiting()
    {
        StageTarget guide = new(EInteractionType.Interact, 1, 130, Vector3.One);
        QuestRoot root = Root("""{"Sequence":2,"Mount":false,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => StageTargets.Named([Near, Far], [guide.DataId, Far.DataId], x => x == guide.DataId ? guide : null)));

        Assert.Equal([(1u, 130u), (Far.DataId, Far.TerritoryId)], root.QuestSequence[0].Steps.Select(x => (x.DataId!.Value, x.TerritoryId)));
        Assert.All(root.QuestSequence[0].Steps, x => Assert.Empty(x.CompletionQuestVariablesFlags));
        Assert.All(root.QuestSequence[0].Steps, x => Assert.False(x.Mount));
    }

    [Fact]
    public void NamedTargets_KeepTheirOrder()
    {
        Assert.Equal([(Far.DataId, (byte)0), (Near.DataId, (byte)1)],
            StageTargets.Named([Near, Far], [Far.DataId, Near.DataId], _ => null).Select(x => (x.DataId, x.Todo)));
        Assert.Empty(StageTargets.Named([Near], [Near.DataId, 1], _ => null));
    }

    [Fact]
    public void CheckedQuests_HaveNoFile()
    {
        CheckedQuests listed = Listed();
        HashSet<string> files = [.. typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
            .Where(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal)).Select(x => new EmbeddedQuest(x).ShortName.Split('_', 2)[0])];

        Assert.NotEmpty(listed.Quests);
        Assert.DoesNotContain(listed.Quests.Keys, x => files.Contains(x.ToString(CultureInfo.InvariantCulture)));
        Assert.All(listed.NotInterruptible, x => Assert.True(listed.Quests.ContainsKey(x)));
        Assert.All(listed.NextQuests.Keys, x => Assert.True(listed.Quests.ContainsKey(x)));
        Assert.All([.. listed.Comments!.Keys, .. listed.StageComments!.Keys], x => Assert.True(listed.Quests.ContainsKey(x)));
        Assert.All([.. listed.PickUps!.Keys, .. listed.Attunes!.Keys, .. listed.Targets!.Keys],
            x => Assert.True(listed.Quests.ContainsKey(x) || files.Contains(x.ToString(CultureInfo.InvariantCulture))));
    }

    [Fact]
    public void ListedTexts_ReachTheirSteps()
    {
        QuestRoot root = new CheckedQuests([], [], [], Comments: new() { [18] = "Quest" }, StageComments: new() { [18] = new() { [1] = "Stage" } }).CreateRoot(18, [0, 1]);

        Assert.True(ImplicitSteps.Fill(root, _ => [Near]));

        Assert.Equal(("Quest", null, "Stage"), (root.Comment, root.QuestSequence[0].Steps[0].Comment, root.QuestSequence[1].Steps[0].Comment));
    }

    [Fact]
    public void UnclearStage_IsUnfilled()
    {
        QuestRoot root = ImplicitSteps.EmptyRoot([0, 1]);

        Assert.False(ImplicitSteps.Fill(root, x => x == 0 ? [Near] : []));

        Assert.Equal([false, true], root.QuestSequence.Select(x => x.Unfilled));
    }

    private static CheckedQuests Listed()
    {
        using Stream stream = typeof(EmbeddedQuest).Assembly.GetManifestResourceStream(CheckedQuests.FileName)!;
        return CheckedQuests.Read(stream);
    }

    [GameDataFact]
    public void Delivery_GetsSheetItem()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);

        Check(4133, EInteractionType.Craft, 35588, 0);
        Check(4158, EInteractionType.Gather, 35603, 600);
        Check(4165, EInteractionType.Fish, 35607, 503);
        Check(4980, EInteractionType.Craft, 43894, 0);
        Check(4991, EInteractionType.Gather, 43900, 600);
        Check(4997, EInteractionType.Fish, 43903, 47);

        void Check(ushort id, EInteractionType type, uint itemId, int collectability)
        {
            IReadOnlyList<StageTarget> targets = stages.For(id, 255);
            QuestStep step = targets[0].Setup!;
            GatheredItem? gathered = step.ItemsToGather.SingleOrDefault();

            Assert.Equal((type, itemId, 6, collectability),
                (step.InteractionType, step.ItemId ?? gathered!.ItemId, step.ItemCount ?? gathered!.ItemCount, gathered?.Collectability ?? 0));
            Assert.Equal(EExtraSkipCondition.NewGamePlus, step.SkipConditions!.StepIf!.ExtraCondition);
            Assert.Equal(EInteractionType.CompleteQuest, Assert.Single(targets.Skip(1)).Type);
            Assert.False(stages.NeedsPath(id));
        }
    }

    [GameDataFact]
    public void DeliveryNpcStory_KeepsItsItem()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);

        QuestStep step = Assert.Single(GameStages.Create(gameData).For(4136, 255).Select(x => x.Setup).OfType<QuestStep>());

        Assert.Equal((35836u, 1, null), (step.ItemId!.Value, step.ItemCount!.Value, step.SkipConditions));
    }

    [GameDataFact]
    public void HandIns_ReadFromGame()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Steps(ushort id, byte stage) => [.. stages.For(id, stage).Select(x => x.Setup ?? x.ToStep())
            .Select(x => $"{x.InteractionType} {x.DataId ?? x.ItemId ?? x.ItemsToGather.FirstOrDefault()?.ItemId}{string.Concat(x.RequiredQuestAcceptedJob.Select(y => $" {y}"))}")];

        Assert.Equal(["Gather 29517 Miner", "Gather 29543 Botanist", "Fish 29569 Fisher", "CompleteQuest 1032643"], Steps(3806, 255));
        Assert.Equal(["Interact 1025770 DoH", "Craft 22725 DoH", "Gather 22621 Miner", "Gather 22647 Botanist", "Fish 22673 Fisher", "Interact 1025769"], Steps(3103, 2));
        Assert.Equal(["Interact 1025642 DoH", "Craft 22726 DoH", "Gather 22622 Miner", "Gather 22648 Botanist", "Fish 22674 Fisher", "CompleteQuest 1025602"], Steps(3105, 255));
        Assert.Equal("Interact 1044042", Steps(4607, 1)[^1]);
        Assert.Equal(["EquipRecommended ", "Gather 5124", "CompleteQuest 1002298"], Steps(602, 255));
        Assert.True(stages.NeedsPath(232));
        Assert.Equal(["Craft 2670", "Craft 3322", "CompleteQuest 1003818"], Steps(590, 255));
        Assert.Equal((5276u, 12, EItemQuality.Any), Craft(135));
        Assert.Equal((3823u, 1, EItemQuality.HQ), Craft(593));
        Assert.Equal(["SwitchClass ", "Combat "], Steps(1503, 1));
        Assert.Equal(["WalkTo ", "Craft 8110", "CompleteQuest 1009214"], Steps(1503, 255));
        Assert.StartsWith("Craft ", Steps(1498, 255)[0], StringComparison.Ordinal);
        Assert.Equal(["Action ", "CompleteQuest 1053331"], Steps(5414, 255));
        Assert.Equal(["Action ", "Interact 1056834"], Steps(5484, 4));
        Assert.Equal(["CompleteQuest 1055138"], Steps(5484, 255));
        Assert.Equal(["Interact 2015115"], Steps(5451, 2));
        Assert.Equal(["CompleteQuest 1053331"], Steps(5411, 255));

        (uint, int, EItemQuality) Craft(ushort id)
        {
            QuestStep step = stages.For(id, 255)[0].Setup!;
            return (step.ItemId!.Value, step.ItemCount!.Value, step.ItemQuality);
        }
    }

    [GameDataFact]
    public void LedWalks_ReadFromGame()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Steps(ushort id, byte stage) => [.. stages.For(id, stage).Select(x => x.Setup ?? x.ToStep())
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.InteractionType} {x.DataId} {x.Position!.Value.X:F0},{x.Position!.Value.Z:F0} {x.StopDistance}"))];

        Assert.Equal(["Interact 1046646 567,237 ", "WalkTo 1046646 563,192 5", "WalkTo  585,189 ", "Interact 1046647 585,189 "], Steps(4885, 3));
        Assert.Equal(["Interact 1046647 585,189 ", "WalkTo 1046647 573,172 5", "WalkTo  576,157 ", "Interact 1046648 576,157 "], Steps(4885, 5));
        Assert.Equal(["Interact 1039985 -190,420 ", "WalkTo 1039985 105,455 5", "WalkTo  44,524 ", "Interact 1039986 44,524 "], Steps(4397, 5));
        Assert.Equal(["Interact 1046885 537,658 ", "WalkTo 1046885 564,613 5", "WalkTo  566,564 ", "Interact 1046884 566,564 "], Steps(4893, 2));
        Assert.Equal(["Interact 1039353 -308,414 ", "WalkTo 1039353 -322,98 5", "Interact 1039355 -319,-9 "], Steps(4233, 2));
        Assert.Equal(["Interact 1039880 -308,366 "], Steps(4387, 4));
        Assert.Equal(["Interact 1039882 -305,367 ", "WalkTo 1039882 -126,233 5", "WalkTo  67,150 ", "Interact 1039880 67,150 "], Steps(4387, 5));
    }

    [GameDataFact]
    public void RandomTargets_ReadFromGame()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""");
        Assert.True(ImplicitSteps.Fill(root, x => stages.For(1234, x)));

        QuestStep step = root.QuestSequence[0].Steps.Single(x => x.DataId == 2003022);
        Assert.Equal(6, step.RequiredQuestVariables.Count);
        Assert.Equal([(null, (byte?)2), (null, (byte?)3), (null, (byte?)5)], step.RequiredQuestVariables[1]!.Select(x => (x.High, x.Low)));

        QuestRoot both = Root("""{"Sequence":1,"Steps":[]}""");
        Assert.True(ImplicitSteps.Fill(both, x => stages.For(3052, x)));
        Assert.Equal([(1, null, (byte?)2, EEmote.Soothe), (1, null, (byte?)1, EEmote.Soothe), (2, (byte?)2, null, EEmote.Rally), (2, (byte?)1, null, EEmote.Rally)],
            both.QuestSequence[0].Steps.OrderBy(x => x.DataId).Select(x => x.RequiredQuestVariables.Select((y, i) => (y, i)).Single(y => y.y != null) is var (values, variable)
                ? (variable, values![0].High, values[0].Low, x.Emote!.Value) : default));
    }

    [GameDataFact]
    public void Companions_LeftOutInGame()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        IReadOnlyList<QuestStep> Steps(ushort id, byte stage)
        {
            QuestRoot root = Root($"{{\"Sequence\":{stage},\"Steps\":[]}}");
            Assert.True(ImplicitSteps.Fill(root, x => stages.For(id, x)));
            return [.. root.QuestSequence[0].Steps];
        }

        Assert.Equal([1037078u, 1037079u], Steps(4360, 2).Select(x => x.DataId!.Value).Order());
        Assert.Equal([1023570u], Steps(2951, 6).Select(x => x.DataId!.Value));
        // A quest with more than eight bits keeps the first ones in another byte.
        Assert.Equal([(4, 128), (4, 64), (4, 32), (5, 16)], Steps(852, 2).OrderBy(x => x.DataId)
            .Select(x => x.CompletionQuestVariablesFlags).Select(x => (Byte: x.ToList().FindIndex(y => y != null), x))
            .Select(x => (x.Byte, (x.x[x.Byte]!.High!.Value << 4) + x.x[x.Byte]!.Low!.Value)));
        Assert.Empty(Steps(1004, 255)[0].CompletionQuestVariablesFlags);
    }

    [Theory]
    [InlineData(EInteractionType.Interact, true, false)]
    [InlineData(EInteractionType.Say, true, false)]
    [InlineData(EInteractionType.Emote, true, false)]
    [InlineData(EInteractionType.UseItem, true, true)]
    [InlineData(EInteractionType.Interact, false, true)]
    public void SpareTargets_TriedInTurn(EInteractionType type, bool spare, bool waits)
    {
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""");
        StageTarget first = Near with { Type = type, Spare = spare, Enough = new(1, [(5, 128)]) };

        Assert.True(ImplicitSteps.Fill(root, _ => [first, first with { DataId = 301 }]));

        Assert.All(root.QuestSequence[0].Steps, x =>
        {
            Assert.Equal(waits, x.CompletionQuestVariablesFlags.Any(y => y != null));
            Assert.Equal(!waits, x.SkipConditions?.StepIf?.CompletionQuestVariablesFlags.Any(y => y != null) == true);
            Assert.Equal(spare, x.Enough != null);
        });
    }

    [GameDataFact]
    public void OneOfThree_TriedInTurn()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);

        Assert.Equal([true, true, true, false, false, false], new (ushort Quest, byte Stage)[] { (2496, 3), (2500, 3), (3023, 1), (3052, 1), (4360, 2), (852, 2) }
            .Select(x => stages.For(x.Quest, x.Stage).Where(y => y.Setup == null).All(y => y.Spare)));
    }

    [Fact]
    public void ZoneAfterDuty_NeedsNoSpot()
    {
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""", """{"Sequence":2,"Steps":[]}""", """{"Sequence":3,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, x => x switch
        {
            1 => [Near with { TerritoryId = 212 }],
            2 => [new StageTarget(EInteractionType.Duty, 0, 0, default) { Duty = 92 }],
            _ => [new StageTarget(EInteractionType.WalkTo, 0, 212, Vector3.One) { EntersZone = true }],
        }));

        QuestStep step = Assert.Single(root.QuestSequence[2].Steps);
        Assert.Equal((EInteractionType.WalkTo, 212u, (ushort?)212, (Vector3?)null), (step.InteractionType, step.TerritoryId, step.TargetTerritoryId, step.Position));
    }

    [Theory]
    [InlineData(140u, 140u, 212)]
    [InlineData(212u, 212u, null)]
    public void ZoneEntry_LeavesFromLastZone(uint from, uint zone, int? target)
    {
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""", """{"Sequence":2,"Steps":[]}""", """{"Sequence":3,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, x => x switch
        {
            1 => [Near with { TerritoryId = from }],
            2 => [new StageTarget(EInteractionType.WalkTo, 0, 212, Vector3.One) { EntersZone = true }],
            _ => [new StageTarget(EInteractionType.Duty, 0, 0, default) { Duty = 92 }],
        }));

        QuestStep step = root.QuestSequence[1].Steps[0];
        Assert.Equal((zone, target, target == null), (step.TerritoryId, (int?)step.TargetTerritoryId, step.Position != null));
        Assert.Equal(212u, root.QuestSequence[2].Steps[0].TerritoryId);
    }

    [Theory]
    [InlineData(true, true, EInteractionType.WalkTo)]
    [InlineData(true, false, EInteractionType.Interact)]
    [InlineData(false, true, EInteractionType.Interact)]
    public void OwnSpotInArea_WalksThere(bool inArea, bool ownSpot, EInteractionType type)
    {
        QuestRoot root = Root($$"""{"Sequence":1,{{(ownSpot ? "\"Position\":[4,5,6]," : "")}}"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Near with { InArea = inArea }]));

        QuestStep step = Assert.Single(root.QuestSequence[0].Steps);
        Assert.Equal((type, type == EInteractionType.WalkTo, ownSpot), (step.InteractionType, step.DataId == null, step.Position == new Vector3(4, 5, 6)));
    }

    [Fact]
    public void KnownArea_NeedsNoOwnSpot()
    {
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [new(EInteractionType.WalkTo, 0, 140, Vector3.One)]));
        Assert.Equal(Vector3.One, Assert.Single(root.QuestSequence[0].Steps).Position);
    }

    [Theory]
    [InlineData("", 7u)]
    [InlineData("\"CombatItemUse\":{\"ItemId\":9,\"Condition\":\"Health%\",\"Value\":20},", 9u)]
    public void WeakenItem_FileComesFirst(string stage, uint item)
    {
        QuestRoot root = Root("{\"Sequence\":1," + stage + "\"Steps\":[]}");

        Assert.True(ImplicitSteps.Fill(root, _ =>
            [new(EInteractionType.Combat, 0, 140, Vector3.One) { Spawn = EEnemySpawnType.OverworldEnemies, Enemies = [300], WeakenItem = 7 }]));
        Assert.Equal(item, Assert.Single(root.QuestSequence[0].Steps).CombatItemUse?.ItemId);
    }

    [Theory]
    [InlineData("\"Position\":[4,5,6],", true)]
    [InlineData("", false)]
    public void AreaAlone_NeedsOwnSpot(string stage, bool filled)
    {
        QuestRoot root = Root("{\"Sequence\":1," + stage + "\"Steps\":[]}");

        Assert.Equal(filled, ImplicitSteps.Fill(root, _ => [new(EInteractionType.WalkTo, 0, 140, Vector3.One) { InArea = true }]));
        Assert.Equal(filled ? 1 : 0, root.QuestSequence[0].Steps.Count);
    }

    [Theory]
    [InlineData("Interact", true)]
    [InlineData("WaitForNpcAtPosition", false)]
    public void MissingPosition_FilledForNpcCalls(string type, bool filled)
    {
        QuestRoot root = Root($"{{\"Sequence\":1,\"TerritoryId\":128,\"Steps\":[{{\"DataId\":1000972,\"InteractionType\":\"{type}\"}}]}}");

        Assert.True(ImplicitSteps.Place(root, (_, _) => Vector3.One));
        Assert.Equal(filled ? Vector3.One : null, root.QuestSequence[0].Steps[0].Position);
        root.QuestSequence[0].Steps[0].Position = null;
        Assert.Equal(!filled, ImplicitSteps.Place(root, (_, _) => null));
    }

    [GameDataFact]
    public void Duties_RunOnlyWhereSolo()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);

        Assert.Equal([true, true, false, false],
        [
            stages.Automatic(4), // Sastasha
            stages.Automatic(92), // the Labyrinth of the Ancients
            stages.Automatic(220), // Dun Scaith
            stages.Automatic(886), // Mount Ordeals
        ]);
    }

    [GameDataFact]
    public void FirstGear_OnlyForNewClasses()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Steps(ushort id) => [.. stages.For(id, 0).Select(x => x.Setup ?? x.ToStep()).Select(x => $"{x.InteractionType} {x.ItemId}".Trim())];

        Assert.Equal(["EquipItem 2314", "CreateGearset", "EquipRecommended", "UpdateGearset", "AcceptQuest"], Steps(205));
        Assert.Equal(["EquipItem 4544", "UpdateGearset", "AcceptQuest"], Steps(1050));
        Assert.Equal(["EquipItem 4550", "CreateGearset", "EquipRecommended", "UpdateGearset", "AcceptQuest"], Steps(1098));
        Assert.Equal(["EquipItem 20388", "CreateGearset", "UseItem 20620", "EquipRecommended", "UpdateGearset", "AcceptQuest"], Steps(2560));
        Assert.Equal(["AcceptQuest"], Steps(3019));
        Assert.Equal(["AcceptQuest"], Steps(1055));
    }

    [GameDataFact]
    public void QuestOutfit_OnAndOffAgain()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Gear(ushort id, byte stage) => [.. stages.For(id, stage).Select(x => x.Setup).OfType<QuestStep>().Select(x => $"{x.InteractionType} {x.ItemId} {x.TerritoryId}")];

        Assert.Equal(["EquipItem 20596 1", "EquipItem 20597 1", "EquipItem 20598 1", "EquipItem 20599 1", "EquipItem 20600 1"], Gear(2496, 5));
        Assert.Equal(["EquipRecommended  1"], Gear(2496, 6));
        Assert.Empty(Gear(2496, 255));
        Assert.Empty(Gear(574, 2)); // Worn again at stage 3
        Assert.Equal(["EquipItem 2995 1", "EquipItem 3306 1"], Gear(574, 3));
        Assert.Empty(Gear(1119, 11)); // A Relic Reborn (Bravura)
        Assert.Empty(Gear(1052, 4)); // Looking the Part
    }

    [GameDataFact]
    public void TrialLeve_WaitsAtItsStart()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Steps(ushort id, byte stage) => [.. stages.For(id, stage).Select(x => x.Setup ?? x.ToStep())
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.InteractionType} {x.TargetClass} {x.DataId} {x.TerritoryId} {x.Position?.X:0}"))];

        Assert.Equal(["SwitchClass ConfiguredCombatJob  132 ", "AcceptQuest None 1000101 132 25"], Steps(220, 0));
        Assert.Equal(["Interact None 1000105 148 55"], Steps(220, 1));
        Assert.Equal(["Instruction None  148 -136"], Steps(220, 2));
        Assert.Equal(["Instruction None  137 98"], Steps(14, 1));
        Assert.Equal(["Instruction None  155 332"], Steps(16, 1));
        Assert.DoesNotContain(stages.For(2106, 0), x => x.Setup != null); // Leves of Ishgard
    }

    [GameDataFact]
    public void SmallAmbush_FoughtBeforeTheTalk()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        QuestRoot root = Root("""{"Sequence":1,"Steps":[]}""");
        Assert.True(ImplicitSteps.Fill(root, x => stages.For(886, x)));

        Assert.Equal(["Combat AutoOnEnterArea  51,349 724 725", "Interact  1006731 52,348 "], root.QuestSequence[0].Steps.Select(x =>
            string.Create(CultureInfo.InvariantCulture, $"{x.InteractionType} {x.EnemySpawnType} {x.DataId} {x.Position!.Value.X:F0},{x.Position!.Value.Z:F0} {string.Join(' ', x.KillEnemyDataIds)}")));
        Assert.All(root.QuestSequence[0].Steps, x => Assert.Empty(x.CompletionQuestVariablesFlags));
        Assert.Equal([EInteractionType.Interact], stages.For(53, 3).Select(x => x.Type)); // Back and Fourth
        Assert.True(Assert.Single(Listed().TargetsOf(939, 1, stages)).Ambush); // By the Lights of Ishgard
        Assert.False(stages.For(939, 255)[0].Ambush);
        Assert.Equal([EInteractionType.CompleteQuest], stages.For(2422, 255).Select(x => x.Type)); // its area has no enemies
        Assert.All(stages.For(3047, 1), x => Assert.NotNull(x.Rolls)); // Out for Delivery, one of three at random
    }

    [GameDataFact]
    public void FieldZone_EntersFirst()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        string[] Steps(ushort id, byte stage) => [.. stages.For(id, stage).Select(x => x.Setup ?? x.ToStep())
            .Select(x => $"{x.InteractionType} {x.DataId} {x.SkipConditions?.StepIf?.InTerritory.FirstOrDefault()}".Trim())];

        Assert.Equal(["Interact 1032080 920", "AcceptQuest 1032428"], Steps(3942, 0));
        Assert.Equal(["Interact 1032080 975", "CompleteQuest 1036752"], Steps(4084, 255));
        Assert.Equal(["AcceptQuest 1000254"], Steps(1067, 0));
    }

    [GameDataFact]
    public void PickUp_AcceptsAtQuestGiver()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);

        QuestStep step = GameStages.Create(gameData).PickUp(1431)!.Value.Setup!;

        Assert.Equal((EInteractionType.AcceptQuest, 1005411u, 128u), (step.InteractionType, step.DataId!.Value, step.TerritoryId));
        Assert.Equal(new QuestId(1431), step.PickUpQuestId);
        Assert.Null(GameStages.Create(gameData).PickUp(65000));
    }

    [GameDataFact]
    public void Attune_KnowsZoneAndKind()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);

        Assert.Equal([(EInteractionType.AttuneAethernetShard, 131u)], Steps(EAetheryteLocation.UldahWeaver, true));
        Assert.Equal([(EInteractionType.AttuneAetheryte, 130u)], Steps(EAetheryteLocation.Uldah, false));
        Assert.Equal([(EInteractionType.AttuneAetheryte, 130u), (EInteractionType.RegisterFreeOrFavoredAetheryte, 130u)], Steps(EAetheryteLocation.Uldah, true));
        Assert.Empty(stages.Attune(65000, false));

        IEnumerable<(EInteractionType, uint)> Steps(EAetheryteLocation place, bool favored) =>
            stages.Attune((ushort)place, favored).Select(x => (x.Setup!.InteractionType, x.Setup.TerritoryId));
    }

    [Theory]
    [InlineData("205", true)]
    [InlineData("206", false)]
    public void EnemyPositions_OneFightEach(string enemy, bool fills)
    {
        QuestRoot root = Root($$"""{"Sequence":2,"EnemyPositions":{"351":[1,2,3],"{{enemy}}":[9,2,3]},"Steps":[]}""");
        StageTarget hunt = Near with { DataId = 0, Type = EInteractionType.Combat, Enemies = [351, 205], Counts = [new(0, false, 3), new(1, true, 3)] };

        Assert.Equal(fills, ImplicitSteps.Fill(root, _ => [hunt]));

        IList<QuestStep> steps = root.QuestSequence[0].Steps;
        Assert.Equal(fills ? [(351u, new Vector3(1, 2, 3)), (205u, new Vector3(9, 2, 3))] : [], steps.Select(x => (x.ComplexCombatData.Single().DataId, x.Position!.Value)));
        Assert.Equal(fills ? ["3L", "3H"] : [], steps.Select(x => x.CompletionQuestVariablesFlags.Single(y => y != null)!.ToString()));
    }

    [Theory]
    [InlineData("""{"Sequence":2,"Steps":[]}""", 10f)]
    [InlineData("""{"Sequence":2,"Position":[1,2,3],"Steps":[]}""", null)]
    [InlineData("""{"Sequence":2,"EnemyPositions":{"351":[1,2,3]},"Steps":[]}""", null)]
    public void PlacedFight_StaysExact(string stage, float? distance)
    {
        QuestRoot root = Root(stage);
        StageTarget hunt = Near with
        {
            DataId = 0, Type = EInteractionType.Combat, Spawn = EEnemySpawnType.OverworldEnemies, Enemies = [351], Counts = [new(0, false, 3)], Range = 10,
        };

        Assert.True(ImplicitSteps.Fill(root, _ => [hunt]));

        Assert.Equal(distance, Assert.Single(root.QuestSequence[0].Steps).StopDistance);
    }

    [GameDataFact]
    public void MarkerFights_TakeNearbyGround()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);

        Assert.Equal([10f, 10f, null, null], new ushort[] { 3352, 3562, 2130, 3545 }.Select(x => Assert.Single(stages.For(x, 1)).ToStep().StopDistance));
    }

    [GameDataFact]
    public void KillsWithOwnTodo_BesideOthers()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        QuestRoot root = Root("""{"Sequence":2,"EnemyPositions":{"179":[1,2,3],"7":[9,2,3]},"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, x => stages.For(3858, x)));

        IList<QuestStep> steps = root.QuestSequence[0].Steps;
        Assert.Equal([(0u, 179), (0u, 7), (2001913u, 0), (2001914u, 0), (2001915u, 0)],
            steps.Select(x => (x.DataId ?? 0, (int)x.ComplexCombatData.Sum(y => y.DataId))).OrderBy(x => x.Item1).ThenByDescending(x => x.Item2));
        Assert.All(steps, x => Assert.Contains(x.CompletionQuestVariablesFlags, y => y != null));
        Assert.Equal([new Vector3(1, 2, 3), new Vector3(9, 2, 3)], steps.Where(x => x.DataId == null).Select(x => x.Position!.Value).OrderBy(x => x.X));
    }

    [Fact]
    public void StageDelay_OnFirstStep()
    {
        QuestRoot root = Root("""{"Sequence":2,"DelaySecondsAtStart":3,"Steps":[]}""");

        Assert.True(ImplicitSteps.Fill(root, _ => [Far with { Setup = new QuestStep(EInteractionType.AttuneAethernetShard, null, null, 140) }, Near]));

        Assert.Equal([3f, null], root.QuestSequence[0].Steps.Select(x => x.DelaySecondsAtStart));
    }

    [GameDataFact]
    public void Extras_AlsoForQuestWithFile()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        var registry = (QuestRegistry)RuntimeHelpers.GetUninitializedObject(typeof(QuestRegistry));
        Set("_stageTargets", GameStages.Create(gameData));
        QuestRegistry.Loaded loaded = new()
        {
            Listed = new CheckedQuests([], [], [], new() { [801] = new() { [1] = [802] } }, new() { [801] = new() { [1] = [9] } }),
        };
        QuestInfo info = TestQuestInfo.Create(801);

        typeof(QuestRegistry).GetMethod("AddQuest", BindingFlags.Instance | BindingFlags.NonPublic,
                [typeof(QuestRegistry.Loaded), typeof(ElementId), typeof(QuestRoot), typeof(IQuestInfo), typeof(Quest.ESource)])!
            .Invoke(registry, [loaded, info.QuestId, ImplicitSteps.EmptyRoot([1]), info, Quest.ESource.ProjectDirectory]);

        Assert.True(loaded.Quests.TryGetValue(info.QuestId, out Quest? quest));
        IList<QuestStep> steps = quest.Root.QuestSequence[0].Steps;
        Assert.Equal(new QuestId(802), steps[0].PickUpQuestId);
        Assert.Equal(EAetheryteLocation.Uldah, steps[1].Aetheryte);
        Assert.True(steps.Count > 2);

        void Set(string field, object value) =>
            typeof(QuestRegistry).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(registry, value);
    }

    [GameDataFact]
    public void ShippedEmptySequences_AreFillable()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        CheckedQuests listed = Listed();
        int checkedSequences = 0;
        foreach (string resource in typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
                     .Where(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal) && x.EndsWith(".json", StringComparison.Ordinal)))
        {
            var embedded = new EmbeddedQuest(resource);
            if (!ushort.TryParse(embedded.ShortName.Split('_', 2)[0], NumberStyles.None, CultureInfo.InvariantCulture, out ushort id))
                continue;
            using Stream stream = embedded.OpenStream();
            var root = JsonSerializer.Deserialize<QuestRoot>(stream)!;
            Assert.True(ImplicitSteps.Place(root, stages.SpotOf), $"{embedded.ShortName}: a step has no position and the game data doesn't know it either");
            Assert.True(ImplicitSteps.Fill(root, x => listed.TargetsOf(id, x, stages)), $"{embedded.ShortName}: game data can't fill its empty sequence");
            checkedSequences += root.QuestSequence.Count(x => x.FromGameData);
        }

        foreach (ushort id in listed.Quests.Keys)
        {
            QuestRoot root = listed.CreateRoot(id, stages.Stages(id));
            Assert.True(root.QuestSequence.Count > 0 && ImplicitSteps.Fill(root, x => listed.TargetsOf(id, x, stages)), $"{id}: game data can't fill this checked quest");
            checkedSequences += root.QuestSequence.Count;
        }

        Assert.True(checkedSequences > 15000, string.Create(CultureInfo.InvariantCulture, $"Only {checkedSequences} empty sequences were checked"));
    }

    private static IEnumerable<(uint, int)> Flags(QuestRoot root) =>
        root.QuestSequence[1].Steps.Select(x => (x.DataId!.Value, (int)x.CompletionQuestVariablesFlags[5]!.High!.Value));

    private static QuestRoot Root(params string[] sequences) =>
        new() { QuestSequence = [.. sequences.Select(x => JsonSerializer.Deserialize<QuestSequence>(x)!)] };
}
