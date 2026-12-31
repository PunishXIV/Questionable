using EDestination = Questionable.Configuration.EDestination;
using EEndAction = Questionable.Configuration.EEndAction;
using Quest = Questionable.Domain.Quest;
using QuestProgress = Questionable.Controller.QuestController.QuestProgress;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class QuestStopPolicy
{
    internal const int MaxWaitSeconds = 3600;

    // Lifestream needs a moment before it reports itself busy.
    private static readonly TimeSpan TravelStart = TimeSpan.FromSeconds(3);

    internal const string UiStopReason = "UI stop";
    internal const string CommandStopReason = "Stop command";

    public static IReadOnlyList<string> ExcludedStopReasons { get; } = Array.AsReadOnly<string>([UiStopReason]);

    private readonly Configuration _configuration;
    private readonly Action<string> _notifyOnFailure;
    private readonly Action<string> _notify;
    private readonly Action<string> _runCommand;
    private readonly IChatGui _chatGui;
    private readonly ILogger<QuestStopPolicy> _logger;
    private readonly Action? _saveConfig;
    private readonly Func<bool> _isTraveling;
    private readonly Func<bool> _hasLifestream;
    private readonly Action _goHome;
    private Ending? _ending;

    public QuestStopPolicy(Configuration configuration, NotificationMasterIpc notifications,
        ICommandManager commands, ChatFunctions chatFunctions, IDalamudPluginInterface pluginInterface,
        LifestreamIpc lifestream, IChatGui chatGui, ILogger<QuestStopPolicy> logger)
        : this(configuration, notifications.NotifyOnFailure, notifications.Notify,
            command => Run(command, commands.ProcessCommand, chatFunctions.ExecuteCommand), chatGui, logger,
            () => pluginInterface.SavePluginConfig(configuration), () => lifestream.IsBusy,
            () => lifestream.IsLoaded(), lifestream.GoHome)
    {
    }

    internal QuestStopPolicy(Configuration configuration, Action<string> notifyOnFailure, Action<string> notify,
        Action<string> runCommand, IChatGui chatGui, ILogger<QuestStopPolicy> logger, Action? saveConfig = null,
        Func<bool>? isTraveling = null, Func<bool>? hasLifestream = null, Action? goHome = null)
    {
        _isTraveling = isTraveling ?? (() => false);
        _hasLifestream = hasLifestream ?? (() => true);
        _goHome = goHome ?? (() => { });
        _configuration = configuration;
        _notifyOnFailure = notifyOnFailure;
        _notify = notify;
        _runCommand = runCommand;
        _chatGui = chatGui;
        _logger = logger;
        _saveConfig = saveConfig;
    }

    // Otherwise the quest comes back after a reload.
    internal void RemoveStopQuest(ElementId questId)
    {
        _configuration.Stop.QuestsToStopAfter.Remove(questId);
        _configuration.Stop.SetPreset(questId, null);
        try
        {
            _saveConfig?.Invoke();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unable to save the stop list");
        }
    }

    internal Func<bool, bool>? StopHandler { get; set; }

    internal bool IsListRun { get; set; }

    internal bool EndsList { get; set; }

    public void Apply(string label, bool wasAutomatic, bool finished = false, EEndAction? endAction = null,
        bool idle = false, bool requested = false)
    {
        bool endsList = EndsList;
        EndsList = false;
        if (!wasAutomatic)
            return;

        if (ExcludedStopReasons.Any(x => label.Equals(x, StringComparison.OrdinalIgnoreCase)))
        {
            StopHandler?.Invoke(false);
            return;
        }

        Configuration.StopConfiguration stop = _configuration.Stop;
        // Play with nothing left must not travel, run commands, log out or close the game.
        if (idle && !IsListRun)
        {
            if (stop.RunCommandAfterStop || stop.Destination != EDestination.None || (endAction ?? stop.EndAction) != EEndAction.None)
                _chatGui.Print(_L("Nothing to do, so the after-run actions were skipped."), CommandHandler.MessageTag, CommandHandler.TagColor);
            StopHandler?.Invoke(false);
            return;
        }

        if (!requested || _configuration.Notifications.NotifyOnRequestedStop)
            TryRun(() => _notifyOnFailure(_L("Automatic questing has stopped.")), "stop notification");

        if (requested || (!finished && !stop.RunAfterProblemStop))
        {
            StopHandler?.Invoke(false);
            return;
        }

        bool nextCharacter = StopHandler?.Invoke(!endsList) == true;
        EEndAction action = endAction ?? stop.EndAction;
        string? final = nextCharacter ? null : GetCommand(action);
        Action? travel = stop.Destination == EDestination.HomeWorld ? _goHome
            : GetCommand(stop.Destination) is { } command ? () => _runCommand(command)
            : null;
        if (travel != null && !_hasLifestream())
        {
            Print(_L("'Go to' needs Lifestream, so Questionable stays here."));
            travel = null;
        }

        DateTime now = DateTime.Now;
        if (travel != null)
            TryRun(travel, "travel");

        _ending = new Ending
        {
            Commands = stop.RunCommandAfterStop ? [.. GetCommands(stop.CommandAfterStop)] : [],
            Final = final,
            Next = nextCharacter ? _L("the next character") : final != null ? GetName(action) : null,
            ReadyAt = travel != null ? now + TravelStart : now,
            Wait = final != null || nextCharacter
                ? TimeSpan.FromSeconds(Math.Clamp(stop.WaitSeconds, 0, MaxWaitSeconds))
                : TimeSpan.Zero,
        };
        Update(now);
    }

    internal bool IsEnding => _ending != null;

    public string? EndingStatus
    {
        get
        {
            if (_ending is not { } ending)
                return null;
            if (!ending.CommandsSent)
                return _L("Run ended: traveling first.");
            if (ending.Next == null)
                return _L("Run ended: waiting for travel to finish.");

            int seconds = (int)Math.Ceiling((ending.ReadyAt - DateTime.Now).TotalSeconds);
            return seconds > 0
                ? _LF("Run ended: {0} in {1} s.", ending.Next, seconds)
                : _LF("Run ended: {0} after travel.", ending.Next);
        }
    }

    public void CancelEnding()
    {
        if (_ending == null)
            return;

        _logger.LogInformation("Run end cancelled");
        _ending = null;
    }

    internal void Update(DateTime now)
    {
        while (_ending is { } ending && now >= ending.ReadyAt && !_isTraveling())
        {
            if (!ending.CommandsSent)
            {
                ending.CommandsSent = true;
                foreach (string command in ending.Commands)
                    TryRun(() => _runCommand(command), "stop command");
                ending.ReadyAt = now + ending.Wait;
                continue;
            }

            _ending = null;
            if (ending.Final is { } final)
                TryRun(() => _runCommand(final), "end action");
        }
    }

    private sealed class Ending
    {
        public required List<string> Commands { get; init; }
        public string? Final { get; init; }
        public string? Next { get; init; }
        public required DateTime ReadyAt { get; set; }
        public TimeSpan Wait { get; init; }
        public bool CommandsSent { get; set; }
    }

    internal static IEnumerable<string> GetCommands(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.StartsWith('/'));

    internal static string? GetCommand(EEndAction action) => action switch
    {
        EEndAction.LogOut => "/logout",
        EEndAction.CloseGame => "/shutdown",
        _ => null,
    };

    internal static string GetName(EEndAction action) => action switch
    {
        EEndAction.LogOut => _L("Log out"),
        EEndAction.CloseGame => _L("Close the game"),
        _ => _L("Nothing"),
    };

    internal static string? GetCommand(EDestination destination) => destination switch
    {
        EDestination.Auto => "/li auto",
        EDestination.Inn => "/li inn",
        EDestination.PrivateEstate => "/li home",
        EDestination.FreeCompany => "/li fc",
        EDestination.Apartment => "/li apt",
        EDestination.GrandCompany => "/li gc",
        _ => null,
    };

    internal static string GetName(EDestination destination) => destination switch
    {
        EDestination.HomeWorld => _L("Home world"),
        EDestination.Auto => _L("Home (Lifestream's /li auto)"),
        EDestination.Inn => _L("Inn room"),
        EDestination.PrivateEstate => _L("Private estate"),
        EDestination.FreeCompany => _L("Free Company estate"),
        EDestination.Apartment => _L("Apartment"),
        EDestination.GrandCompany => _L("Grand Company"),
        _ => _L("Stay here"),
    };

    internal static void Run(string command, Func<string, bool> runPlugin, Action<string> runGame)
    {
        if (!runPlugin(command))
            runGame(command);
    }

    public void ReportLevelReached(short currentLevel)
    {
        _logger.LogInformation("Reached level stop condition (level: {CurrentLevel}, target: {TargetLevel})", currentLevel, _configuration.Stop.TargetLevel);
        PrintAndNotify(_LF("Reached or exceeded target level {0}.", _configuration.Stop.TargetLevel));
    }

    public void ReportStopPoint(Quest quest)
    {
        _logger.LogInformation("Reached stopping point (quest: {QuestId})", quest.Id);
        var msg = _LF("Completed quest '{0}', which is configured as a stopping point.", quest.Info.Name);
        Print(msg);
        _notify(msg);
    }

    public void ReportPresetLoaded(Quest quest, string preset, bool stopping)
    {
        _logger.LogInformation("Stop point queued preset {Preset} (quest: {QuestId}, stopping: {Stopping})",
            preset, quest.Id, stopping);
        PrintAndNotify(stopping
            ? _LF("Completed quest '{0}', preset '{1}' is queued for the next start.", quest.Info.Name, preset)
            : _LF("Completed quest '{0}', continuing with preset '{1}'.", quest.Info.Name, preset));
    }

    public void ReportPresetMissing(Quest quest) =>
        PrintError(_LF("The preset chosen for '{0}' no longer exists, stopping instead.", quest.Info.Name), EErrorKind.Other,
            "The chosen preset no longer exists");

    public void ReportStopAfterQuest(Quest quest)
    {
        _logger.LogInformation("Stopping after current quest as requested (quest: {QuestId})", quest.Id);
        PrintAndNotify(_LF("Completed quest '{0}', stopping as requested.", quest.Info.Name));
    }

    public void ReportPriorityListDone()
    {
        _logger.LogInformation("Priority list done, stopping as configured");
        PrintAndNotify(_L("Priority Quests are done, stopping as configured."));
    }

    public void ReportStopBeforeTeleport(ITask nextTask)
    {
        string stopping = _L("Stopping before traveling to another zone, as requested.");
        _logger.LogInformation("{Stopping} (upcoming task: {Task})", stopping, nextTask);
        PrintAndNotify(stopping);
    }

    public void ReportStopAfterAttune(EAetheryteLocation aetheryte)
    {
        string stopping = _L("Attuned to the aetheryte, stopping as requested.");
        _logger.LogInformation("{Stopping} (aetheryte: {Aetheryte})", stopping, aetheryte);
        PrintAndNotify(stopping);
    }

    public void ReportAcceptStop(Quest quest, bool configStop)
    {
        _logger.LogInformation("Reached accept stopping point (quest: {QuestId})", quest.Id);
        Print(configStop
            ? _LF("Accepted quest '{0}', which is configured as a stopping point.", quest.Info.Name)
            : _LF("Accepted quest '{0}', stopping as requested.", quest.Info.Name));
    }

    public void ReportLevelTooLow(IQuestInfo quest, int playerLevel)
    {
        _logger.LogInformation(
            "Stopping automation, player level ({PlayerLevel}) < quest level ({QuestLevel}",
            playerLevel, quest.Level);
        PrintLevelStop(quest, playerLevel);
    }

    public void ReportOnlySetAsideLeft(int count) =>
        Print(_LF("Stopped: the {0} quest(s) left wait on something you have to do or get. Hover \"set aside\" in the main window to see what.", count));

    public void ReportMainScenarioLocked(IQuestInfo quest, int playerLevel)
    {
        _logger.LogInformation("Stopping automation, next MSQ {QuestId} needs level {QuestLevel} (player level {PlayerLevel})",
            quest.QuestId, quest.Level, playerLevel);
        PrintLevelStop(quest, playerLevel);
    }

    public void ReportNoSequence(QuestProgress progress) =>
        PrintError(_LF("Stopped: no path for '{0}' sequence {1}. Try 'Reload data' or report it with Stuck?",
            progress.Quest.Info.Name, progress.Sequence), EErrorKind.Path,
            string.Create(CultureInfo.InvariantCulture, $"No path for sequence {progress.Sequence}"));

    public void ReportNoStep(QuestProgress progress) =>
        PrintError(_LF("Stopped: no path for '{0}' sequence {1} step {2}. Try 'Reload data' or report it with Stuck?",
            progress.Quest.Info.Name, progress.Sequence, progress.Step), EErrorKind.Path,
            string.Create(CultureInfo.InvariantCulture, $"No path for sequence {progress.Sequence} step {progress.Step}"));

    public void ReportMissingCurrents(Quest quest, IReadOnlyList<uint> missing)
    {
        _logger.LogWarning("Aether currents not attuned in {Zone}: {Currents}", quest.Info.Name,
            string.Join(", ", quest.AllSteps()
                .Where(x => x.Step.AetherCurrentId is { } id && missing.Contains(id))
                .Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Step.AetherCurrentId} at {x.Step.Position}"))));
        PrintError(_LF("Stopped: {0} aether current(s) in '{1}' are still not attuned. See /xllog for where they are.",
            missing.Count, quest.Info.Name), EErrorKind.Other,
            string.Create(CultureInfo.InvariantCulture, $"{missing.Count} aether current(s) still not attuned"));
    }

    public void ReportStuckRetry(QuestProgress current, int attempt, int maxTries)
    {
        _logger.LogInformation("No progress for {Seconds} s, retrying step ({Attempt}/{Max}) [{QuestId}, {Sequence}, {Step}]",
            StuckWatch.DelaySeconds, attempt, maxTries, current.Quest.Id, current.Sequence, current.Step);
        Print(_LF("No progress for {0} s, retrying the step ({1}/{2}).", StuckWatch.DelaySeconds, attempt, maxTries));
    }

    public void ReportStuckLimit(Quest quest, int retries)
    {
        _logger.LogWarning("Still stuck after {Retries} retries (quest: {QuestId})", retries, quest.Id);
        PrintError((quest.Source == Quest.ESource.UserDirectory, retries) switch
            {
                (true, 0) => _LF("Stopped: still stuck on '{0}'. This quest uses the path in your own Quests folder, which may be out of date. Remove that file, press 'Reload data' and try again.",
                    quest.Info.Name),
                (false, 0) => _LF("Stopped: still stuck on '{0}'. Report it with Stuck? if it keeps happening.", quest.Info.Name),
                (true, _) => _LF("Stopped: still stuck on '{0}' after {1} retries. This quest uses the path in your own Quests folder, which may be out of date. Remove that file, press 'Reload data' and try again.",
                    quest.Info.Name, retries),
                _ => _LF("Stopped: still stuck on '{0}' after {1} retries. Report it with Stuck? if it keeps happening.",
                    quest.Info.Name, retries),
            }, EErrorKind.Step,
            string.Create(CultureInfo.InvariantCulture, $"Still stuck after {retries} retries"));
    }

    public void ReportTurnInBlocked(string message)
    {
        _logger.LogWarning("Turn-in blocked: {Message}", message);
        _chatGui.PrintError(message, CommandHandler.MessageTag, CommandHandler.TagColor);
    }

    public void ReportDeathLimit(int deaths) =>
        PrintError(_LF("Stopped: you died {0} times on this step.", deaths), EErrorKind.Death,
            string.Create(CultureInfo.InvariantCulture, $"Died {deaths} times on this step"));

    public void ReportTasksFailed(Exception e, QuestProgress? current)
    {
        _logger.LogError(e, "Failed to create tasks [{QuestId}, {Sequence}, {Step}]",
            current?.Quest.Id, current?.Sequence, current?.Step);
        string message = _L("Couldn't start the next quest step, stopping.") + " " + _L("Try 'Reload data', or report it with Stuck?");
        PrintError(message, EErrorKind.Other, $"Couldn't create the step's tasks: {e.GetType().Name}: {e.Message}");
        _notifyOnFailure(message);
    }

    private void PrintLevelStop(IQuestInfo quest, int playerLevel) =>
        Print(_LF("Stopped: '{0}' needs level {1} (you're level {2}).", quest.Name, quest.Level, playerLevel));

    private void PrintAndNotify(string message)
    {
        Print(message);
        if (_configuration.Notifications.NotifyOnStopCondition)
            _notify(message);
    }

    private void Print(string message) => _chatGui.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor);

    public event EventHandler<ProblemEventArgs>? ErrorShown;

    private void PrintError(string message, EErrorKind kind, string error)
    {
        _chatGui.PrintError(_LF("[{0}] {1}", DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), message),
            CommandHandler.MessageTag, CommandHandler.TagColor);
        ErrorShown?.Invoke(this, new ProblemEventArgs(kind, error));
    }

    private void TryRun(Action action, string operation)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unable to stop {Operation}", operation);
        }
    }
}
