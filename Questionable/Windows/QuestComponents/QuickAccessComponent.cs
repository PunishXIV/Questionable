using System.IO.Compression;
using Dalamud.Game.ClientState.Objects.SubKinds;
namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class QuickAccessComponent
(
    QuestController questController,
    QuestStarter questStarter,
    MovementController movementController,
    QuestFunctions questFunctions,
    QuestRegistry questRegistry,
    QuestValidationWindow questValidationWindow,
    JournalProgressWindow journalProgressWindow,
    QueueComponent queueComponent,
    OpenQuestCleanUp openQuestCleanUp,
    BossModIpc bossModIpc,
    SatisfyIpc satisfy,
    DailiesController dailiesController,
    Configuration configuration,
    ICommandManager commandManager,
    IObjectTable objectTable,
    IClientState clientState,
    ICondition condition,
    ITargetManager targetManager,
    RecentLog recentLog,
    ReportApi reportApi,
    AutoRetainerIpc autoRetainer,
    IChatGui chatGui,
    IDalamudPluginInterface pluginInterface)
{
    private static readonly HashSet<string> ReportedPlugins = new(StringComparer.Ordinal)
    {
        "Artisan", "AutoDuty", "AutoRetainer", "Automaton", "BossMod", "BossModReborn", "GatherChill", "Knightshopper", "Lifestream",
        "MappingTheRealm", "Mogmail", "MogVault", "PandorasBox", "SelectString", "Stylist", "TextAdvance", "vnavmesh", "vsatisfy", "WahTools",
        "WigglyQuest", "WrathCombo", "YesAlready",
    };

    public event EventHandler? Reload;

    public void Draw()
    {
        DrawPriorityQuestsButton();
        ImGui.SameLine();
        DrawJournalProgressButton();
        ImGui.SameLine();
        openQuestCleanUp.DrawRailButton();
        ImGui.SameLine();
        DrawRedeemButton();
        ImGui.SameLine();
        DrawDeliveriesButton();
        ImGui.SameLine();
        DrawDailiesButton();
        ImGui.SameLine();
        DrawReloadDataButton();
        ImGui.SameLine();
        DrawRebuildNavmeshButton();
        ImGui.SameLine();
        DrawClearObstaclesButton();

        if (pluginInterface.IsDev)
        {
            ImGui.SameLine();
            DrawValidationButton();
        }
    }

    internal void DrawPriorityQuestsButton(bool showLabel = false)
    {
        if (QstWidgets.RailButton(FontAwesomeIcon.AngleDoubleUp,
                _L("Priority Quests"),
                _L("Quests done as soon as possible."),
                enabled: objectTable[0] != null,
                showLabel: showLabel))
            queueComponent.Open();
    }

    internal void DrawRedeemButton(bool showLabel = false)
    {
        if (QstWidgets.RailButton(FontAwesomeIcon.Gift,
                _L("Redeem reward items"),
                _L("Opens reward items in your inventory now (mounts, minions, orchestrion rolls...), except ones set to never open. Same as /qst redeem."),
                enabled: objectTable[0] != null && !questController.IsRunning,
                showLabel: showLabel))
            questStarter.RedeemRewards();
    }

    internal void DrawDeliveriesButton()
    {
        string tooltip = satisfy.IsInstalled
            ? _L("Has Satisfy do this week's custom deliveries for the NPCs ticked on the Custom Deliveries page in Journal Progress. Same as /qst deliveries.")
            : _L("Satisfy (vsatisfy) is not available. Please install it first.");
        if (QstWidgets.RailButton(FontAwesomeIcon.Truck, _L("Custom Deliveries"), tooltip,
                enabled: objectTable[0] != null && !questController.IsRunning && satisfy.IsInstalled))
            questStarter.RunCustomDeliveries();
    }

    internal void DrawDailiesButton()
    {
        bool ticked = configuration.Dailies.Societies.Count > 0;
        if (QstWidgets.RailButton(FontAwesomeIcon.Handshake, _L("Allied society dailies"),
                ticked ? _L("Does today's allied society dailies for the societies ticked on the Allied Societies page in Journal Progress. Same as /qst dailies.") : _L("Tick the societies to include on the Allied Societies page in Journal Progress first."),
                enabled: ticked && objectTable[0] != null && dailiesController.CanStart))
            dailiesController.Start();
    }

    internal void DrawRebuildNavmeshButton(bool showLabel = false)
    {
        bool isNavmeshAvailable = commandManager.Commands.ContainsKey("/mtr");
        string tooltip = isNavmeshAvailable
            ? _L("Hold CTRL to enable this button. Rebuilding the navmesh will take some time.")
            : _L("MappingTheRealm is not available. Please install it first.");
        if (QstWidgets.RailButton(FontAwesomeIcon.Route, _L("Rebuild navmesh"), tooltip,
                enabled: isNavmeshAvailable && ImGui.IsKeyDown(ImGuiKey.ModCtrl),
                showLabel: showLabel))
            commandManager.ProcessCommand("/mtr rebuild");
    }

    internal void DrawClearObstaclesButton(bool showLabel = false)
    {
        bool isBossModAvailable = commandManager.Commands.ContainsKey("/vbm");
        string tooltip = isBossModAvailable
            ? _L("Clear Boss Mod obstacle maps to fix pathfinding issues. Hold CTRL to enable this button.")
            : _L("Boss Mod is not available. Please install it first.");
        if (QstWidgets.RailButton(FontAwesomeIcon.RoadBarrier, _L("Clear Boss Mod obstacle maps"), tooltip,
                enabled: isBossModAvailable && ImGui.IsKeyDown(ImGuiKey.ModCtrl),
                showLabel: showLabel))
            bossModIpc.ClearObstacleMaps();
    }

    internal void DrawReloadDataButton(bool showLabel = false)
    {
        if (QstWidgets.RailButton(FontAwesomeIcon.RedoAlt, _L("Reload data"),
                _L("Reset sequence progress and reload quest data from disk"),
                showLabel: showLabel))
            Reload?.Invoke(this, EventArgs.Empty);
    }

    internal void DrawJournalProgressButton(bool showLabel = false)
    {
        if (QstWidgets.RailButton(FontAwesomeIcon.BookBookmark, _L("Journal Progress"),
                _L("Quests, unlocks, allied societies and custom deliveries"),
                showLabel: showLabel))
            journalProgressWindow.ToggleOrUncollapse();
    }

    internal void DrawTroubleshootingButton(bool showLabel = false)
    {
        bool leftClicked = QstWidgets.RailButton(FontAwesomeIcon.LifeRing,
            _L("Stuck?"),
            _L("Saves a zip with troubleshooting information and the recent log, to attach to a report in #questionable-issues"),
            enabled: objectTable[0] != null,
            showLabel: showLabel);
        if (leftClicked)
            Export(auto: false);
    }

    internal void Export(bool auto, ProblemEventArgs? problem = null)
    {
        if (objectTable[0] == null || auto && DateTime.Now - _lastAutoExport < AutoExportGap)
            return;

        TroubleshootingReport.Input input = BuildReport(auto, problem);
        string report = TroubleshootingReport.Build(input);
        string summary = TroubleshootingReport.Json(input.Summary, input.PrivateTexts);
        string? contentId = ProfileController.CurrentContentId;
        Upload? upload = auto && Configuration.Instance().Reports.Share == true && contentId != null
            ? new(QuestReporter.CharacterHash(contentId), input.Summary.Quest, input.Summary.Kind)
            : null;
        if (auto)
            _lastAutoExport = DateTime.Now;
        if (Interlocked.Exchange(ref _exporting, 1) == 0)
            Task.Run(() => WriteReportFile(report, summary, input.PrivateTexts, contentId, auto, upload));
    }

    private sealed record Upload(string Character, string? Quest, string? Kind);

    internal static string ErrorName(EErrorKind kind) => kind switch
    {
        EErrorKind.Path => "path",
        EErrorKind.MappingTheRealm => "mtr",
        EErrorKind.Death => "death",
        EErrorKind.Step => "step",
        EErrorKind.Artisan => "artisan",
        EErrorKind.AutoDuty => "autoduty",
        EErrorKind.Feesh => "feesh",
        EErrorKind.GatherChill => "gatherchill",
        EErrorKind.Knightshopper => "knightshopper",
        _ => "other",
    };

    private static readonly TimeSpan AutoExportGap = TimeSpan.FromMinutes(5);
    private const int AutoExportsKept = 10;
    private DateTime _lastAutoExport = DateTime.MinValue;
    private int _exporting;
    private static readonly string[] LogFiles = ["dalamud.old.log", "dalamud.log"];

    private static readonly string[] LoggedPlugins = ["Questionable", "MappingTheRealm"];

    private static readonly string[] HelperPlugins =
        ["Artisan", "AutoDuty", "GatherChill", "Mogmail", "WahTools", "WrathCombo"];

    private static readonly string[] ProblemPlugins = ["BossMod", "BossModReborn"];

    private async Task WriteReportFile(string report, string summary, IReadOnlyList<string> privateTexts, string? contentId,
        bool auto, Upload? upload)
    {
        try
        {
            (DirectoryInfo folder, string file) = SaveZip(report, summary, privateTexts, contentId, auto);
            if (auto)
            {
                foreach (FileInfo old in folder.GetFiles("Questionable-error-*.zip").OrderByDescending(x => x.Name, StringComparer.Ordinal).Skip(AutoExportsKept))
                    old.Delete();
                string? code = upload == null
                    ? null
                    : await reportApi.UploadZipAsync(await File.ReadAllBytesAsync(file).ConfigureAwait(false), upload.Character,
                        upload.Quest, upload.Kind, typeof(QuickAccessComponent).Assembly.GetName().Version!.ToString(4)).ConfigureAwait(false);
                string message = code != null
                    ? _LF("Uploaded a troubleshooting zip for this error, report code {0}. If you report it in #questionable-issues, mention this code. A copy is saved in {1}", code, file)
                    : _LF("Saved a troubleshooting zip for this error: {0}. If you report it in #questionable-issues, attach this zip.", file);
                await Svc.Framework.RunOnFrameworkThread(() => chatGui.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor))
                    .ConfigureAwait(false);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
            await Svc.Framework.RunOnFrameworkThread(() => chatGui.Print(
                _LF("Troubleshooting zip saved: {0}. Create a new thread in #questionable-issues on https://discord.gg/punishxiv, describe the problem and attach this zip from the folder that just opened.", file),
                CommandHandler.MessageTag, CommandHandler.TagColor)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Couldn't write the troubleshooting zip");
        }
        finally
        {
            Interlocked.Exchange(ref _exporting, 0);
        }
    }

    private (DirectoryInfo Folder, string File) SaveZip(string report, string summary, IReadOnlyList<string> privateTexts,
        string? contentId, bool auto)
    {
        string? root = DalamudLog.FindFolder(pluginInterface.ConfigDirectory.Parent?.Parent?.FullName, File.Exists);
        List<string> entries = root == null
            ? ["No dalamud.log was found next to Questionable's settings or in its logs folder; questionable-recent.log has Questionable's own lines."]
            : [.. LogFiles.Select(x => Path.Combine(root, x)).Where(File.Exists)
                .SelectMany(x => DalamudLog.Read(x, LoggedPlugins, HelperPlugins, ProblemPlugins))];
        if (root != null && DalamudLog.IsFull(Path.Combine(root, "dalamud.log")))
            entries.Insert(0, "dalamud.log reached Dalamud's 100 MB limit and stopped growing, so it misses this session's recent lines; questionable-recent.log has Questionable's own. Restarting the game starts a new log.");
        DirectoryInfo folder = pluginInterface.ConfigDirectory.CreateSubdirectory("reports");
        string file = Path.Combine(folder.FullName,
            string.Create(CultureInfo.InvariantCulture, $"Questionable-{(auto ? "error-" : "")}{DateTime.Now:yyyy-MM-dd-HHmmss}.zip"));
        using (ZipArchive zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            AddText(zip, "report.txt", report);
            AddText(zip, "report.json", summary);
            AddText(zip, "dalamud-questionable.log", TroubleshootingReport.LogText(entries, privateTexts));
            AddText(zip, "questionable-recent.log", TroubleshootingReport.LogText(recentLog.GetLines(), privateTexts));
            if (TravelSettings(contentId) is { } travel)
                AddText(zip, "mappingtherealm-settings.txt", travel);
            if (FailedRoutes(privateTexts) is { } routes)
                AddText(zip, "mappingtherealm-failed-routes.txt", routes);
        }

        return (folder, file);
    }

    private string? TravelSettings(string? contentId)
    {
        try
        {
            string? folder = pluginInterface.ConfigDirectory.Parent?.FullName;
            string path = Path.Combine(folder ?? "", "MappingTheRealm.json");
            if (folder == null || !File.Exists(path))
                return null;

            string character = Path.Combine(folder, "MappingTheRealm", "Navigation",
                string.Create(CultureInfo.InvariantCulture, $"world-travel-{(ulong.TryParse(contentId, CultureInfo.InvariantCulture, out ulong id) ? id : 0):X16}.json"));
            return TroubleshootingReport.TravelSettings(ReadShared(path), File.Exists(character) ? ReadShared(character) : null);
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Couldn't read MappingTheRealm's settings for the troubleshooting zip");
            return null;
        }
    }

    private string? FailedRoutes(IReadOnlyList<string> privateTexts)
    {
        try
        {
            DirectoryInfo folder = new(Path.Combine(pluginInterface.ConfigDirectory.Parent?.FullName ?? "", "MappingTheRealm", "failures"));
            return folder.Exists
                ? TroubleshootingReport.FailedRoutes(folder.GetFiles("route-*.txt").OrderByDescending(x => x.Name, StringComparer.Ordinal)
                    .Select(x => ReadShared(x.FullName)), privateTexts)
                : null;
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Couldn't read MappingTheRealm's failed routes for the troubleshooting zip");
            return null;
        }
    }

    private static string ReadShared(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        using StreamWriter writer = new(zip.CreateEntry(name).Open());
        writer.Write(text);
    }

    private TroubleshootingReport.Input BuildReport(bool auto, ProblemEventArgs? problem)
    {
        Configuration config = Configuration.Instance();
        IPlayerCharacter player = (IPlayerCharacter)objectTable[0]!;
        QuestController.QuestProgress? progress = questController.CurrentQuest;
        QuestStep? step = progress?.FindStep();
        string? path = progress == null ? null : PathFingerprint(progress.Quest);

        List<string?> facts =
        [
            progress == null
                ? "Quest: none"
                : string.Create(CultureInfo.InvariantCulture, $"Quest: {progress.Quest.Id} {progress.Quest.Info.Name} | seq {progress.Sequence} step {progress.Step} | source: {progress.Quest.Source} | path {path ?? "-"}"),
            progress == null ? null : step == null
                ? "Step: no path data for this step"
                : $"Step: {step.InteractionType}, target {step.DataId?.ToString(CultureInfo.InvariantCulture) ?? "none"}, territory {TerritoryData.GetNameAndId(step.TerritoryId)}",
            progress == null ? null : $"Game quest state: {questFunctions.GetQuestProgressInfo(progress.Quest.Id)?.ToString() ?? "not accepted"}",
            $"State: {questController.AutomationType}, {(questController.IsRunning ? "running" : "idle")} | task: {questController.ToStatString()} | status: {questController.DebugState ?? "-"} | executor: {questController.CurrentTaskState ?? "-"}{(questController.HasExternalOperation ? " | plugin operation active" : "")}",
            string.Create(CultureInfo.InvariantCulture, $"Character: {player.ClassJob.Value.Abbreviation} {player.Level} | {TerritoryData.GetNameAndId(clientState.TerritoryType)} | {player.Position.ToInternalString()} | target {targetManager.Target?.BaseId.ToString(CultureInfo.InvariantCulture) ?? "none"} | flags: {DescribeConditions()}"),
            DescribePlugins(),
            TroubleshootingReport.DescribeFailure(movementController.LastFailure, DateTimeOffset.UtcNow,
                progress?.Quest.Id.ToString()),
        ];

        return new()
        {
            Header = string.Create(CultureInfo.InvariantCulture, $"{CommandHandler.MessageTag}{(pluginInterface.IsDev ? " dev" : "")} | paths {config.PathData.InstalledDataVersion} | client {clientState.ClientLanguage} | ui {config.General.Language} | profile: {(config.ActiveProfileName != null ? "yes" : "no")}"),
            Summary = new()
            {
                Version = typeof(QuickAccessComponent).Assembly.GetName().Version?.ToString(4),
                Auto = auto,
                Kind = problem != null ? ErrorName(problem.Kind) : null,
                Quest = progress?.Quest.Id.ToString(),
                Sequence = progress?.Sequence,
                Step = progress?.Step,
                Path = path,
                Interaction = step?.InteractionType.ToString(),
                Territory = clientState.TerritoryType,
                Task = problem?.Task,
                Error = problem?.Error,
            },
            Facts = facts.OfType<string>().ToList(),
            Tasks = questController.TaskList(),
            StepJson = step == null ? null : StepJson(step),
            Settings = TroubleshootingReport.ChangedSettings(config),
            Log = recentLog.GetEntries(),
            // Log lines can name alts.
            PrivateTexts = [player.Name.TextValue, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName,
                .. autoRetainer.GetCharacters().Select(x => x.Name)],
            NowUtc = DateTime.UtcNow,
        };
    }

    private static string? PathFingerprint(Quest quest)
    {
        try
        {
            return QuestReporter.Fingerprint(quest.Root);
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Couldn't fingerprint the path for the troubleshooting zip");
            return null;
        }
    }

    private static string? StepJson(QuestStep step)
    {
        try
        {
            return QuestPathJson.WriteStep(step);
        }
        catch (Exception e)
        {
            Svc.Log.Warning(e, "Couldn't write the step for the troubleshooting zip");
            return null;
        }
    }

    private string DescribeConditions()
    {
        (ConditionFlag Flag, string Name)[] flags =
        [
            (ConditionFlag.Mounted, "mounted"),
            (ConditionFlag.InFlight, "flying"),
            (ConditionFlag.InCombat, "combat"),
            (ConditionFlag.BoundByDuty, "duty"),
            (ConditionFlag.BetweenAreas, "loading"),
            (ConditionFlag.Casting, "casting"),
            (ConditionFlag.OccupiedInQuestEvent, "quest event"),
            (ConditionFlag.OccupiedInEvent, "event"),
            (ConditionFlag.WatchingCutscene, "cutscene"),
        ];
        string active = string.Join(", ", flags.Where(x => condition[x.Flag]).Select(x => x.Name));
        return active.Length == 0 ? "none" : active;
    }

    private string DescribePlugins()
    {
        List<IExposedPlugin> loaded = pluginInterface.InstalledPlugins.Where(x => x.IsLoaded).ToList();
        IEnumerable<string> related = loaded
            .Where(x => ReportedPlugins.Contains(x.InternalName))
            .OrderBy(x => x.InternalName, StringComparer.Ordinal)
            .Select(x => $"{x.InternalName} {x.Version}");
        return $"Plugins: {string.Join(", ", related)} ({loaded.Count} loaded)";
    }

    internal void DrawValidationButton(bool showLabel = false)
    {
        bool running = questRegistry.ValidationRunning;
        int errorCount = questRegistry.ValidationErrorCount;
        int infoCount = questRegistry.ValidationIssueCount - questRegistry.ValidationErrorCount;
        bool hasErrors = errorCount > 0;

        if (QstWidgets.RailButton(hasErrors ? FontAwesomeIcon.ExclamationTriangle : FontAwesomeIcon.InfoCircle,
                _L("Quest Validation"),
                (running ? "(!) " : "") + _LF("Quest validation: {0} errors, {1} notes", errorCount, infoCount),
                tint: hasErrors ? QstTheme.DangerButton : (running || infoCount > 0 ? QstTheme.Info : null),
                showLabel: showLabel))
            questValidationWindow.ToggleOrUncollapse();
    }
}
