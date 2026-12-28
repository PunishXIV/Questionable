using System.Text.RegularExpressions;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.GameUi;

[RegisterSingleton]
internal sealed class YesNoChoiceHandler : IDisposable
{
    private readonly IAddonLifecycle _addonLifecycle;
    private readonly GameGuiAdapter _gameGui;
    private readonly QuestController _questController;
    private readonly AetheryteFunctions _aetheryteFunctions;
    private readonly BossModIpc _bossModIpc;
    private readonly TerritoryData _territoryData;
    private readonly IClientState _clientState;
    private readonly ITargetManager _targetManager;
    private readonly ChocoboNamingController _chocoboNamingController;
    private readonly Configuration _configuration;
    private readonly IChatGui _chatGui;
    private readonly IToastGui _toastGui;
    private readonly DialogueReferenceResolver _dialogueReferenceResolver;
    private readonly TravelDestinationResolver _travelDestinationResolver;
    private readonly IFramework _framework;
    private readonly ICondition _condition;
    private readonly ILogger<YesNoChoiceHandler> _logger;

    private readonly Regex _ticketRegex;
    private bool _ticketHintShown;
    private readonly Regex _hqTradeRegex;
    private readonly Regex _fcInviteRegex;
    private readonly Regex[] _overCapRegexes;
    private QuestBattleConfirmation? _questBattleConfirmation;

    public YesNoChoiceHandler(
        IAddonLifecycle addonLifecycle,
        GameGuiAdapter gameGui,
        QuestController questController,
        AetheryteFunctions aetheryteFunctions,
        BossModIpc bossModIpc,
        TerritoryData territoryData,
        IClientState clientState,
        ITargetManager targetManager,
        ChocoboNamingController chocoboNamingController,
        Configuration configuration,
        IChatGui chatGui,
        IToastGui toastGui,
        IDataManager dataManager,
        IPluginLog pluginLog,
        DialogueReferenceResolver dialogueReferenceResolver,
        TravelDestinationResolver travelDestinationResolver,
        IFramework framework,
        ICondition condition,
        ILogger<YesNoChoiceHandler> logger)
    {
        _addonLifecycle = addonLifecycle;
        _gameGui = gameGui;
        _questController = questController;
        _aetheryteFunctions = aetheryteFunctions;
        _bossModIpc = bossModIpc;
        _territoryData = territoryData;
        _clientState = clientState;
        _targetManager = targetManager;
        _chocoboNamingController = chocoboNamingController;
        _configuration = configuration;
        _chatGui = chatGui;
        _toastGui = toastGui;
        _dialogueReferenceResolver = dialogueReferenceResolver;
        _travelDestinationResolver = travelDestinationResolver;
        _framework = framework;
        _condition = condition;
        _logger = logger;

        _ticketRegex = dataManager.GetRegex<Addon>(102686, addon => addon.Text, pluginLog)!;
        _hqTradeRegex = dataManager.GetRegex<Addon>(102434, addon => addon.Text, pluginLog)!;
        _fcInviteRegex = dataManager.GetRegex<Addon>(2873, addon => addon.Text, pluginLog)!;
        _overCapRegexes = new uint[] { 4474, 4605, 4606, 4607, 4609, 5451, 5452, 5648, 5841, 12579, 13481 }
            .Select(row => dataManager.GetRegex<Addon>(row, addon => addon.Text, pluginLog))
            .OfType<Regex>()
            .ToArray();

        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, "SelectYesno", SelectYesnoPostSetup);
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, "DifficultySelectYesNo", DifficultyPostSetup);
        _framework.Update += ConfirmNormalFallback;
        _questController.AutomationTypeChanged += OnAutomationTypeChanged;
    }

    public void Dispose()
    {
        _questBattleConfirmation = null;
        _framework.Update -= ConfirmNormalFallback;
        _questController.AutomationTypeChanged -= OnAutomationTypeChanged;
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "DifficultySelectYesNo", DifficultyPostSetup);
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, "SelectYesno", SelectYesnoPostSetup);
    }

    private bool ShouldHandleUi =>
        _questController.CanAnswerDialogue &&
        (_questController.IsRunning || _territoryData.IsQuestBattleInstance(_clientState.TerritoryType));

    private unsafe void SelectYesnoPostSetup(AddonEvent type, AddonArgs args)
    {
        if (!ShouldHandleUi)
            return;

        _questBattleConfirmation = null;
        HandleSelectYesno((AddonSelectYesno*)args.Addon.Address, checkAllSteps: false);
    }

    private unsafe void DifficultyPostSetup(AddonEvent type, AddonArgs args)
    {
        HandleDifficultyYesNo((AtkUnitBase*)args.Addon.Address, checkAllSteps: false);
    }

    public unsafe void CheckExisting()
    {
        if (_questController.HasExternalOperation)
            return;

        if (_gameGui.TryGetAddonByName("SelectYesno", out AddonSelectYesno* addonSelectYesno))
        {
            HandleSelectYesno(addonSelectYesno, checkAllSteps: true);
        }

        if (_gameGui.TryGetAddonByName("DifficultySelectYesNo", out AtkUnitBase* difficultyAddon))
        {
            HandleDifficultyYesNo(difficultyAddon, checkAllSteps: true);
        }
    }

    private unsafe void HandleSelectYesno(AddonSelectYesno* addonSelectYesno, bool checkAllSteps)
    {
        string? actualPrompt = AtkValueAdapter.ReadString(addonSelectYesno->AtkUnitBase.AtkValues[0]);
        if (actualPrompt == null)
            return;

        if (_chocoboNamingController.IsAwaitingYesNo)
        {
            _logger.LogInformation("Confirming chocobo name");
            new AddonMaster.SelectYesno(addonSelectYesno).Yes();
            _chocoboNamingController.IsAwaitingYesNo = false;
            return;
        }

        QuestController.QuestProgress? currentQuest = _questController.StartedQuest;
        if (currentQuest != null && CheckQuestYesNo(addonSelectYesno, currentQuest, actualPrompt, checkAllSteps))
            return;

        QuestController.QuestProgress? simulatedQuest = _questController.SimulatedQuest;
        if (simulatedQuest != null && HandleTravelYesNo(addonSelectYesno, simulatedQuest, actualPrompt))
            return;

        QuestController.QuestProgress? nextQuest = _questController.NextQuest;
        if (nextQuest != null && CheckQuestYesNo(addonSelectYesno, nextQuest, actualPrompt, checkAllSteps))
            return;

        if (!checkAllSteps)
            _logger.LogInformation("No answer for the yes/no prompt: {Prompt}", actualPrompt);
    }

    private unsafe bool CheckQuestYesNo(AddonSelectYesno* addonSelectYesno, QuestController.QuestProgress currentQuest,
        string actualPrompt, bool checkAllSteps)
    {
        Quest quest = currentQuest.Quest;
        if (checkAllSteps)
        {
            if (HandleExplicitQuestYesNo(addonSelectYesno, currentQuest, actualPrompt))
                return true;
        }

        QuestStep? step = currentQuest.FindStep();
        if (step != null && HandleDefaultYesNo(addonSelectYesno, quest, step, step.DialogueChoices, actualPrompt))
            return true;

        if (HandleOwnQuestion(addonSelectYesno, currentQuest, actualPrompt))
            return true;

        if (HandleTravelYesNo(addonSelectYesno, currentQuest, actualPrompt))
            return true;

        // After the travel checks: this takes any prompt during a quest battle step.
        if (IsQuestBattleYesNo(quest.Id, step))
        {
            ConfirmQuestBattle(addonSelectYesno, quest, step!, actualPrompt);
            return true;
        }

        return false;
    }

    // After a restart the player can be in a later step's dialogue; answer only exact matches.
    internal unsafe bool TryHandleStartupDialogue()
    {
        if (_questController.HasExternalOperation || _questController.StartedQuest is not { } quest ||
            !_gameGui.TryGetAddonByName("SelectYesno", out AddonSelectYesno* addon) ||
            !addon->AtkUnitBase.IsVisible || !new AddonMaster.SelectYesno(addon).IsAddonReady ||
            addon->AtkUnitBase.AtkValues == null || addon->AtkUnitBase.AtkValuesCount == 0 ||
            addon->YesButton == null || addon->YesButton->AtkComponentBase.OwnerNode == null || !addon->YesButton->IsEnabled)
            return false;

        string? prompt = AtkValueAdapter.ReadString(addon->AtkUnitBase.AtkValues[0]);
        return prompt != null && (HandleExplicitQuestYesNo(addon, quest, prompt) || HandleOwnQuestion(addon, quest, prompt));
    }

    // Paths only hold a yes/no answer when it is No; a quest battle step takes its own prompts.
    private unsafe bool HandleOwnQuestion(AddonSelectYesno* addon, QuestController.QuestProgress progress, string prompt) =>
        progress.FindStep() is not { InteractionType: EInteractionType.SinglePlayerDuty } &&
        _dialogueReferenceResolver.IsOwnQuestion(progress.Quest, prompt) &&
        (HandleExplicitQuestYesNo(addon, progress, prompt) ||
         HandleDefaultYesNo(addon, progress.Quest, null,
             [new DialogueChoice { Type = EDialogChoiceType.YesNo, Prompt = ExcelRef.FromSheetValue(prompt), Yes = true }], prompt));

    private unsafe bool HandleExplicitQuestYesNo(AddonSelectYesno* addon, QuestController.QuestProgress progress, string prompt)
    {
        if (progress.FindSequence() is not { } sequence)
            return false;

        foreach (DialogueChoice choice in ExplicitYesNoChoices(sequence, progress.Quest.Root.QuestSequence))
        {
            StringOrRegex? expected = _dialogueReferenceResolver.Resolve(progress.Quest, choice.ExcelSheet,
                choice.Prompt, choice.PromptIsRegularExpression);
            if (expected != null && DialogueReferenceResolver.IsMatch(prompt, expected) &&
                HandleDefaultYesNo(addon, progress.Quest, null, [choice], prompt))
                return true;
        }
        return false;
    }

    internal static IEnumerable<DialogueChoice> ExplicitYesNoChoices(QuestSequence sequence,
        IEnumerable<QuestSequence> quest) =>
        sequence.Steps.SelectMany(step => step.DialogueChoices).Concat(OtherSequenceChoices(sequence, quest))
            .Where(IsExplicitYesNo);

    // A quest's own text key can be asked in another sequence than the path expects (3279, 3234).
    internal static IEnumerable<DialogueChoice> OtherSequenceChoices(QuestSequence? sequence,
        IEnumerable<QuestSequence> quest) =>
        quest.Where(x => x != sequence).SelectMany(x => x.Steps).SelectMany(step => step.DialogueChoices)
            .Where(choice => choice is { ExcelSheet: null, Prompt.Type: ExcelRef.EType.Key });

    private static bool IsExplicitYesNo(DialogueChoice choice) =>
        choice.Type == EDialogChoiceType.YesNo && choice.Prompt != null;

    private unsafe bool HandleDefaultYesNo(AddonSelectYesno* addonSelectYesno, Quest quest,
        QuestStep? step, IList<DialogueChoice> dialogueChoices, string actualPrompt)
    {
        if (step is { InteractionType: EInteractionType.RegisterFreeOrFavoredAetheryte, Aetheryte: { } aetheryteLocation })
        {
            AetheryteRegistrationResult registrationResult = _aetheryteFunctions.CanRegisterFreeOrFavored(aetheryteLocation);
            if (registrationResult == AetheryteRegistrationResult.FreeDestination)
            {
                dialogueChoices =
                [
                    ..dialogueChoices,
                    new()
                    {
                        Type = EDialogChoiceType.YesNo,
                        ExcelSheet = "Addon",
                        Prompt = ExcelRef.FromRowId(102334),
                        Yes = true,
                    },
                ];
            }
            else if (registrationResult == AetheryteRegistrationResult.FavoredDestination)
            {
                dialogueChoices =
                [
                    ..dialogueChoices,
                    new()
                    {
                        Type = EDialogChoiceType.YesNo,
                        ExcelSheet = "Addon",
                        Prompt = ExcelRef.FromRowId(102306),
                        Yes = true,
                    },
                ];
            }
        }

        foreach (DialogueChoice dialogueChoice in dialogueChoices)
        {
            if (dialogueChoice.Type != EDialogChoiceType.YesNo)
                continue;

            if (dialogueChoice.Prompt == null && dialogueChoice.Yes)
            {
                _logger.LogInformation("Forcing Yes because no key for this prompt is currently available.");
                addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
                return true;
            }

            if (dialogueChoice.DataId != null && dialogueChoice.DataId != GameFunctions.GetBaseId(_targetManager.Target))
            {
                _logger.LogDebug(
                    "Skipping entry in DialogueChoice expecting target dataId {ExpectedDataId}, actual target is {ActualTargetId}",
                    dialogueChoice.DataId, GameFunctions.GetBaseId(_targetManager.Target));
                continue;
            }

            StringOrRegex? excelPrompt = _dialogueReferenceResolver.Resolve(quest, dialogueChoice.ExcelSheet, dialogueChoice.Prompt,
                dialogueChoice.PromptIsRegularExpression);
            if (excelPrompt == null || !DialogueReferenceResolver.IsMatch(actualPrompt, excelPrompt))
            {
                _logger.LogInformation("Unexpected excelPrompt: {ExcelPrompt}, actualPrompt: {ActualPrompt}",
                    excelPrompt, actualPrompt);
                continue;
            }

            bool leaveToPlayer = _configuration.General.DontSkipCutscenes && !DialogueChoiceHandler.IsMenu(dialogueChoice);
            if (leaveToPlayer)
            {
                string message = $"Question: '{actualPrompt}', scripted: {(dialogueChoice.Yes ? "Yes" : "No")}";
                _toastGui.ShowQuest(message);
                _chatGui.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor);
            }
            _logger.LogInformation("Returning {YesNo} for '{Prompt}'", dialogueChoice.Yes ? "Yes" : "No", actualPrompt);
            if (!leaveToPlayer)
                addonSelectYesno->AtkUnitBase.FireCallbackInt(dialogueChoice.Yes ? 0 : 1);
            return true;
        }

        DialogueChoiceHandler.LastUnansweredPrompt = actualPrompt;
        return false;
    }

    private bool IsQuestBattleYesNo(ElementId questId, QuestStep? step)
    {
        if (step is { InteractionType: EInteractionType.SinglePlayerDuty } &&
            _bossModIpc.CanRunQuestBattle(questId, step.SinglePlayerDutyOptions))
        {
            return true;
        }

        return false;
    }

    // Click Yes (Normal) if 823 didn't start the duty.
    private unsafe void ConfirmQuestBattle(AddonSelectYesno* addonSelectYesno, Quest quest,
        QuestStep step, string actualPrompt)
    {
        QuestController.QuestProgress? currentQuest = _questController.StartedQuest;
        if (currentQuest == null || currentQuest.Quest.Id != quest.Id || currentQuest.FindStep() != step)
            return;
        if (_questBattleConfirmation is { } pending && pending.IsCurrent(currentQuest) && string.Equals(pending.Prompt, actualPrompt, StringComparison.Ordinal))
            return;

        _questBattleConfirmation = null;
        byte difficulty = Configuration.SinglePlayerDutyConfiguration.RetryDifficulty;
        _logger.LogInformation("Requesting solo quest battle at difficulty {Difficulty}", difficulty);

        if (!GameMain.ExecuteCommand((int)GameCommand.StartQuestBattle, difficulty))
        {
            _logger.LogInformation("StartQuestBattle was rejected; confirming Yes (Normal)");
            addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
            return;
        }

        _questBattleConfirmation = new QuestBattleConfirmation(currentQuest, actualPrompt, DateTime.UtcNow);
    }

    private void OnAutomationTypeChanged(object? sender, AutomationEventArgs e)
    {
        if (e.AutomationType == QuestController.EAutomationType.Manual)
            _questBattleConfirmation = null;
    }

    private unsafe void ConfirmNormalFallback(IFramework framework)
    {
        if (_questBattleConfirmation is not { } confirmation)
            return;

        QuestController.QuestProgress? currentQuest = _questController.StartedQuest;
        if (!_questController.IsRunning || _questController.HasExternalOperation ||
            _condition[ConditionFlag.BoundByDuty] || !confirmation.IsCurrent(currentQuest))
        {
            _questBattleConfirmation = null;
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (now < confirmation.NextCheckAt)
            return;

        // The duty prompt can keep OccupiedInCutSceneEvent set.
        bool loading = _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51];
        string? prompt = null;
        bool ready = false;
        if (_gameGui.TryGetAddonByName("SelectYesno", out AddonSelectYesno* addon))
        {
            if (addon->AtkUnitBase.AtkValues != null && addon->AtkUnitBase.AtkValuesCount > 0)
                prompt = AtkValueAdapter.ReadString(addon->AtkUnitBase.AtkValues[0]);
            ready = addon->AtkUnitBase.IsVisible && new AddonMaster.SelectYesno(addon).IsAddonReady &&
                addon->YesButton != null && addon->YesButton->AtkComponentBase.OwnerNode != null &&
                addon->YesButton->IsEnabled;
        }

        switch (confirmation.Check(now, currentQuest, prompt, ready, loading))
        {
            case QuestBattleConfirmation.Result.Wait:
                return;
            case QuestBattleConfirmation.Result.Confirm:
                _questBattleConfirmation = null;
                _logger.LogInformation("StartQuestBattle did not enter the duty; confirming Yes (Normal)");
                addon->AtkUnitBase.FireCallbackInt(0);
                return;
            default:
                _questBattleConfirmation = null;
                _logger.LogInformation("Solo duty confirmation expired or its quest/dialog changed; leaving the dialog untouched");
                return;
        }
    }

    internal sealed class QuestBattleConfirmation(QuestController.QuestProgress quest, string prompt, DateTime requestedAt)
    {
        internal enum Result
        {
            Wait,
            Confirm,
            Cancel,
        }

        private readonly QuestController.StepProgress _step = quest.StepProgress;
        private readonly DateTime _expiresAt = requestedAt.AddMinutes(2);
        private bool _finished;
        public string Prompt { get; } = prompt;
        public DateTime NextCheckAt { get; private set; } = requestedAt.AddSeconds(2);

        public bool IsCurrent(QuestController.QuestProgress? current) =>
            current != null && ReferenceEquals(current, quest) && ReferenceEquals(current.StepProgress, _step);

        public Result Check(DateTime now, QuestController.QuestProgress? current, string? actualPrompt, bool ready, bool loading)
        {
            if (_finished || now >= _expiresAt || !IsCurrent(current) ||
                (actualPrompt != null && !string.Equals(actualPrompt, Prompt, StringComparison.Ordinal)))
            {
                _finished = true;
                return Result.Cancel;
            }
            if (now < NextCheckAt)
                return Result.Wait;

            NextCheckAt = now.AddMilliseconds(500);
            if (loading || !ready || actualPrompt == null)
                return Result.Wait;

            _finished = true;
            return Result.Confirm;
        }
    }

    private unsafe bool HandleTravelYesNo(AddonSelectYesno* addonSelectYesno,
        QuestController.QuestProgress currentQuest, string actualPrompt)
    {
        if (_ticketRegex.IsMatch(actualPrompt))
        {
            _logger.LogInformation("Paying gil instead of using an aetheryte ticket");
            if (!_ticketHintShown)
            {
                _chatGui.Print(_L("Paid gil instead of using an aetheryte ticket. To use tickets, change 'Aetheryte Ticket Usage' in the game's Teleport settings."),
                    CommandHandler.MessageTag, CommandHandler.TagColor);
                _ticketHintShown = true;
            }

            addonSelectYesno->AtkUnitBase.FireCallbackInt(1);
            return true;
        }

        if (_questController.IsRunning && _hqTradeRegex != null && _hqTradeRegex.IsMatch(actualPrompt))
        {
            _logger.LogInformation("Automatically confirming HQ item trade");
            addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
            return true;
        }

        if (_questController.IsRunning && _overCapRegexes.Any(regex => regex.IsMatch(actualPrompt)))
        {
            if (_configuration.General.ConfirmCurrencyOverCap)
            {
                _logger.LogInformation("Confirming reward over the currency cap: {Prompt}", actualPrompt);
                _chatGui.Print(_L("Confirmed going over a currency cap; the excess was discarded."), CommandHandler.MessageTag, CommandHandler.TagColor);
                addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
            }
            else
            {
                _logger.LogInformation("Reward would go over the currency cap, stopping: {Prompt}", actualPrompt);
                _chatGui.Print(_L("Stopped: this reward would go over a currency cap. Spend some first, or turn on 'Keep going when a reward goes over a currency cap' on the Questing settings page."), CommandHandler.MessageTag, CommandHandler.TagColor);
                _questController.Stop("Currency over cap");
            }

            return true;
        }

        if (_questController.IsRunning && _gameGui.TryGetAddonByName("HousingSelectBlock", out AtkUnitBase* _))
        {
            _logger.LogInformation("Automatically confirming ward selection");
            addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
            return true;
        }

        ushort? targetTerritoryId = _travelDestinationResolver.FindTargetTerritory(currentQuest);
        if (targetTerritoryId != null &&
            _travelDestinationResolver.TryFindWarp(targetTerritoryId.Value, actualPrompt, out uint? warpId, out string? warpText))
        {
            _logger.LogInformation("Using warp {Id}, {Prompt}", warpId, warpText);
            addonSelectYesno->AtkUnitBase.FireCallbackInt(0);
            return true;
        }

        return false;
    }

    private unsafe void HandleDifficultyYesNo(AtkUnitBase* difficultyAddon, bool checkAllSteps)
    {
        if (!_questController.IsRunning || _questController.HasExternalOperation)
            return;

        QuestController.QuestProgress? currentQuest = _questController.StartedQuest;
        if (currentQuest == null)
            return;

        Quest quest = currentQuest.Quest;
        bool autoConfirm;
        if (checkAllSteps)
        {
            QuestSequence? sequence = currentQuest.FindSequence();
            autoConfirm = sequence != null && sequence.Steps.Any(step => IsQuestBattleYesNo(quest.Id, step));
        }
        else
        {
            QuestStep? step = currentQuest.FindStep();
            autoConfirm = step != null && IsQuestBattleYesNo(quest.Id, step);
        }

        if (autoConfirm)
        {
            _logger.LogInformation("Confirming difficulty ({Difficulty}) for quest battle", Configuration.SinglePlayerDutyConfiguration.RetryDifficulty);
            AtkValue* selectChoice = stackalloc AtkValue[]
            {
                new() { Type = AtkValueType.Int, Int = 0 },
                new() { Type = AtkValueType.Int, Int = Configuration.SinglePlayerDutyConfiguration.RetryDifficulty },
            };
            difficultyAddon->FireCallback(2, selectChoice);
        }
    }
}
