using System.Text.RegularExpressions;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.GameUi;

[RegisterSingleton]
internal sealed partial class DialogueChoiceHandler : IDisposable
{
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly GameGuiAdapter _gameGui;
    private readonly QuestController _questController;
    private readonly QuestFunctions _questFunctions;
    private readonly QuestRegistry _questRegistry;
    private readonly QuestData _questData;
    private readonly AetheryteFunctions _aetheryteFunctions;
    private readonly TerritoryData _territoryData;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly ExcelFunctions _excelFunctions;
    private readonly DialogueReferenceResolver _dialogueReferenceResolver;
    private readonly TravelDestinationResolver _travelDestinationResolver;
    private readonly Configuration _configuration;
    private readonly IChatGui _chatGui;
    private readonly IToastGui _toastGui;
    private readonly ILogger<DialogueChoiceHandler> _logger;
    private readonly IDataManager _dataManager;

    public DialogueChoiceHandler(
        IAddonLifecycle addonLifecycle,
        GameGuiAdapter gameGui,
        QuestController questController,
        QuestFunctions questFunctions,
        QuestRegistry questRegistry,
        QuestData questData,
        AetheryteFunctions aetheryteFunctions,
        TerritoryData territoryData,
        IClientState clientState,
        ITargetManager targetManager,
        ExcelFunctions excelFunctions,
        Configuration configuration,
        IChatGui chatGui,
        IToastGui toastGui,
        DialogueReferenceResolver dialogueReferenceResolver,
        TravelDestinationResolver travelDestinationResolver,
        IDataManager dataManager,
        ILogger<DialogueChoiceHandler> logger)
    {
        _addonLifecycle = addonLifecycle;
        _gameGui = gameGui;
        _questController = questController;
        _questFunctions = questFunctions;
        _questRegistry = questRegistry;
        _questData = questData;
        _aetheryteFunctions = aetheryteFunctions;
        _territoryData = territoryData;
        _clientState = clientState;
        _targetManager = targetManager;
        _excelFunctions = excelFunctions;
        _configuration = configuration;
        _chatGui = chatGui;
        _toastGui = toastGui;
        _dialogueReferenceResolver = dialogueReferenceResolver;
        _travelDestinationResolver = travelDestinationResolver;
        _logger = logger;
        _dataManager = dataManager;

        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectString", SelectStringPostSetup);
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, "CutSceneSelectString", CutsceneStringPostSetup);
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectIconString", SelectIconStringPostSetup);
    }

    public void Dispose()
    {
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectIconString", SelectIconStringPostSetup);
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "CutSceneSelectString", CutsceneStringPostSetup);
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectString", SelectStringPostSetup);
    }

    private bool ShouldHandleUi =>
        _questController.CanAnswerDialogue &&
        (_questController.IsRunning || _territoryData.IsQuestBattleInstance(_clientState.TerritoryType));

    private unsafe void SelectStringPostSetup(AddonEvent type, AddonArgs args)
    {
        if (!ShouldHandleUi)
            return;

        HandleSelectString((AddonSelectString*)args.Addon.Address, checkAllSteps: false);
    }

    private unsafe void CutsceneStringPostSetup(AddonEvent type, AddonArgs args)
    {
        if (!ShouldHandleUi)
            return;

        HandleCutsceneString((AddonCutSceneSelectString*)args.Addon.Address, checkAllSteps: false);
    }

    private unsafe void SelectIconStringPostSetup(AddonEvent type, AddonArgs args)
    {
        if (!ShouldHandleUi)
            return;

        HandleSelectIconString((AddonSelectIconString*)args.Addon.Address, checkAllSteps: false);
    }

    public unsafe void CheckExisting()
    {
        if (_questController.HasExternalOperation)
            return;

        if (_gameGui.TryGetAddonByName("SelectString", out AddonSelectString* addonSelectString))
        {
            HandleSelectString(addonSelectString, checkAllSteps: true);
        }

        if (_gameGui.TryGetAddonByName("CutSceneSelectString", out AddonCutSceneSelectString* addonCutSceneSelectString))
        {
            HandleCutsceneString(addonCutSceneSelectString, checkAllSteps: true);
        }

        if (_gameGui.TryGetAddonByName("SelectIconString", out AddonSelectIconString* addonSelectIconString))
        {
            HandleSelectIconString(addonSelectIconString, checkAllSteps: true);
        }
    }

    private unsafe void HandleSelectString(AddonSelectString* addonSelectString, bool checkAllSteps)
    {
        string? actualPrompt = AtkValueAdapter.ReadString(addonSelectString->AtkUnitBase.AtkValues[2]);
        AddonMaster.SelectString master = new(addonSelectString);
        List<string?> answers = [.. master.Entries.Select(x => (string?)x.Text)];

        int? answer = actualPrompt == null
            ? FindQuestChoice(answers)
            : HandleListChoice(actualPrompt, answers, checkAllSteps) ?? HandleInstanceListChoice(actualPrompt) ?? FindQuestChoice(answers);
        if (answer != null)
        {
            _logger.LogInformation("Using choice {Choice} for list prompt '{Prompt}'", answer, actualPrompt);
            if (answer != LeaveToPlayer)
                addonSelectString->AtkUnitBase.FireCallbackInt(answer.Value);
        }
    }

    private unsafe void HandleCutsceneString(AddonCutSceneSelectString* addonCutSceneSelectString,
        bool checkAllSteps)
    {
        string? actualPrompt = AtkValueAdapter.ReadString(addonCutSceneSelectString->AtkUnitBase.AtkValues[2]);
        if (actualPrompt == null)
            return;

        List<string?> answers = [];
        for (int i = 5; i < addonCutSceneSelectString->AtkUnitBase.AtkValuesCount; ++i)
        {
            answers.Add(AtkValueAdapter.ReadString(addonCutSceneSelectString->AtkUnitBase.AtkValues[i]));
        }

        int? answer = HandleListChoice(actualPrompt, answers, checkAllSteps);
        if (answer != null && !_configuration.General.DontSkipCutscenes)
            addonCutSceneSelectString->AtkUnitBase.FireCallbackInt(answer.Value);
    }

    private unsafe void HandleSelectIconString(AddonSelectIconString* addonSelectIconString, bool checkAllSteps)
    {
        string? actualPrompt = AtkValueAdapter.ReadString(addonSelectIconString->AtkUnitBase.AtkValues[3]);
        if (string.IsNullOrEmpty(actualPrompt))
            actualPrompt = null;

        List<string?> answers = GetChoices(addonSelectIconString);
        int? answer = HandleListChoice(actualPrompt, answers, checkAllSteps);
        if (answer != null)
        {
            _logger.LogInformation("Using choice {Choice} for list prompt '{Prompt}'", answer, actualPrompt);
            if (answer != LeaveToPlayer)
                addonSelectIconString->AtkUnitBase.FireCallbackInt(answer.Value);
            return;
        }

        string? title = AtkValueAdapter.ReadString(addonSelectIconString->AtkValues[0]);

        if ((actualPrompt == null || title != null) && FindQuestChoice(answers) is { } choice)
            addonSelectIconString->AtkUnitBase.FireCallbackInt(choice);
    }

    private int? FindQuestChoice(List<string?> answers)
    {
        List<Quest> quests = [.. WantedQuests()];
        foreach (Quest quest in quests)
        {
            if (FindText(answers, quest.Info.Name) is { } index)
                return index;
        }

        foreach (Quest quest in quests)
        {
            if (quest.Id is QuestId id && !_questFunctions.IsQuestAccepted(id) &&
                (QuestMenuOption(_dataManager.GetExcelSheet<CustomTalk>(), id) ?? UpgradeOption(_dataManager.GetExcelSheet<Addon>(), id)) is { } option &&
                FindText(answers, option) is { } index)
                return index;
        }

        return null;
    }

    private int? FindText(List<string?> answers, string text)
    {
        int index = answers.FindIndex(x => GameFunctions.GameStringEquals(text, x));
        if (index < 0)
            return null;

        _logger.LogInformation("Selecting {Text}", text);
        return index;
    }

    // Small Talk rows list the same quests, so only the quest menus count (2213, 3970).
    internal static string? QuestMenuOption(IEnumerable<CustomTalk> talks, QuestId questId) =>
        talks.Where(x => x.Name.ExtractText().Contains("QuestSelect", StringComparison.Ordinal) &&
                         x.Script.Any(y => y.ScriptArg == questId.Value + 0x10000u))
            .Select(x => x.MainOption.ExtractText()).FirstOrDefault();

    private static readonly Dictionary<ushort, uint> UpgradeOptions = new()
    {
        [4653] = 15700,
        [4726] = 15701,
        [4772] = 15704,
        [4807] = 15707, // Manderville weapons
        [4731] = 15702,
        [4732] = 15703,
        [4768] = 15705,
        [4769] = 15706,
        [4803] = 15708,
        [4804] = 15709, // Splendorous tools
    };

    internal static string? UpgradeOption(ExcelSheet<Addon> texts, QuestId questId) =>
        UpgradeOptions.TryGetValue(questId.Value, out uint row) ? texts.GetRowOrDefault(row)?.Text.ExtractText() : null;

    private IEnumerable<Quest> WantedQuests()
    {
        if (_questController.StartedQuest is { } started)
        {
            yield return started.Quest;
            if (started.FindStep() is { InteractionType: EInteractionType.AcceptQuest, PickUpQuestId: { } pickUpId } &&
                _questRegistry.TryGetQuest(pickUpId, out Quest? pickUp))
                yield return pickUp;
        }

        if (_questController.NextQuest is { } next)
            yield return next.Quest;
    }

    public static unsafe List<string?> GetChoices(AddonSelectIconString* addonSelectIconString)
    {
        AddonMaster.SelectIconString master = new(addonSelectIconString);
        return [.. master.Entries.Select(x => (string?)x.Text)];
    }

    private int? HandleListChoice(string? actualPrompt, List<string?> answers, bool checkAllSteps)
    {
        List<DialogueChoiceInfo> dialogueChoices = [];

        QuestController.QuestProgress? currentQuest = _questController.CurrentQuest;
        if (currentQuest != null)
            AddCurrentQuestChoices(currentQuest, answers, checkAllSteps, dialogueChoices);

        AddTargetQuestChoices(dialogueChoices);

        foreach ((Quest? quest, DialogueChoice dialogueChoice) in dialogueChoices)
        {
            if (!TryGetExpectedAnswer(quest, dialogueChoice, actualPrompt, out StringOrRegex? excelAnswer))
                continue;

            if (FindAnswer(answers, excelAnswer) is { } index)
                return UseAnswer(actualPrompt, answers[index], index, IsMenu(dialogueChoice));
        }

        if (AnswerOwnQuestion(currentQuest, actualPrompt, answers) is { } own)
            return own;

        if (dialogueChoices.Count == 0)
            ReportPrompts(currentQuest?.Quest);
        else
            _logger.LogInformation("No matching answer found for {Prompt}.", actualPrompt);
        LastUnansweredPrompt = actualPrompt;
        return null;
    }

    // Paths only hold the answers that aren't the first one.
    private int? AnswerOwnQuestion(QuestController.QuestProgress? currentQuest, string? actualPrompt, List<string?> answers)
    {
        if (string.IsNullOrEmpty(actualPrompt) || answers.Count == 0 ||
            currentQuest?.FindStep() is { InteractionType: EInteractionType.SinglePlayerDuty })
            return null;

        IEnumerable<Quest> quests = currentQuest == null ? ReadyQuestsAtTarget() : ReadyQuestsAtTarget().Prepend(currentQuest.Quest);
        if (quests.FirstOrDefault(x => _dialogueReferenceResolver.IsOwnQuestion(x, actualPrompt)) is not { } quest)
            return null;

        foreach (DialogueChoice choice in quest.AllSteps().SelectMany(x => x.Step.DialogueChoices))
        {
            if (TryGetExpectedAnswer(quest, choice, actualPrompt, out StringOrRegex? expected) && FindAnswer(answers, expected) is { } index)
                return UseAnswer(actualPrompt, answers[index], index);
        }

        return UseAnswer(actualPrompt, answers[0], 0);
    }

    private void AddCurrentQuestChoices(QuestController.QuestProgress currentQuest, List<string?> answers, bool checkAllSteps,
        List<DialogueChoiceInfo> dialogueChoices)
    {
        Quest quest = currentQuest.Quest;
        bool isTaxiStandUnlock = false;
        List<EAetheryteLocation> favoredAetherytes = [];
        if (checkAllSteps)
        {
            QuestSequence? sequence = currentQuest.FindSequence();
            IEnumerable<DialogueChoice> choices = (sequence?.Steps.SelectMany(x => x.DialogueChoices) ?? [])
                .Concat(YesNoChoiceHandler.OtherSequenceChoices(sequence, quest.Root.QuestSequence)
                    .Where(x => x.Type == EDialogChoiceType.List));
            dialogueChoices.AddRange(choices.Select(x => new DialogueChoiceInfo(quest, x)));

            isTaxiStandUnlock = sequence?.Steps.Any(x => x.InteractionType == EInteractionType.UnlockTaxiStand) ??
                                false;
            favoredAetherytes = sequence?.Steps
                                                      .Where(x => x is
                                                      {
                                                          InteractionType: EInteractionType
                                                              .RegisterFreeOrFavoredAetheryte,
                                                          Aetheryte: not null,
                                                      })
                                                      .Select(x => x.Aetheryte!.Value).ToList()
                                                  ?? [];
        }
        else
        {
            QuestStep? step = null;
            if (_territoryData.IsQuestBattleInstance(_clientState.TerritoryType))
            {
                step = currentQuest.FindSequence()?.Steps
                    .FirstOrDefault(x => x.InteractionType == EInteractionType.SinglePlayerDuty);
            }

            step ??= currentQuest.FindStep();

            if (step != null)
            {
                dialogueChoices.AddRange(step.DialogueChoices.Select(x => new DialogueChoiceInfo(quest, x)));
                if (step.PurchaseMenu != null)
                {
                    dialogueChoices.Add(new(quest, new()
                    {
                        Type = EDialogChoiceType.List,
                        ExcelSheet = step.PurchaseMenu.ExcelSheet,
                        Prompt = null,
                        Answer = step.PurchaseMenu.Key,
                    }));
                }

                if (step is { InteractionType: EInteractionType.RegisterFreeOrFavoredAetheryte, Aetheryte: { } aetheryte })
                    favoredAetherytes = [aetheryte];

                isTaxiStandUnlock = step.InteractionType == EInteractionType.UnlockTaxiStand;
            }
        }

        isTaxiStandUnlock |= _questController.TaskQueue.CurrentTaskExecutor?.CurrentTask is Steps.Interactions.Interact.Task { InteractionType: EInteractionType.UnlockTaxiStand };
        AddUnlockChoices(quest, isTaxiStandUnlock, favoredAetherytes, dialogueChoices);
        AddWarpChoices(currentQuest, answers, dialogueChoices);
    }

    private void AddUnlockChoices(Quest quest, bool isTaxiStandUnlock, List<EAetheryteLocation> favoredAetherytes,
        List<DialogueChoiceInfo> dialogueChoices)
    {
        if (isTaxiStandUnlock)
        {
            _logger.LogInformation("Adding chocobo taxi stand unlock dialogue choices");
            dialogueChoices.Add(new(quest, new()
            {
                Type = EDialogChoiceType.List,
                ExcelSheet = "transport/ChocoboTaxiStand",
                Prompt = ExcelRef.FromKey("TEXT_CHOCOBOTAXISTAND_00000_Q1_000_1"),
                Answer = ExcelRef.FromKey("TEXT_CHOCOBOTAXISTAND_00000_A1_000_3"),
            }));
            // A keep that also offers a quest asks what you came for first (1000136).
            dialogueChoices.Add(new(quest, new()
            {
                Type = EDialogChoiceType.List,
                ExcelSheet = "Addon",
                Answer = ExcelRef.FromRowId(102381), // Chocobo Porter
            }));
        }

        if (favoredAetherytes.Exists(x =>
            _aetheryteFunctions.CanRegisterFreeOrFavored(x) ==
            AetheryteRegistrationResult.FreeDestination))
        {
            _logger.LogInformation("Adding security token aetheryte unlock dialogue choice");
            dialogueChoices.Add(new(quest, new()
            {
                Type = EDialogChoiceType.List,
                ExcelSheet = "transport/Aetheryte",
                Prompt = ExcelRef.FromKey("TEXT_AETHERYTE_MAINMENU_TITLE"),
                PromptIsRegularExpression = true,
                Answer = ExcelRef.FromKey("TEXT_AETHERYTE_REGISTER_TOKEN_FAVORITE"),
                AnswerIsRegularExpression = true,
            }));
        }
        else if (favoredAetherytes.Exists(x =>
            _aetheryteFunctions.CanRegisterFreeOrFavored(x) ==
            AetheryteRegistrationResult.FavoredDestination))
        {
            _logger.LogInformation("Adding favored aetheryte unlock dialogue choice");
            dialogueChoices.Add(new(quest, new()
            {
                Type = EDialogChoiceType.List,
                ExcelSheet = "transport/Aetheryte",
                Prompt = ExcelRef.FromKey("TEXT_AETHERYTE_MAINMENU_TITLE"),
                PromptIsRegularExpression = true,
                Answer = ExcelRef.FromKey("TEXT_AETHERYTE_REGISTER_FAVORITE"),
                AnswerIsRegularExpression = true,
            }));
        }
    }

    private void AddWarpChoices(QuestController.QuestProgress currentQuest, List<string?> answers,
        List<DialogueChoiceInfo> dialogueChoices)
    {
        ushort? targetTerritoryId = _travelDestinationResolver.FindTargetTerritory(currentQuest);
        if (targetTerritoryId != null)
        {
            foreach (string? answer in answers)
            {
                if (answer == null)
                    continue;

                if (_travelDestinationResolver.TryFindWarp(targetTerritoryId.Value, answer, out uint? warpId, out string? warpText))
                {
                    _logger.LogInformation("Adding warp {Id}, {Prompt}", warpId, warpText);
                    dialogueChoices.Add(new(currentQuest.Quest, new()
                    {
                        Type = EDialogChoiceType.List,
                        ExcelSheet = null,
                        Prompt = null,
                        Answer = ExcelRef.FromSheetValue(warpText),
                    }));
                }
            }
        }
    }

    private void AddTargetQuestChoices(List<DialogueChoiceInfo> dialogueChoices)
    {
        foreach (Quest knownQuest in ReadyQuestsAtTarget())
        {
            List<DialogueChoice>? questChoices = knownQuest.FindSequence(0)?.Steps
                .SelectMany(x => x.DialogueChoices)
                .ToList();
            if (questChoices != null && questChoices.Count > 0)
            {
                _logger.LogInformation("Adding {Count} dialogue choices from not accepted quest {QuestName}",
                    questChoices.Count, knownQuest.Info.Name);
                ReportPrompts(knownQuest);
                dialogueChoices.AddRange(questChoices.Select(x => new DialogueChoiceInfo(knownQuest, x)));
            }
        }
    }

    private IEnumerable<Quest> ReadyQuestsAtTarget()
    {
        if (_targetManager.Target is not { } target)
            yield break;

        foreach (IQuestInfo questInfo in _questData.GetAllByIssuerDataId(GameFunctions.GetBaseId(target)).Where(x => x.QuestId is QuestId))
        {
            if (_questFunctions.IsReadyToAcceptQuest(questInfo.QuestId) &&
                _questRegistry.TryGetQuest(questInfo.QuestId, out Quest? knownQuest))
                yield return knownQuest;
        }
    }

    private bool TryGetExpectedAnswer(Quest? quest, DialogueChoice dialogueChoice, string? actualPrompt,
        out StringOrRegex? excelAnswer)
    {
        excelAnswer = null;
        if (dialogueChoice.Type != EDialogChoiceType.List)
            return false;

        if (string.Equals(dialogueChoice.SpecialCondition, "NoDutyActions", StringComparison.Ordinal))
        {
            try
            {
                unsafe
                {
                    if (RaptureHotbarModule.Instance()->DutyActionsPresent)
                    {
                        _logger.LogInformation("NoDutyActions: actions present, skipping dialogue choice");
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to check for duty actions");
                return false;
            }
        }

        if (dialogueChoice.Answer == null)
        {
            return false;
        }

        if (dialogueChoice.DataId != null && dialogueChoice.DataId != GameFunctions.GetBaseId(_targetManager.Target))
        {
            _logger.LogDebug(
                "Skipping entry in DialogueChoice expecting target dataId {ExpectedDataId}, actual target is {ActualTargetId}",
                dialogueChoice.DataId, GameFunctions.GetBaseId(_targetManager.Target));
            return false;
        }

        StringOrRegex? excelPrompt = _dialogueReferenceResolver.Resolve(quest, dialogueChoice.ExcelSheet, dialogueChoice.Prompt,
            dialogueChoice.PromptIsRegularExpression);
        excelAnswer = _dialogueReferenceResolver.Resolve(quest, dialogueChoice.ExcelSheet, dialogueChoice.Answer,
            dialogueChoice.AnswerIsRegularExpression);

        if (actualPrompt == null && excelPrompt != null)
        {
            _logger.LogInformation("Unexpected excelPrompt: {ExcelPrompt}", excelPrompt);
            return false;
        }

        if (actualPrompt != null &&
            (excelPrompt == null || !DialogueReferenceResolver.IsMatch(actualPrompt, excelPrompt)))
        {
            _logger.LogInformation("Unexpected excelPrompt: {ExcelPrompt}, actualPrompt: {ActualPrompt}",
                excelPrompt, actualPrompt);
            return false;
        }

        if (excelAnswer?.GetString() is string answer && answer.Contains(@"\<click>", StringComparison.Ordinal))
            excelAnswer = new(answer.Replace(@"\<click>", "<click>", StringComparison.Ordinal));

        return true;
    }

    internal static int? FindAnswer(List<string?> answers, StringOrRegex? expected)
    {
        int index = answers.FindIndex(x => DialogueReferenceResolver.IsMatch(x, expected));
        return index >= 0 ? index : null;
    }

    private const int LeaveToPlayer = -1;

    // Porters, shops and travel aren't story, so "Don't skip cutscenes or dialogue" must not leave them open.
    internal static bool IsMenu(DialogueChoice choice) => choice.ExcelSheet is { } sheet
        ? sheet is "Addon" or "GimmickYesNo" or "SpecialShop" || sheet.StartsWith("transport/", StringComparison.Ordinal) ||
          sheet.StartsWith("custom/", StringComparison.Ordinal)
        : choice.Answer is { Type: ExcelRef.EType.RawString };

    private int? UseAnswer(string? actualPrompt, string? answer, int index, bool menu = false)
    {
        _logger.LogInformation("Returning {Index}: '{Answer}' for '{Prompt}'",
            index, answer, actualPrompt);
        if (menu || !_configuration.General.DontSkipCutscenes)
            return index;

        string message = $"Question: '{actualPrompt}', scripted: '{answer}'";
        _toastGui.ShowQuest(message);
        _chatGui.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor);
        return LeaveToPlayer;
    }

    private void ReportPrompts(Quest? currentQuest)
    {
        if (_questController.AutomationType is not QuestController.EAutomationType.Automatic || currentQuest == null)
            return;

        foreach (DialogueOption option in QuestDialogue(_dataManager, currentQuest.Id))
        {
            if (option.Answer == null)
                _logger.LogDebug(@"{{""Prompt"":""{Prompt}"",""Yes"":{Yes},""Type"":""YesNo""}}", option.Prompt,
                    option.Yes ? "true" : "false");
            else
                _logger.LogDebug(@"{Text} {{""Prompt"":""{Prompt}"",""Answer"":""{Answer}"",""Type"":""List""}}",
                    option.AnswerText, option.Prompt, option.Answer);
        }
    }

    internal sealed record DialogueOption(string Prompt, string PromptText, string? Answer, string AnswerText, bool Yes);

    internal static List<DialogueOption> QuestDialogue(IDataManager dataManager, ElementId questId)
    {
        if (questId is not QuestId id ||
            dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault((uint)id.Value + 0x10000) is not { } questRow)
            return [];

        string sheetName = string.Create(CultureInfo.InvariantCulture, $"quest/{(id.Value / 100):000}/{questRow.Id}");
        return Options(dataManager.GetExcelSheet<QuestDialogueText>(name: sheetName)
            .Select(x => (x.Key.ToMacroString(), x.Value.ToMacroString())));
    }

    internal static List<DialogueOption> Options(IEnumerable<(string Key, string Text)> rows)
    {
        List<DialogueOption> options = [];
        (string Key, string Text)? prompt = null;
        foreach ((string key, string text) in rows)
        {
            if (PromptRegex.IsMatch(key))
                prompt = (key, text);
            else if (SystemRegex.IsMatch(key) && text.TrimEnd() is [.., '?' or '？'])
                options.Add(new(key, text, null, "Yes", true));
            else if (AnswerRegex.IsMatch(key) && prompt is { } asked)
            {
                bool yesNo = YesNoAnswers.Any(x => x.EqualsIgnoreCase(text));
                options.Add(new(asked.Key, asked.Text, yesNo ? null : key, text, !yesNo || text.EqualsIgnoreCase("yes")));
            }
        }

        return options;
    }

    private int? HandleInstanceListChoice(string? actualPrompt)
    {
        string? expectedPrompt = _excelFunctions.GetDialogueTextByRowId("Addon", 2090, isRegex: false).GetString();
        if (GameFunctions.GameStringEquals(actualPrompt, expectedPrompt))
        {
            _logger.LogInformation("Selecting no prefered instance as answer for '{Prompt}'", actualPrompt);
            return 0; // any instance
        }

        return null;
    }

    private sealed record DialogueChoiceInfo(Quest? Quest, DialogueChoice DialogueChoice);

    [GeneratedRegex(@"^TEXT_.*?_\d{5}_Q\d")]
    private static partial Regex PromptRegex { get; }

    [GeneratedRegex(@"^TEXT_.*?_\d{5}_A\d")]
    private static partial Regex AnswerRegex { get; }

    [GeneratedRegex(@"^TEXT_.*?_\d{5}_SYSTEM_")]
    private static partial Regex SystemRegex { get; }

    internal static readonly string[] YesNoAnswers = new string[] { "yes", "no" };

    internal static string? LastUnansweredPrompt { get; set; }
}
