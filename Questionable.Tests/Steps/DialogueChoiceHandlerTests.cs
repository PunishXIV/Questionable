using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;
using Lumina.Text.ReadOnly;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller;
using Questionable.Controller.GameUi;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class DialogueChoiceHandlerTests
{
    [GameDataFact]
    public void GoldSaucerMenu_MatchesWarp()
    {
        NoPluginsInstalled.Ensure();
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        var manager = Substitute.For<IDataManager>();
        manager.GetExcelSheet<Lumina.Excel.Sheets.Warp>().Returns(data.GetExcelSheet<Lumina.Excel.Sheets.Warp>());
        var resolver = new TravelDestinationResolver(manager, NullLogger<TravelDestinationResolver>.Instance);

        Assert.True(resolver.TryFindWarp(144, "Seek Passage to the Gold Saucer", out _, out _));
        Assert.True(resolver.TryFindWarp(144, "Travel to the Gold Saucer?", out _, out _));
        var airship = new QuestStep(EInteractionType.Interact, 1004433,
            new System.Numerics.Vector3(-23.605713f, 83.19999f, -2.3041382f), 130)
        { TargetTerritoryId = 144 };
        AssertMenu(airship, false, true, manager);
        AssertMenu(airship, true, true, manager);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NextQuest_AnswersItsTravelMenu(bool checkAllSteps)
    {
        AssertMenu(MenuStep(), checkAllSteps, true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnavailableNext_IgnoresItsMenu(bool checkAllSteps)
    {
        AssertMenu(MenuStep(), checkAllSteps, false);
    }

    private static QuestStep MenuStep() => new()
    {
        DialogueChoices =
        [
            new()
            {
                Type = EDialogChoiceType.List,
                Answer = ExcelRef.FromSheetValue("Seek Passage to the Gold Saucer")
            }
        ]
    };

    private static void AssertMenu(QuestStep nextStep, bool checkAllSteps, bool nextReady, IDataManager? manager = null)
    {
        NoPluginsInstalled.Ensure();
        var state = new FakeQuestGameState();
        if (!nextReady)
            state.Complete.Add(435);
        var catalog = new FakeQuestCatalog();
        var started = catalog.Add(TestQuestInfo.Create(660), QuestTestData.Seq(0, new QuestStep()));
        var next = catalog.Add(TestQuestInfo.Create(435), QuestTestData.Seq(0, nextStep));
        var functions = new QuestFunctions(catalog, state, new AlliedSocietyData(), new Configuration(), Substitute.For<IChatGui>());
        var tracker = new QuestProgressTracker(functions, null!, null!, NullLogger<QuestProgressTracker>.Instance)
        {
            StartedQuest = new(started),
            NextQuest = new(next)
        };
        var controller = TestQuestController.Create(tracker: tracker);
        Assert.Same(nextReady ? tracker.NextQuest : tracker.StartedQuest, controller.CurrentQuest);

        var handler = (DialogueChoiceHandler)RuntimeHelpers.GetUninitializedObject(typeof(DialogueChoiceHandler));
        Set(handler, "_questController", controller);
        var targets = Substitute.For<ITargetManager>();
        targets.Target.Returns((Dalamud.Game.ClientState.Objects.Types.IGameObject?)null);
        Set(handler, "_targetManager", targets);
        Set(handler, "_clientState", Substitute.For<IClientState>());
        var territory = (TerritoryData)RuntimeHelpers.GetUninitializedObject(typeof(TerritoryData));
        Set(territory, "_dutyTerritories", System.Collections.Immutable.ImmutableDictionary<uint, uint>.Empty);
        Set(handler, "_territoryData", territory);
        Set(handler, "_travelDestinationResolver", new TravelDestinationResolver(manager!, NullLogger<TravelDestinationResolver>.Instance));
        Set(handler, "_dialogueReferenceResolver", new DialogueReferenceResolver(null!));
        Set(handler, "_configuration", new Configuration());
        Set(handler, "_logger", NullLogger<DialogueChoiceHandler>.Instance);
        List<string?> answers = ["Purchase Passage to Gridania", "Purchase Passage to Limsa Lominsa",
            "Seek Passage to the Gold Saucer", "Nothing"];

        object? result = typeof(DialogueChoiceHandler).GetMethod("HandleListChoice", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(handler, [null, answers, checkAllSteps]);

        Assert.Equal(nextReady ? 2 : (int?)null, result);
    }

    [Theory]
    [InlineData("transport/ChocoboTaxiStand", true)]
    [InlineData("Addon", true)]
    [InlineData("SpecialShop", true)]
    [InlineData("GimmickYesNo", true)]
    [InlineData("custom/007/CtsMjiEntrance_00798", true)]
    [InlineData("quest/001/ManSea001_00107", false)]
    [InlineData("opening/OpeningGridania", false)]
    [InlineData("ContentTalk", false)]
    [InlineData(null, false)]
    public void IsMenu_OnlyOutsideStory(string? sheet, bool expected) =>
        Assert.Equal(expected, DialogueChoiceHandler.IsMenu(new()
        {
            Type = EDialogChoiceType.List,
            ExcelSheet = sheet,
            Prompt = ExcelRef.FromKey("TEXT_Q1_000_1"),
            Answer = ExcelRef.FromKey("TEXT_A1_000_1")
        }));

    [Fact]
    public void IsMenu_Warp() => Assert.True(DialogueChoiceHandler.IsMenu(MenuStep().DialogueChoices[0]));

    [Theory]
    [InlineData(true, true, 2)]
    [InlineData(true, false, -1)]
    [InlineData(false, false, 2)]
    public void NoSkipping_OnlyHoldsStory(bool dontSkip, bool menu, int expected)
    {
        var handler = (DialogueChoiceHandler)RuntimeHelpers.GetUninitializedObject(typeof(DialogueChoiceHandler));
        var configuration = new Configuration();
        configuration.General.DontSkipCutscenes = dontSkip;
        Set(handler, "_configuration", configuration);
        Set(handler, "_toastGui", Substitute.For<IToastGui>());
        Set(handler, "_chatGui", Substitute.For<IChatGui>());
        Set(handler, "_logger", NullLogger<DialogueChoiceHandler>.Instance);

        object? result = typeof(DialogueChoiceHandler).GetMethod("UseAnswer", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(handler, ["Prompt", "Answer", 2, menu]);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void JobAnswer_SkipsAnotherJob()
    {
        List<string?> answers = ["Undertake this quest as another job.", "Undertake this quest as a Paladin."];
        ReadOnlySeString job = ReadOnlySeString.FromMacroString(
            "Undertake this quest as <if([gnum68==10],an <sheet(ClassJob,gnum68,0)>,a <sheet(ClassJob,gnum68,0)>)>.",
            new Lumina.Text.Parse.MacroStringParseOptions());
        ReadOnlySeString other = ReadOnlySeString.FromMacroString("Undertake this quest as another job.",
            new Lumina.Text.Parse.MacroStringParseOptions());

        string jobText = ExcelFunctions.Render(job, _ => "Undertake this quest as a Paladin.");
        string otherText = ExcelFunctions.Render(other, _ => throw new InvalidOperationException());

        Assert.Equal(1, DialogueChoiceHandler.FindAnswer(answers, new StringOrRegex(jobText)));
        Assert.Equal(0, DialogueChoiceHandler.FindAnswer(answers, new StringOrRegex(otherText)));
        Assert.Equal(0, DialogueChoiceHandler.FindAnswer(answers, new StringOrRegex(job.ToRegex())));
    }

    [GameDataFact]
    public void WeaponQuestJob_IsAGameMacro()
    {
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        var rows = data.Excel.GetSheet<QuestDialogueText>(name: "quest/038/LucKsa051_03845")
            .ToDictionary(x => x.Key.ExtractText(), x => x.Value);

        Assert.True(ExcelFunctions.HasGameMacros(rows["TEXT_LUCKSA051_03845_A2_800_000"]));
        Assert.False(ExcelFunctions.HasGameMacros(rows["TEXT_LUCKSA051_03845_A1_800_000"]));
    }

    [GameDataFact]
    public void OwnQuestion_FirstUnlessPathSays()
    {
        AssertOwnQuestion(261, 255, "TEXT_CLSGLA100_00261_", "Q1_000_160", "A1_000_161", ["A1_000_161", "A2_000_162"], pathAnswers: false);
        AssertOwnQuestion(465, 1, "TEXT_SUBSEA053_00465_", "Q4_000_1", "A4_000_2", ["A4_000_1", "A4_000_2"], pathAnswers: true);
    }

    private static void AssertOwnQuestion(ushort id, byte stage, string prefix, string prompt, string expected, string[] shown,
        bool pathAnswers)
    {
        NoPluginsInstalled.Ensure();
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        var quests = data.GetExcelSheet<Lumina.Excel.Sheets.Quest>()!;
        string sheet = string.Create(CultureInfo.InvariantCulture, $"quest/{id / 100:000}/{quests.GetRow(65536u + id).Id.ExtractText()}");
        var rows = data.Excel.GetSheet<QuestDialogueText>(name: sheet);
        var manager = Substitute.For<IDataManager>();
        manager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().ReturnsForAnyArgs(quests);
        manager.GetExcelSheet<QuestDialogueText>().ReturnsForAnyArgs(rows);
        string Text(string key) => rows.First(x => string.Equals(x.Key.ExtractText(), prefix + key, StringComparison.Ordinal)).Value.ExtractText();

        var state = new FakeQuestGameState();
        var catalog = new FakeQuestCatalog();
        string path = typeof(EmbeddedQuest).Assembly.GetManifestResourceNames().Single(x => x.Contains($"/{id}_", StringComparison.Ordinal));
        var quest = catalog.Add(TestQuestInfo.Create(id), [.. QuestTestData.LoadQuest(new QuestId(id), new EmbeddedQuest(path)).Root.QuestSequence]);
        if (!pathAnswers)
        {
            foreach (QuestStep step in quest.AllSteps().Select(x => x.Step))
                step.DialogueChoices.Clear();
        }

        var functions = new QuestFunctions(catalog, state, new AlliedSocietyData(), new Configuration(), Substitute.For<IChatGui>());
        var tracker = new QuestProgressTracker(functions, null!, null!, NullLogger<QuestProgressTracker>.Instance)
        {
            StartedQuest = new(quest, stage),
        };
        var resolver = new DialogueReferenceResolver(new ExcelFunctions(manager, Substitute.For<ISeStringEvaluator>(), NullLogger<ExcelFunctions>.Instance));
        List<string?> answers = [.. shown.Select(Text)];
        QuestController controller = TestQuestController.Create(tracker: tracker);

        Assert.Equal(answers.IndexOf(Text(expected)), Choose(controller, resolver, manager, Text(prompt), answers, false));
    }

    private static object? Choose(QuestController controller, DialogueReferenceResolver resolver, IDataManager? manager, string? prompt,
        List<string?> answers, bool checkAllSteps)
    {
        var handler = (DialogueChoiceHandler)RuntimeHelpers.GetUninitializedObject(typeof(DialogueChoiceHandler));
        Set(handler, "_questController", controller);
        var targets = Substitute.For<ITargetManager>();
        targets.Target.Returns((Dalamud.Game.ClientState.Objects.Types.IGameObject?)null);
        Set(handler, "_targetManager", targets);
        Set(handler, "_clientState", Substitute.For<IClientState>());
        var territory = (TerritoryData)RuntimeHelpers.GetUninitializedObject(typeof(TerritoryData));
        Set(territory, "_dutyTerritories", System.Collections.Immutable.ImmutableDictionary<uint, uint>.Empty);
        Set(handler, "_territoryData", territory);
        Set(handler, "_travelDestinationResolver", new TravelDestinationResolver(manager!, NullLogger<TravelDestinationResolver>.Instance));
        Set(handler, "_dialogueReferenceResolver", resolver);
        Set(handler, "_configuration", new Configuration());
        Set(handler, "_logger", NullLogger<DialogueChoiceHandler>.Instance);
        return typeof(DialogueChoiceHandler).GetMethod("HandleListChoice", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(handler, [prompt, answers, checkAllSteps]);
    }

    [GameDataFact]
    public void QuestMenu_FoundByQuest()
    {
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        var talks = data.GetExcelSheet<Lumina.Excel.Sheets.CustomTalk>()!;

        Assert.Equal("Anima Weapon Recreation", DialogueChoiceHandler.QuestMenuOption(talks, new QuestId(2213)));
        Assert.Equal("Resistance Weapon Forging", DialogueChoiceHandler.QuestMenuOption(talks, new QuestId(3970)));
        Assert.Null(DialogueChoiceHandler.QuestMenuOption(talks, new QuestId(1127)));
    }

    [GameDataFact]
    public void UpgradeOption_NamesItsQuest()
    {
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        var texts = data.GetExcelSheet<Lumina.Excel.Sheets.Addon>()!;
        var quests = data.GetExcelSheet<Lumina.Excel.Sheets.Quest>()!;

        foreach (ushort id in (ushort[])[4653, 4726, 4731, 4732, 4768, 4769, 4772, 4803, 4804, 4807])
            Assert.StartsWith(quests.GetRow(id + 0x10000u).Name.ExtractText(), DialogueChoiceHandler.UpgradeOption(texts, new QuestId(id)), StringComparison.Ordinal);
        Assert.Null(DialogueChoiceHandler.UpgradeOption(texts, new QuestId(1127)));
    }

    [Fact]
    public void QuestDialogue_PairsPromptsWithAnswers()
    {
        (string, string)[] rows =
        [
            ("TEXT_GAIUSE101_00001_Q1_000_000", "Ready?"), ("TEXT_GAIUSE101_00001_A1_000_001", "Yes"),
            ("TEXT_GAIUSE101_00001_A1_000_002", "No"), ("TEXT_GAIUSE101_00001_Q2_000_000", "Which way?"),
            ("TEXT_GAIUSE101_00001_A2_000_001", "Left"), ("TEXT_GAIUSE101_00001_SYSTEM_000_000", "other"),
        ];

        List<DialogueChoiceHandler.DialogueOption> options = DialogueChoiceHandler.Options(rows);

        Assert.Equal(3, options.Count);
        Assert.Null(options[0].Answer);
        Assert.True(options[0].Yes);
        Assert.False(options[1].Yes);
        Assert.Equal("TEXT_GAIUSE101_00001_A2_000_001", options[2].Answer);
        Assert.Equal("Which way?", options[2].PromptText);
    }

    [Fact]
    public void Options_OfferSystemQuestions()
    {
        (string, string)[] rows =
        [
            ("TEXT_FESXMX201_05464_SYSTEM_000_230", "Speak to the Starlight celebrant."),
            ("TEXT_FESXMX201_05464_SYSTEM_100_240", "Head to the Starlight Stalls?"),
            ("TEXT_FESXMX201_05464_SYSTEM_100_250", "スターライトの屋台へ移動しますか？"),
        ];

        List<DialogueChoiceHandler.DialogueOption> options = DialogueChoiceHandler.Options(rows);

        Assert.Equal(["TEXT_FESXMX201_05464_SYSTEM_100_240", "TEXT_FESXMX201_05464_SYSTEM_100_250"],
            options.Select(x => x.Prompt));
        Assert.All(options, x => Assert.True(x is { Answer: null, Yes: true }));
    }

    private static void Set(object target, string field, object value) =>
        target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
}
