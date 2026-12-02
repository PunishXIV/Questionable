using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class CommandHandler : IDisposable
{
    public const ushort TagColor = 576;
    public static readonly string MessageTag = $"QST v{typeof(QuestionablePlugin).Assembly.GetName().Version!.ToString(4)}";
    private readonly IChatGui _chatGui;
    private readonly IClientState _clientState;

    private readonly ICommandManager _commandManager;
    private readonly Configuration _configuration;
    private readonly ConfigWindow _configWindow;
    private readonly IDataManager _dataManager;
    private readonly DebugOverlay _debugOverlay;
    private readonly GameFunctions _gameFunctions;
    private readonly JournalProgressWindow _journalProgressWindow;
    private readonly MovementController _movementController;
    private readonly OneTimeSetupWindow _oneTimeSetupWindow;
    private readonly PathEditorWindow _pathEditorWindow;
    private readonly QueueComponent _queueComponent;
    private readonly QuestController _questController;
    private readonly QuestStarter _questStarter;
    private readonly CharacterRun _characterRun;
    private readonly RetainerPass _retainerPass;
    private readonly QuestFunctions _questFunctions;
    private readonly QuestRegistry _questRegistry;
    private readonly QuestSelectionWindow _questSelectionWindow;
    private readonly QuestSimWindow _questSimWindow;
    private readonly QuestValidationWindow _questValidationWindow;
    private readonly QuestWindow _questWindow;
    private readonly QuestData _questData;
    private readonly EventInfoComponent _eventInfoComponent;
    private readonly OpenQuestCleanUp _openQuestCleanUp;
    private readonly ITargetManager _targetManager;
    private readonly DailiesController _dailiesController;
    private readonly NavCheck _navCheck;
    private readonly WhatsNewWindow _whatsNewWindow;

    private IReadOnlyList<uint> _lastUnlockLinks = [];

    public CommandHandler(
        ICommandManager commandManager,
        IChatGui chatGui,
        QuestController questController,
        QuestStarter questStarter,
        CharacterRun characterRun,
        RetainerPass retainerPass,
        MovementController movementController,
        QuestRegistry questRegistry,
        ConfigWindow configWindow,
        DebugOverlay debugOverlay,
        OneTimeSetupWindow oneTimeSetupWindow,
        QuestWindow questWindow,
        QuestSelectionWindow questSelectionWindow,
        QuestSimWindow questSimWindow,
        JournalProgressWindow journalProgressWindow,
        QueueComponent queueComponent,
        QuestValidationWindow questValidationWindow,
        ITargetManager targetManager,
        QuestFunctions questFunctions,
        GameFunctions gameFunctions,
        IDataManager dataManager,
        IClientState clientState,
        Configuration configuration,
        QuestData questData,
        EventInfoComponent eventInfoComponent,
        OpenQuestCleanUp openQuestCleanUp,
        DailiesController dailiesController,
        NavCheck navCheck,
        WhatsNewWindow whatsNewWindow,
        PathEditorWindow pathEditorWindow)
    {
        _pathEditorWindow = pathEditorWindow;
        _dailiesController = dailiesController;
        _navCheck = navCheck;
        _whatsNewWindow = whatsNewWindow;
        _commandManager = commandManager;
        _chatGui = chatGui;
        _questController = questController;
        _questStarter = questStarter;
        _characterRun = characterRun;
        _retainerPass = retainerPass;
        _movementController = movementController;
        _questRegistry = questRegistry;
        _configWindow = configWindow;
        _debugOverlay = debugOverlay;
        _oneTimeSetupWindow = oneTimeSetupWindow;
        _questWindow = questWindow;
        _questSelectionWindow = questSelectionWindow;
        _questSimWindow = questSimWindow;
        _journalProgressWindow = journalProgressWindow;
        _queueComponent = queueComponent;
        _questValidationWindow = questValidationWindow;
        _targetManager = targetManager;
        _questFunctions = questFunctions;
        _gameFunctions = gameFunctions;
        _dataManager = dataManager;
        _clientState = clientState;
        _configuration = configuration;
        _questData = questData;
        _eventInfoComponent = eventInfoComponent;
        _openQuestCleanUp = openQuestCleanUp;

        _clientState.Logout += OnLogout;
        string[] help = [_L("Opens the quest window"), .. HelpLines()];
        _commandManager.AddHandler("/qst", new(ProcessCommand)
        {
            HelpMessage = string.Join($"{Environment.NewLine}\t", help)
        });
    }

    public void Dispose()
    {
        _commandManager.RemoveHandler("/qst");
        _clientState.Logout -= OnLogout;
    }

    private void ProcessCommand(string command, string arguments)
    {
        if (OpenSetupIfNeeded(arguments))
            return;

        string[] parts = arguments.Split(' ');
        if (NeedsDebug(parts[0]) && !_configuration.Advanced.Debug)
        {
            PrintUnknown(parts[0]);
            return;
        }

        switch (parts[0])
        {
            case "h":
            case "help":
            case "ha":
            case "help-all":
                PrintHelp(HelpLines());
                if (_configuration.Advanced.Debug)
                {
                    _chatGui.Print(_L("/qst do <questId> - highlights the specified quest in the debug overlay (requires debug overlay to be enabled)"), MessageTag, TagColor);
                    _chatGui.Print(_L("/qst do - clears the highlighted quest in the debug overlay (requires debug overlay to be enabled)"), MessageTag, TagColor);
                    _chatGui.Print(_L("/qst sim [questId] [sequence] [step] - simulates the quest, from where you are if no sequence is given (opens the quest sim window if no questId is given)"), MessageTag, TagColor);
                    _chatGui.Print(_L("/qst mountid - prints information about your current mount"), MessageTag, TagColor);
                    _chatGui.Print(_L("/qst jobgear [80|89|99] - collects the free job gear for your current job now, even if you have better gear"), MessageTag, TagColor);
                }

                break;

            case "c":
            case "config":
                _configWindow.ToggleOrUncollapse();
                break;

            case "editor":
                OpenPathEditor(parts.Skip(1).FirstOrDefault(x => x.Length > 0));
                break;

            case "start":
                _questWindow.IsOpenAndUncollapsed = true;
                if (!_questStarter.TryResume("Start command"))
                {
                    if (_characterRun.StartsList)
                        _characterRun.Start();
                    else
                        _questStarter.Start("Start command");
                }
                break;

            case "dailies":
                _questWindow.IsOpenAndUncollapsed = true;
                _dailiesController.Start();
                break;

            case "stop":
                if (!_questController.HasExternalOperation)
                    _movementController.Stop();
                _questController.StopRequested(QuestStopPolicy.CommandStopReason);
                _characterRun.Cancel();
                _retainerPass.Cancel();
                break;

            case "reload":
                _questWindow.Reload();
                break;

            case "skipstep":
                if (_questController.CurrentQuest == null)
                    _chatGui.PrintError(_L("There's no current quest."), MessageTag, TagColor);
                else if (!_questController.CanSkipStep())
                    _chatGui.PrintError(_L("The last step of a sequence can't be skipped; the game moves the quest on once it's done."), MessageTag, TagColor);
                else
                    _questController.SkipStep();
                break;

            case "do":
                ConfigureDebugOverlay(parts.Skip(1).ToArray());
                break;

            case "next":
                SetNextQuest(parts.Skip(1).ToArray());
                break;

            case "sim":
                SetSimulatedQuest(parts.Skip(1).ToArray());
                break;

            case "which":
                if (_targetManager.Target == null)
                    _chatGui.Print(_L("Target an NPC first, then use /qst which."), MessageTag, TagColor);
                else
                    _questSelectionWindow.OpenForTarget(_targetManager.Target, GameFunctions.GetBaseId(_targetManager.Target));
                break;

            case "z":
            case "zone":
                if (parts.Length < 2)
                    _questSelectionWindow.OpenForCurrentZone();
                else if (uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint zoneId))
                    _questSelectionWindow.OpenForZone(zoneId);
                else
                    PrintNotNumber(parts[1]);
                break;

            case "j":
            case "journal":
                _journalProgressWindow.ToggleOrUncollapse();
                break;

            case "p":
            case "priority":
                _queueComponent.Open();
                break;

            case "cleanup":
                _openQuestCleanUp.Run();
                break;

            case "mountid":
                PrintMountId();
                break;

            case "handle-interrupt":
                _questController.InterruptQueueWithCombat();
                break;

            case "validation":
                _questValidationWindow.ToggleOrUncollapse();
                break;

            case "whatsnew":
                _whatsNewWindow.ShowAll();
                break;

            case "d2qwh":
                if (parts.Length < 2)
                    break;
                string highText = FormatQuestWork(parts.Skip(1).ToArray(), high: true);
                ImGui.SetClipboardText(highText);
                _chatGui.Print(highText);
                break;

            case "d2qwl":
                if (parts.Length < 2)
                    break;
                string lowText = FormatQuestWork(parts.Skip(1).ToArray());
                ImGui.SetClipboardText(lowText);
                _chatGui.Print(lowText);
                break;

            case "gen":
                _questRegistry.OpenEditor();
                break;

            case "debug":
            case "debugmode":
                _configuration.Advanced.Debug = !_configuration.Advanced.Debug;
                _configuration.Save();
                _chatGui.Print(_configuration.Advanced.Debug ? _L("Debug mode enabled.") : _L("Debug mode disabled."),
                    MessageTag, TagColor);
                break;

            case "rewards":
                ushort rewardsId = 2772;
                if (parts.Length > 1 && !ushort.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out rewardsId))
                {
                    PrintNotNumber(parts[1]);
                    break;
                }

                if (_questData.TryGetQuestInfo(new QuestId(rewardsId), out var info) &&
                    info is QuestInfo questInfo &&
                    questInfo.ItemRewards.Concat(questInfo.TripleTriadCardRewards).Select(x => x.ToString()) is var rewards &&
                    rewards.ToArray().Length != 0)
                    _chatGui.Print($"{string.Join(',', rewards)}", MessageTag, TagColor);
                else
                    _chatGui.Print("no results", MessageTag, TagColor);
                break;

            case "tname":
                if (parts.Length == 1)
                    break;
                if (uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint territoryId))
                    _chatGui.Print($"{TerritoryData.GetNameAndId(territoryId)}");
                else
                    PrintNotNumber(parts[1]);
                break;

            case "titlebarpill":
                _configuration.General.TitleBarPillCenter = !_configuration.General.TitleBarPillCenter;
                _configuration.Save();
                break;

            case "jobgear":
                _questStarter.CollectJobGear(
                    parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int gearLevel)
                        ? gearLevel
                        : null);
                break;

            case "navcheck":
                if (parts.Length > 1 && parts[1] == "stop")
                    _navCheck.Stop();
                else if (parts.Length > 1 && parts[1] == "all")
                    _navCheck.Start(_questRegistry.AllQuests.ToList(), "all");
                else if (parts.Length > 1 && ElementId.TryFromString(parts[1], out ElementId? navQuestId) &&
                         navQuestId != null && _questRegistry.TryGetQuest(navQuestId, out Quest? navQuest))
                    _navCheck.Start([navQuest], navQuestId.ToString());
                else if (parts.Length == 1 && _questController.CurrentQuest?.Quest is { } currentQuest)
                    _navCheck.Start([currentQuest], currentQuest.Id.ToString());
                else
                    _chatGui.PrintError("Usage: /qst navcheck [questId|all|stop] (no argument checks the current quest)",
                        MessageTag, TagColor);
                break;

            case "eventquests":
                var eventQuests = _eventInfoComponent.GetActiveQuests().Select(q => q.ToString()).ToArray();
                if (eventQuests.Length > 0)
                    _chatGui.Print(string.Join(", ", eventQuests));
                else
                    _chatGui.Print("There are no active event quests.", MessageTag, TagColor);
                break;

            case "unlock-links":
                IReadOnlyList<uint>? unlockLinks = _gameFunctions.GetUnlockLinks();
                if (unlockLinks != null)
                {
                    _chatGui.Print(_LF("Saved {0} unlock links to log.", unlockLinks.Count), MessageTag, TagColor);

                    List<uint> newUnlockLinks = unlockLinks.Except(_lastUnlockLinks).ToList();
                    if (_lastUnlockLinks.Count > 0 && newUnlockLinks.Count > 0)
                        _chatGui.Print(_LF("New unlock links: {0}", string.Join(", ", newUnlockLinks)), MessageTag, TagColor);

                    _lastUnlockLinks = unlockLinks;
                }
                else
                    _chatGui.PrintError(_L("Could not query unlock links."), MessageTag, TagColor);

                break;

            case "taxi":
                unsafe
                {
                    List<string> taxiStands = [];
                    ExcelSheet<ChocoboTaxiStand> taxiStandNames = _dataManager.GetExcelSheet<ChocoboTaxiStand>();
                    UIState* uiState = UIState.Instance();
                    for (byte i = 0; i < uiState->UnlockedChocoboTaxiStands.Length * 8; ++i)
                    {
                        if (!uiState->IsChocoboTaxiStandUnlocked(i + 0x120000u) && taxiStandNames.HasRow(i + 0x120000u))
                        {
                            ChocoboTaxiStand row = taxiStandNames.GetRow(i + 0x120000u);
                            // 0 and 1 are unused
                            if (row.TargetLocations[0].RowId >= 2)
                                taxiStands.Add(string.Create(CultureInfo.InvariantCulture, $"{row.PlaceName} ({i})"));
                        }
                    }

                    _chatGui.Print(_L("Locked taxi stands:"), MessageTag, TagColor);
                    foreach (string taxiStand in taxiStands)
                        _chatGui.Print($"- {taxiStand}", MessageTag, TagColor);
                }

                break;

            case "festivals":
                unsafe
                {
                    List<string> activeFestivals = [];
                    for (byte i = 0; i < 4; ++i)
                    {
                        GameMain.Festival festival = GameMain.Instance()->ActiveFestivals[i];
                        if (festival.Id == 0)
                            continue;

                        activeFestivals.Add($"{festival.Id}({festival.Phase})");
                    }

                    _chatGui.Print(_LF("Active festivals: {0}", string.Join(", ", activeFestivals)), MessageTag, TagColor);
                }

                break;

            case "loc":
                _configuration.Advanced.DebugLocalisation = !_configuration.Advanced.DebugLocalisation;
                _configuration.Save();
                _chatGui.Print(_L("This setting takes effect after the plugin is reloaded."));
                break;

            case "redeem":
                _questStarter.RedeemRewards(dry: parts.Length > 1 && parts[1].EqualsIgnoreCaseAny("dry"));
                break;

            case "deliveries":
                _questStarter.RunCustomDeliveries();
                break;

            case "mail":
                _questStarter.ClaimMail();
                break;

            case "":
                _questWindow.ToggleOrUncollapse();
                break;

            default:
                PrintUnknown(parts[0]);
                break;
        }
    }

    private static string[] HelpLines() =>
    [
        _L("/qst help - lists these commands"),
        _L("/qst config - opens the settings window"),
        _L("/qst start - starts doing quests"),
        _L("/qst stop - stops doing quests"),
        _L("/qst dailies - accepts and does the allied society dailies ticked in the journal"),
        _L("/qst reload - reloads all quest data"),
        _L("/qst skipstep - skips the current quest step, e.g. one you finished by hand"),
        _L("/qst next <questId> - sets the next quest to do (or clears it if no questId is specified)"),
        _L("/qst which - shows all quests starting with your selected target"),
        _L("/qst zone - shows all quests starting in the current zone (only includes quests with a known quest path, and currently visible unaccepted quests)"),
        _L("/qst journal - toggles the Journal Progress window"),
        _L("/qst priority - opens the Priority Quests tab"),
        _L("/qst validation - toggles the Quest Validation window"),
        _L("/qst editor [questId] - opens the path editor on that quest, or on the current one"),
        _L("/qst cleanup - adds every quest you already have open to Priority Quests, finished ones first"),
        _L("/qst handle-interrupt - makes Questionable fight now, e.g. after you pulled enemies yourself"),
        _L("/qst redeem - redeems all reward items in your inventory"),
        _L("/qst deliveries - has Satisfy do this week's custom deliveries"),
        _L("/qst mail - claims your Mog Station and reward mail through Mogmail"),
        _L("/qst whatsnew - shows what changed in recent updates"),
    ];

    private void PrintHelp(string[] lines)
    {
        _chatGui.Print(_L("Available commands:"), MessageTag, TagColor);
        _chatGui.Print(_L("/qst - toggles the quest window"), MessageTag, TagColor);
        foreach (string line in lines)
            _chatGui.Print(line, MessageTag, TagColor);
    }

    internal static bool NeedsDebug(string subcommand) =>
        subcommand is "do" or "sim" or "mountid" or "gen" or "d2qwh" or "d2qwl" or "rewards" or "tname" or "jobgear" or
            "navcheck" or "eventquests" or "unlock-links" or "taxi" or "festivals" or "loc";

    private void PrintUnknown(string subcommand) =>
        _chatGui.PrintError(_LF("Unknown subcommand {0}", subcommand), MessageTag, TagColor);

    private void OpenPathEditor(string? argument)
    {
        if (argument != null)
        {
            if (ElementId.TryFromString(argument, out ElementId? questId) && questId != null)
                _pathEditorWindow.Open(questId);
            else
                _chatGui.PrintError(_LF("'{0}' is not a quest ID.", argument), MessageTag, TagColor);
        }
        else if ((_questController.StartedQuest ?? _questController.CurrentQuest)?.Quest.Id is { } current)
            _pathEditorWindow.Open(current);
        else
            _pathEditorWindow.Open();
    }

    private void PrintNotNumber(string value) =>
        _chatGui.PrintError(_LF("'{0}' is not a number.", value), MessageTag, TagColor);

    [SuppressMessage("Globalization", "CA1305")]
    private static string FormatQuestWork(string[] parts, bool high = false)
    {
        List<string> values = [];
        foreach (string part in parts)
        {
            if (!byte.TryParse(part.RemoveOtherChars("0123456789"), NumberStyles.None, CultureInfo.InvariantCulture, out byte d))
                continue;

            QuestWorkValue work = new(d);
            string value = $" {{\"{(high ? "High" : "Low")}\": {(high ? work.High : work.Low)}}}";
            if (!values.Contains(value))
                values.Add(value);
        }

        return values.Join(",");
    }

    private bool OpenSetupIfNeeded(string arguments)
    {
        if (!_configuration.IsPluginSetupComplete())
        {
            if (string.IsNullOrEmpty(arguments))
                _oneTimeSetupWindow.IsOpenAndUncollapsed = true;
            else
                _chatGui.PrintError(_L("Please complete the one-time setup first."), MessageTag, TagColor);
            return true;
        }

        return false;
    }

    private void ConfigureDebugOverlay(string[] arguments)
    {
        if (!_debugOverlay.DrawConditions())
        {
            _chatGui.PrintError(_L("You don't have the debug overlay enabled."), MessageTag, TagColor);
            return;
        }

        if (arguments.Length >= 1 && ElementId.TryFromString(arguments[0], out ElementId? questId) && questId != null)
        {
            if (_questRegistry.TryGetQuest(questId, out Quest? quest))
            {
                _debugOverlay.HighlightedQuest = quest.Id;
                _chatGui.Print(_LF("Set highlighted quest to {0} ({1}).", questId, quest.Info.Name), MessageTag, TagColor);
            }
            else
                _chatGui.PrintError(_LF("Unknown quest {0}.", questId), MessageTag, TagColor);
        }
        else
        {
            _debugOverlay.HighlightedQuest = null;
            _chatGui.Print(_L("Cleared highlighted quest."), MessageTag, TagColor);
        }
    }

    private void SetNextQuest(string[] arguments)
    {
        if (arguments.Length >= 1 && ElementId.TryFromString(arguments[0], out ElementId? questId) && questId != null)
        {
            (var isLocked, string[]? reasons) = _questFunctions.IsQuestLocked(questId);
            if (isLocked)
                _chatGui.PrintError(_LF("Quest {0} is locked.", questId) + (reasons != null ? string.Join(',', reasons) : ""),
                    MessageTag, TagColor);
            else if (_questRegistry.TryGetQuest(questId, out Quest? quest))
            {
                _questController.SetNextQuest(quest);
                _chatGui.Print(_LF("Set next quest to {0} ({1}).", questId, quest.Info.Name) + (reasons != null ? string.Join(',', reasons) : ""),
                    MessageTag, TagColor);
            }
            else
                _chatGui.PrintError(_LF("Unknown quest {0}.", questId) + (reasons != null ? string.Join(',', reasons) : ""),
                    MessageTag, TagColor);
        }
        else
        {
            _questController.SetNextQuest(quest: null);
            _chatGui.Print(_L("Cleared next quest."), MessageTag, TagColor);
        }
    }

    private void SetSimulatedQuest(string[] arguments)
    {
        if (arguments.Length >= 1 && ElementId.TryFromString(arguments[0], out ElementId? questId) && questId != null)
        {
            if (_questRegistry.TryGetQuest(questId, out Quest? quest))
            {
                byte sequenceId = 0;
                int stepId = 0;
                if (arguments.Length == 1 && _questFunctions.IsQuestAccepted(questId) &&
                    _questFunctions.GetQuestProgressInfo(questId)?.Sequence is { } real &&
                    quest.FindSequence(real) != null)
                    sequenceId = real;
                else if (arguments.Length >= 2 && byte.TryParse(arguments[1], out byte parsedSequence))
                {
                    QuestSequence? sequence = quest.FindSequence(parsedSequence);
                    if (sequence != null)
                    {
                        sequenceId = sequence.Sequence;
                        if (arguments.Length >= 3 && int.TryParse(arguments[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedStep))
                        {
                            QuestStep? step = sequence.FindStep(parsedStep);
                            if (step != null)
                                stepId = parsedStep;
                        }
                    }
                }

                _questStarter.SimulateQuest(quest, sequenceId, stepId);
                _chatGui.Print(_LF("Simulating quest {0} ({1}).", questId, quest.Info.Name), MessageTag, TagColor);
            }
            else
                _chatGui.PrintError(_LF("Unknown quest {0}.", questId), MessageTag, TagColor);
        }
        else
            _questSimWindow.Open(null);
    }

    private void PrintMountId()
    {
        ushort? mountId = GameFunctions.GetMountId();
        if (mountId != null)
        {
            Mount? row = _dataManager.GetExcelSheet<Mount>().GetRowOrDefault(mountId.Value);
            _chatGui.Print(
                _LF("Mount ID: {0}, Name: {1}, Obtainable: {2}", mountId, row?.Singular.ToString(null, CultureInfo.InvariantCulture) ?? "", (row?.Order == -1 ? "No" : "Yes")),
                MessageTag, TagColor);
        }
        else
            _chatGui.Print(_L("You are not mounted."), MessageTag, TagColor);
    }

    private void OnLogout(int type, int code)
    {
        _lastUnlockLinks = [];
        SetAsideQuests.Clear();
    }
}
