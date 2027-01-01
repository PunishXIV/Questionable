using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Dalamud.Interface.Utility;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Questionable.Controller.Steps.Interactions;
namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed partial class ActiveQuestComponent
(
    QuestController questController,
    QuestStarter questStarter,
    CharacterRun characterRun,
    RetainerPass retainerPass,
    QuestStopPolicy stopPolicy,
    StoryCatchUp storyCatchUp,
    QuestLookAhead lookAhead,
    OperationCoordinator operations,
    MovementController movementController,
    CombatController combatController,
    GatheringController gatheringController,
    QuestFunctions questFunctions,
    ICommandManager commandManager,
    Configuration configuration,
    QuestRegistry questRegistry,
    UiUtils uiUtils,
    IChatGui chatGui,
    ICondition condition,
    PathDataUpdater pathDataUpdater,
    QuestData questData,
    QuickAccessComponent quickAccessComponent,
    CreationUtilsComponent creationUtilsComponent,
    ClassJobUtils classJobUtils,
    QuestStepsComponent questStepsComponent,
    ReliquaryComponent reliquaryComponent,
    QuestReporter questReporter,
    MappingTheRealmIpc mappingTheRealm,
    ILogger<ActiveQuestComponent> logger)
{
    [GeneratedRegex(@"\s\s+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000, "en-US")]
    private static partial Regex MultipleWhitespaceRegex { get; }
    private List<PriorityQuestInfo> PriorityQuests => questFunctions.NextPriorityQuests;
    private long _lastActive;

    private bool IsActive => questController.IsRunning || questController.HasExternalOperation ||
                             questController.AutomationType != QuestController.EAutomationType.Manual ||
                             stopPolicy.EndingStatus != null || retainerPass.Status != null || characterRun.Status != null;

    public void Draw(bool isMinimized)
    {
        DrawOperations();
        DrawCharacterRun();

        (QuestController.QuestProgress Progress, QuestController.ECurrentQuestType Type)? currentQuestDetails = questController.CurrentQuestDetails;
        QuestController.QuestProgress? currentQuest = currentQuestDetails?.Progress;
        QuestController.ECurrentQuestType? currentQuestType = currentQuestDetails?.Type;

        if (pathDataUpdater.WaitingForPluginUpdate)
        {
            using ImRaii.ColorDisposable _ = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Accent);
            ImGui.Text(_L("New version available!"));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (ImGui.IsItemClicked())
                commandManager.ProcessCommand("/xlplugins");
        }

        if (currentQuest != null)
            DrawCurrentQuest(currentQuest, currentQuestType, isMinimized);
        else
            DrawNoQuest(isMinimized);
        DrawSetAside();
        if (!isMinimized)
            DrawComingUp();
    }

    private void DrawComingUp()
    {
        lookAhead.Update();
        if (lookAhead.Gaps.Count == 0)
            return;

        using Genesis.Widgets.CardScope card = QstWidgets.Card();
        ImGui.TextUnformatted(_L("Coming up"));
        foreach (QuestLookAhead.Gap gap in lookAhead.Gaps)
        {
            Genesis.Widgets.TextWrapped(gap.Text, gap.Fixable ? QstTheme.TextMuted : QstTheme.Amber);
            if (gap.Fixable && ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Questionable tries to fix this right before that quest."));
        }
    }

    private unsafe void DrawDebugButtons(QuestController.QuestProgress? currentQuest)
    {
        if (!configuration.Advanced.Debug)
            return;

        if (QstWidgets.RailButton(FontAwesomeIcon.StepForward, _L("Step"), _L("Do the next step, then stop."),
                enabled: currentQuest != null && !questController.IsRunning && !questController.HasExternalOperation))
            questStarter.StartSingleStep("UI step");
        creationUtilsComponent.DrawPathEditorButton(questController.StartedQuest?.Quest.Id ?? questController.CurrentQuest?.Quest.Id, sameLine: true);

        ImGui.SameLine();
        bool inDuty = condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56];
        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Ban) && currentQuest != null)
        {
            if (inDuty)
                EventFramework.LeaveCurrentContent(forced: false);
            else
                GameMain.ExecuteCommand((int)GameCommand.AbandonQuest, (int)currentQuest.Quest.Id.Value);
        }
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(inDuty ? _L("Ask the game to leave this duty") : _L("Ask the game to abandon this quest"));
    }

    private static float StuckWidth() => ImGui.CalcTextSize(_L("Stuck?")).X + ImGui.GetStyle().FramePadding.X * 2f;

    private void DrawStuckButton(QuestController.QuestProgress? currentQuest)
    {
        string label = _L("Stuck?");
        float left = ImGui.GetCursorPosX() + Genesis.Widgets.Available - StuckWidth();
        if (quickAccessComponent.ShowsValidation)
        {
            ImGui.SameLine(left - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X);
            quickAccessComponent.DrawValidationButton();
        }

        ImGui.SameLine(left);
        if (ImGui.Button(label))
            ImGui.OpenPopup("##Stuck");

        using ImRaii.PopupDisposable popup = ImRaii.Popup("##Stuck");
        if (!popup)
            return;

        quickAccessComponent.DrawReportItem();
        if (currentQuest != null)
        {
            using ImRaii.MenuDisposable report = ImRaii.Menu(_L("Tell us how this quest went"));
            if (report)
                DrawReportChoices(currentQuest);
        }

        ImGui.Separator();
        quickAccessComponent.DrawRepairItems();
    }

    private void DrawMapBuild()
    {
        if (!commandManager.Commands.ContainsKey("/mtr") || mappingTheRealm.GetMeshBuild() is not var (groundReady, progress))
            return;

        string text = groundReady ? _L("Finishing the zone map in the background") : _L("Building the zone map");
        if (progress >= 0f)
            text += string.Create(CultureInfo.CurrentCulture, $" ({progress:P0})");
        Genesis.Widgets.TextWrapped(text, QstTheme.TextMuted);
        QstWidgets.ThinProgressBar(progress, QstTheme.Accent);
    }

    private void DrawReportChoices(QuestController.QuestProgress currentQuest)
    {
        foreach ((EProblemKind? kind, string label) in QuestReporter.Choices())
        {
            if (!ImGui.MenuItem(label))
                continue;

            chatGui.Print(questReporter.SendManual(currentQuest, kind, questController.RecentTasks)
                    ? _L("Thanks, your report was sent.")
                    : _L("This quest can't be reported: its path isn't from Questionable's published path data."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
        }
    }

    private void DrawCharacterRun()
    {
        if (stopPolicy.EndingStatus is { } ending)
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Times))
            {
                stopPolicy.CancelEnding();
                characterRun.Cancel();
            }

            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Cancel what is left after the run: travel, commands, logging out or the next character."));
            DrawStatusText(ending, QstTheme.Amber);
        }

        if (retainerPass.Status is { } pass)
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Times))
                retainerPass.Cancel();
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Don't log back in to this character or resume questing after AutoRetainer's pass. The pass itself keeps going."));
            DrawStatusText(pass, QstTheme.Accent);
        }

        if (characterRun.Status is not { } status)
            return;

        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Times))
            characterRun.Cancel();
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Cancel the character list. Questing on the current character keeps going."));
        DrawStatusText(status, QstTheme.Accent);
    }

    private static void DrawStatusText(string text, Vector4 color)
    {
        ImGui.SameLine();
        using ImRaii.TextWrapDisposable wrap = ImRaii.TextWrapPos(0);
        ImGui.TextColored(color, text);
    }

    private void DrawCurrentQuest(QuestController.QuestProgress currentQuest, QuestController.ECurrentQuestType? currentQuestType, bool isMinimized)
    {
        DrawQuestNames(currentQuest, currentQuestType, isMinimized);
        QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(currentQuest.Quest.Id);

        try
        {
            QuestStep? currentStep = currentQuest.FindSequence()?.FindStep(currentQuest.Step);
            DrawRunRow(currentQuest, currentStep, questWork);
            if (isMinimized)
                DrawStopIcons();
            else
            {
                DrawDebugButtons(currentQuest);
                questStepsComponent.Draw(currentQuest);
                ImGui.Spacing();
            }

            DrawStep(currentQuest, currentStep, isMinimized);
            if (!isMinimized)
            {
                DrawDebugInfo(currentQuest, questWork);
                DrawStopRows();
            }
        }
        catch (Exception e)
        {
            ImGui.TextColored(QstTheme.Danger, e.ToString());
            logger.LogError(e, "Could not handle active quest buttons");
        }

        DrawSimulationControls();
    }

    private void DrawStep(QuestController.QuestProgress currentQuest, QuestStep? currentStep, bool isMinimized)
    {
        bool needsPlayer = questController.IsWaitingOnPlayer;
        string comment = currentStep?.Comment ?? currentQuest.FindSequence()?.Comment ?? currentQuest.Quest.Root.Comment ?? string.Empty;
        (string state, bool busy) = StepState(currentStep);
        if (isMinimized && !needsPlayer)
        {
            Genesis.Widgets.TextWrapped(state, busy ? QstTheme.Accent : QstTheme.TextMuted);
            return;
        }

        using Genesis.Widgets.CardScope card = QstWidgets.Card(highlighted: needsPlayer);
        if (needsPlayer)
            ImGui.TextColored(QstTheme.Accent, _L("Questionable needs you here"));

        string journal = questStepsComponent.JournalText(currentQuest);
        if (journal.Length > 0 && !(needsPlayer && comment.Length > 0))
            ImGui.TextUnformatted(journal);
        if (!string.IsNullOrWhiteSpace(comment))
            DrawComment(comment, needsPlayer ? QstTheme.Text : QstTheme.TextMuted);

        if (needsPlayer)
        {
            ImGui.TextColored(QstTheme.TextMuted, currentStep?.InteractionType == EInteractionType.Instruction && questController.CanSkipStep()
                ? _L("Press Done when you've finished it.")
                : _L("Questionable goes on by itself once it's done."));
        }
        else
            ImGui.TextColored(busy ? QstTheme.Accent : QstTheme.TextMuted, busy ? _LF("Now: {0}", state) : state);

        reliquaryComponent.Draw(currentQuest, StopAll);
    }

    private static void DrawComment(string comment, Vector4 textColor)
    {
        const int maxInlineLines = 5;
        using ImRaii.ColorDisposable color = ImRaii.PushColor(ImGuiCol.Text, textColor);
        float width = Genesis.Widgets.Available;
        float height = ImGui.GetTextLineHeight() * maxInlineLines;
        if (ImGui.CalcTextSize(comment, hideTextAfterDoubleHash: false, width).Y <= height + 1f)
        {
            ImGui.TextUnformatted(comment);
            return;
        }

        using ImRaii.ChildDisposable child = ImRaii.Child("##questComment", new Vector2(width, height), border: false);
        if (!child)
            return;

        using ImRaii.TextWrapDisposable wrap = ImRaii.TextWrapPos(0);
        ImGui.TextUnformatted(comment);
    }

    private (string Text, bool Busy) StepState(QuestStep? step)
    {
        if (movementController.IsPathRunning && mappingTheRealm.WaitsForOthers())
            return (MappingTheRealmIpc.WaitingText, true);
        if (combatController.IsRunning)
            return (combatController.PlayerFights ? _L("Waiting for you to win the fight") : _L("In combat"), true);
        if (questController.CurrentTaskState is { Length: > 0 } taskState)
            return (taskState, true);
        if (!questController.IsRunning)
            return questController.DebugState is { Length: > 0 } idleState ? (idleState, false)
                : IsActive ? (_L("Busy"), true)
                : (_L("Not started yet"), false);
        if (movementController.IsPathRunning && step != null && questStepsComponent.Where(step) is { Length: > 0 } where)
            return (_LF("Walking to {0}", where), true);
        if (questController.DebugState is { Length: > 0 } debugState)
            return (debugState, true);
        return (step == null ? _L("Waiting for the game") : StepLabel(step.InteractionType), true);
    }

    private void DrawDebugInfo(QuestController.QuestProgress currentQuest, QuestProgressInfo? questWork)
    {
        if (!configuration.Advanced.Debug)
            return;

        using ImRaii.TextWrapDisposable wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + Genesis.Widgets.Available);
        DrawQuestWork(currentQuest, questWork);
        string stats = questController.ToStatString();
        if (!string.IsNullOrWhiteSpace(stats))
            ImGui.TextColored(QstTheme.TextMuted, stats);
    }

    private void DrawSetAside()
    {
        if (SetAsideQuests.All.Count == 0)
            return;

        if (!QstWidgets.Chip(_LF("{0} set aside", SetAsideQuests.All.Count), QstTheme.Amber))
            return;

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        IEnumerable<string> names = SetAsideQuests.All
            .Select(x => $"{(questRegistry.TryGetQuest(x.Key, out Quest? quest) ? quest.Info.Name : x.Key.ToString())}: {x.Value.WaitsFor}");
        QstWidgets.Tooltip(string.Join("\n", names) + "\n\n" +
                         _L("These wait on a duty AutoDuty won't run, or on something you have to get first. Click to bring them back."));
        if (ImGui.IsItemClicked())
            SetAsideQuests.Clear();
    }

    private void DrawNoQuest(bool isMinimized)
    {
        float marksAt = ImGui.GetCursorPosX() + Genesis.Widgets.Available - ImGui.CalcTextSize(SeIconChar.Hydaelyn.ToIconString()).X;
        Genesis.Widgets.Title(_L("Nothing to do"), Genesis.Theme.Colors.Accent.Heading);
        ImGui.SameLine();
        ImGui.SetCursorPosX(marksAt);
        DrawPriorityCrystal(sameLine: false);

        bool canStart = storyCatchUp.Enabled && questFunctions.LevelLockedMainScenario() != null;
        if (IsActive || canStart)
        {
            DrawNoQuestReason(Genesis.Widgets.Available);
            ImGui.Spacing();
            if (IsActive)
            {
                _lastActive = Environment.TickCount64;
                DrawStop();
            }
            else if (DrawStart())
                StartRun();
        }
        else
        {
            float buttons = StuckWidth() + (quickAccessComponent.ShowsValidation ? ImGui.GetFrameHeight() : 0f) + ImGui.GetStyle().ItemSpacing.X * 2f;
            ImGui.AlignTextToFramePadding();
            DrawNoQuestReason(Genesis.Widgets.Available - buttons);
        }

        DrawStuckButton(currentQuest: null);
        DrawMapBuild();
        if (isMinimized)
            return;

        DrawDebugButtons(currentQuest: null);
        DrawTrackedQuests(GetTrackedQuests());
        if (questRegistry.Loading.IsCompleted)
            ImGui.TextColored(questRegistry.Count < 500 ? QstTheme.Danger : QstTheme.TextMuted, _LF("{0} quests loaded", questRegistry.Count));
        else
            ImGui.TextColored(QstTheme.TextMuted, _L("Quest paths are still loading."));
        if (ImGui.IsItemClicked())
        {
            configuration.PathData.InstalledDataVersion = 0;
            pathDataUpdater.CheckForUpdatesManually();
        }

        if (ImGui.IsItemHovered())
        {
            QstWidgets.Tooltip(_L("Click to reload quest path data from server"));
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
    }

    private void DrawNoQuestReason(float width)
    {
        using ImRaii.TextWrapDisposable wrap = ImRaii.TextWrapPos(ImGui.GetCursorPosX() + width);
        if (!string.Equals(pathDataUpdater.Status, _L("Idle"), StringComparison.Ordinal) && (DateTime.Now - pathDataUpdater.StatusLastChanged).TotalSeconds < 30)
        {
            ImGui.TextColored(QstTheme.TextMuted, pathDataUpdater.Status);
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_LF("Data version {0}", configuration.PathData.InstalledDataVersion));
        }
        else if (questFunctions.LevelLockedMainScenario() is var (lockedMsq, _))
            ImGui.TextColored(QstTheme.Amber, _LF("Next story quest '{0}' needs level {1}", lockedMsq.Name, lockedMsq.Level));
        else
            ImGui.TextColored(QstTheme.TextMuted, _L("No supported quests"));
    }

    private void DrawTrackedQuests(ImmutableList<IQuestInfo> trackedQuests)
    {
        if (trackedQuests.Count == 0)
            return;

        const int maxRows = 10;
        if (!QstWidgets.SavedSection(_L("In your journal"), "TrackedQuests"))
            return;

        using ImRaii.StyleDisposable spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { Y = QstWidgets.ListRowGap });
        using ImRaii.ChildDisposable child = ImRaii.Child("##trackedQuests",
            new Vector2(Genesis.Widgets.Available, QstWidgets.ListHeight(Math.Min(trackedQuests.Count, maxRows))), border: false);
        if (!child)
            return;

        foreach (IQuestInfo info in trackedQuests)
            DrawTrackedQuest(info);
    }

    private unsafe void DrawTrackedQuest(IQuestInfo info)
    {
        (_, _, string status) = uiUtils.GetQuestStyle(info.QuestId);
        string[] reasons = status.Contains('\n', StringComparison.Ordinal) ? [] : questFunctions.IsQuestLocked(info.QuestId).reasons ?? [];
        string tooltip = $"{info.Name} ({info.QuestId})\n{string.Join("\n  ", [status, .. reasons])}";
        if (QstWidgets.ListRow($"Tracked{info.QuestId}", _LF("Lv {0}", info.Level), info.Name,
                status.Split('\n')[0].TrimEnd(':'), 50f * ImGuiHelpers.GlobalScale, tooltip: tooltip))
            AgentQuestJournal.Instance()->OpenForQuest(info.QuestId.Value, type: 1);
    }

    internal unsafe ImmutableList<IQuestInfo> GetTrackedQuests()
    {
        IEnumerable<IQuestInfo> quests = [];
        (QuestReference? nextMsq, string? reason) = questFunctions.GetMainScenarioQuestId();
        if (nextMsq.CurrentQuest is ElementId nextMsqId && nextMsqId.Value != 0)
            quests = quests.Append(questData.GetQuestInfo(nextMsqId));
        QuestManager* questManager = QuestManager.Instance();
        for (int i = questManager->TrackedQuests.Length - 1; i >= 0; --i)
            if (questManager->TrackedQuests[i].QuestType == 1 &&
                    questData.TryGetQuestInfo(
                        QuestId.FromRowId(questManager->NormalQuests[questManager->TrackedQuests[i].Index].QuestId), out var info) && !quests.Contains(info))
                quests = quests.Append(info);
        for (int i = questManager->NormalQuests.Length - 1; i >= 0; --i)
            if (questData.TryGetQuestInfo(QuestId.FromRowId(questManager->NormalQuests[i].QuestId), out var info) && !quests.Contains(info))
                quests = quests.Append(info);
        return quests.Where(x => !questFunctions.IsQuestHidden(x.QuestId)).ToImmutableList();
    }

    private void DrawQuestNames(QuestController.QuestProgress currentQuest,
        QuestController.ECurrentQuestType? currentQuestType, bool isMinimized)
    {
        if (currentQuestType == QuestController.ECurrentQuestType.Simulated)
        {
            Genesis.Widgets.TextWrapped(_L("Simulated quest: ") + ProgressText(currentQuest), QstTheme.Danger);
            return;
        }

        DrawQuestHead(currentQuest);
        if (isMinimized)
            ImGui.TextColored(QstTheme.TextMuted, QuestStepsComponent.Count(currentQuest));
        else
            DrawQuestMeta(currentQuest);

        if (questController.NextQuest is { } nextQuest && nextQuest.Quest.Id != currentQuest.Quest.Id)
            Genesis.Widgets.TextWrapped(_L("Next quest: ") + ProgressText(nextQuest), QstTheme.Amber);
        ImGui.Spacing();
    }

    private string ProgressText(QuestController.QuestProgress progress) =>
        configuration.Advanced.Debug
            ? _LF("{0} ({1}) / {2} / {3}", progress.Quest.Info.Name, progress.Quest.Id, progress.Sequence, progress.Step)
            : progress.Quest.Info.Name;

    private void DrawQuestHead(QuestController.QuestProgress currentQuest)
    {
        bool hasLevelCondition = configuration.Stop.Enabled && configuration.Stop.LevelToStopAfter;
        bool hasCompleteConditions = configuration.Stop.Enabled &&
                                          configuration.Stop.QuestsToStopAfter.Exists(x =>
                                              !questFunctions.IsQuestComplete(x) &&
                                              !questFunctions.IsQuestUnobtainable(x));
        bool hasAcceptConditions = configuration.Stop.Enabled &&
                                        configuration.Stop.QuestsToStopWhenAccepted.Exists(x =>
                                            !questFunctions.IsQuestAcceptedOrComplete(x) &&
                                            !questFunctions.IsQuestUnobtainable(x));
        bool preventQuestCompletion = configuration.Advanced.PreventQuestCompletion;

        bool showStopClock = hasLevelCondition || hasCompleteConditions || hasAcceptConditions || preventQuestCompletion;

        float spacing = ImGui.GetStyle().ItemSpacing.X;
        float marks = ImGui.CalcTextSize(SeIconChar.Hydaelyn.ToIconString()).X;
        if (showStopClock)
            marks += ImGui.CalcTextSize(SeIconChar.Clock.ToIconString()).X + spacing;
        float marksAt = ImGui.GetCursorPosX() + Genesis.Widgets.Available - marks;
        if (currentQuest.Quest.Source == Quest.ESource.UserDirectory)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
                ImGui.TextColored(QstTheme.Danger, FontAwesomeIcon.FilePen.ToIconString());
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(
                    _L("Loaded from your own Quests folder (pluginConfigs\\Questionable\\Quests), even if Questionable has a newer version."));
            ImGui.SameLine();
        }

        using (ImRaii.TextWrapPos(marksAt - spacing))
            Genesis.Widgets.Title(currentQuest.Quest.Info.Name, Genesis.Theme.Colors.Accent.Heading);

        ImGui.SameLine();
        ImGui.SetCursorPosX(marksAt);
        if (showStopClock)
            DrawStopClock(hasLevelCondition, hasCompleteConditions, hasAcceptConditions, preventQuestCompletion);
        DrawPriorityCrystal(sameLine: showStopClock);
    }

    private void DrawQuestMeta(QuestController.QuestProgress currentQuest)
    {
        Quest quest = currentQuest.Quest;
        ImGui.TextColored(QstTheme.TextMuted, _LF("Level {0}", quest.Info.Level));
        if (quest.Info.ClassJobs.Count == 1)
            DrawMeta($"{quest.Info.ClassJobs[0]}");

        if (QuestPatchMapper.GetPatch(quest.Id.Value) is { } patch)
        {
            if (DrawMeta(_LF("Patch {0}", patch),
                    tooltip: _LF("This quest was added to the game in Patch {0}.\nClick here to view the changelog from this patch.", patch), clickable: true))
                MoreInfoUtils.SearchConsoleGamesWiki($"Patch {patch}");
        }

        DrawQuestId(quest);
        ReportStatus status = questReporter.StatusFor(quest);
        if (status.State != EReportState.Unknown)
            DrawMeta(ReportUi.Label(status), status.State == EReportState.Problems ? ReportUi.Color(status) : null, ReportUi.Description(status));
        if (quest.Root.Disabled)
            DrawMeta(_L("Disabled"), QstTheme.Danger);

        Job acceptedJob = classJobUtils.LookupQuestStartJob(quest.Id);
        if (acceptedJob is not Job.ADV && DrawMeta($"{acceptedJob}", QstTheme.Accent, _L("Click to switch to this job."), clickable: true))
            classJobUtils.SwitchJob(acceptedJob);

        if (!configuration.Advanced.Debug)
            return;

        DrawMeta(questController.AutomationType.ToString());
        DrawMeta(_LF("Seq {0} · Step {1}/{2}", currentQuest.Sequence,
            currentQuest.Step != 255 ? currentQuest.Step + 1 : 255, currentQuest.FindSequence()?.Steps.Count ?? 0));
        if (currentQuest.FindStep()?.DataId is { } dataId)
            DrawMeta(dataId.ToString(CultureInfo.InvariantCulture));
    }

    private void DrawQuestId(Quest quest)
    {
        bool hasMap = commandManager.Commands.ContainsKey("/questinfo");
        bool hasGraph = commandManager.Commands.ContainsKey("/questgraph");
        string? tooltip = !hasMap ? null
            : hasGraph ? _LF("Left click: Show information about '{0}' in Quest Map plugin.\nRight click: Show its quest graph.", quest.Info.Name)
            : _LF("Show information about '{0}' in Quest Map plugin.", quest.Info.Name);
        if (DrawMeta($"#{quest.Id}", tooltip: tooltip, clickable: hasMap))
            commandManager.ProcessCommand($"/questinfo {quest.Id}");
        if (hasMap && hasGraph && ImGui.IsItemClicked(ImGuiMouseButton.Right))
            commandManager.ProcessCommand($"/questgraph {quest.Id}");
    }

    private static bool DrawMeta(string text, Vector4? color = null, string? tooltip = null, bool clickable = false)
    {
        const string separator = "·";
        float gap = ImGui.GetStyle().ItemSpacing.X;
        float end = ImGui.GetItemRectMax().X + ImGui.CalcTextSize(separator).X + ImGui.CalcTextSize(text).X + gap * 2f;
        if (end <= ImGui.GetCursorScreenPos().X + Genesis.Widgets.Available)
        {
            ImGui.SameLine();
            ImGui.TextColored(QstTheme.TextMuted, separator);
            ImGui.SameLine();
        }

        ImGui.TextColored(color ?? QstTheme.TextMuted, text);
        if (ImGui.IsItemHovered())
        {
            if (tooltip != null)
                QstWidgets.Tooltip(tooltip);
            if (clickable)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }

        return clickable && ImGui.IsItemClicked();
    }

    private void DrawStopClock(bool hasLevelCondition, bool hasCompleteConditions, bool hasAcceptConditions,
        bool preventQuestCompletion)
    {
        Vector4 iconColor = QstTheme.Special;

        if (hasLevelCondition)
        {
            unsafe
            {
                short currentLevel = PlayerState.Instance()->CurrentLevel;
                if (currentLevel > 0 && currentLevel >= configuration.Stop.TargetLevel)
                    iconColor = QstTheme.Success;
                else if (currentLevel > 0)
                    iconColor = QstTheme.Info;
            }
        }

        ImGui.TextColored(iconColor, SeIconChar.Clock.ToIconString());
        if (ImGui.IsItemHovered())
        {
            using ImRaii.TooltipDisposable tooltip = ImRaii.Tooltip();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35);
            List<string> stops = [], presets = [];
            if (hasLevelCondition)
            {
                unsafe
                {
                    int currentLevel = PlayerState.Instance()->CurrentLevel;
                    stops.Add(currentLevel > 0
                        ? _LF("You reach level {0} (now {1})", configuration.Stop.TargetLevel, currentLevel)
                        : _LF("You reach level {0}", configuration.Stop.TargetLevel));
                }
            }

            if (hasCompleteConditions)
            {
                foreach (ElementId questId in configuration.Stop.QuestsToStopAfter.Where(x => !questFunctions.IsQuestComplete(x) && !questFunctions.IsQuestUnobtainable(x)))
                    (configuration.Stop.GetPreset(questId) == null ? stops : presets).Add(_LF("You finish '{0}'", QuestName(questId)));
            }

            if (hasAcceptConditions)
            {
                stops.AddRange(configuration.Stop.QuestsToStopWhenAccepted
                    .Where(x => !questFunctions.IsQuestAcceptedOrComplete(x) && !questFunctions.IsQuestUnobtainable(x))
                    .Select(x => _LF("You accept '{0}'", QuestName(x))));
            }

            if (preventQuestCompletion)
                stops.Add(_L("A quest is ready to hand in, so you can do that yourself"));

            DrawBullets(_L("Questing stops when:"), stops);
            DrawBullets(_L("Continues with a quest preset when:"), presets);

            if (hasLevelCondition || hasCompleteConditions || hasAcceptConditions)
            {
                ImGui.Separator();
                using ImRaii.ColorDisposable muted = ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted);
                ImGui.TextUnformatted(_L("You can change this in Settings > Stopping."));
            }
        }
    }

    private string QuestName(ElementId questId) =>
        questRegistry.TryGetQuest(questId, out Quest? quest) ? quest.Info.Name : questId.ToString();

    private static void DrawBullets(string title, List<string> lines)
    {
        if (lines.Count == 0)
            return;

        ImGui.TextUnformatted(title);
        foreach (string line in lines)
        {
            ImGui.Bullet();
            ImGui.TextUnformatted(line);
        }
    }

    internal static string StepLabel(EInteractionType type) => type switch
    {
        EInteractionType.Interact => _L("Interact"),
        EInteractionType.WalkTo => _L("Walk"),
        EInteractionType.AttuneAethernetShard => _L("Attune aethernet shard"),
        EInteractionType.AttuneAetheryte => _L("Attune aetheryte"),
        EInteractionType.RegisterFreeOrFavoredAetheryte => _L("Favored destination"),
        EInteractionType.AttuneAetherCurrent => _L("Aether current"),
        EInteractionType.Combat => _L("Fight"),
        EInteractionType.UseItem => _L("Use item"),
        EInteractionType.EquipItem => _L("Equip item"),
        EInteractionType.UnequipItem => _L("Unequip item"),
        EInteractionType.PurchaseItem => _L("Buy item"),
        EInteractionType.EquipRecommended => _L("Equip gear"),
        EInteractionType.Say => _L("Say"),
        EInteractionType.Emote => _L("Emote"),
        EInteractionType.Action => _L("Use action"),
        EInteractionType.StatusOff => _L("Remove status"),
        EInteractionType.WaitForObjectAtPosition or EInteractionType.WaitForNpcAtPosition => _L("Wait for NPC"),
        EInteractionType.WaitForManualProgress or EInteractionType.Instruction => _L("Your turn"),
        EInteractionType.Duty => _L("Duty"),
        EInteractionType.SinglePlayerDuty => _L("Quest battle"),
        EInteractionType.Jump => _L("Jump"),
        EInteractionType.Craft => _L("Craft"),
        EInteractionType.Gather => _L("Gather"),
        EInteractionType.Snipe => _L("Snipe"),
        EInteractionType.CreateGearset or EInteractionType.UpdateGearset => _L("Gear set"),
        EInteractionType.SwitchClass => _L("Switch job"),
        EInteractionType.UnlockTaxiStand => _L("Chocobo porter"),
        EInteractionType.AcceptQuest => _L("Accept"),
        EInteractionType.CompleteQuest => _L("Turn in"),
        EInteractionType.Fish => _L("Fish"),
        EInteractionType.CleanUpOtherQuests => _L("Clean up"),
        _ => Regex.Replace(type.ToString(), "(?<=[a-z])(?=[A-Z])", " "),
    };

    private void DrawQuestWork(QuestController.QuestProgress currentQuest, QuestProgressInfo? questWork)
    {
        if (questWork != null)
        {
            ImGui.TextColored(QstTheme.TextMuted, $"{questWork}");

            if (ImGui.IsItemClicked())
            {
                string progressText = MultipleWhitespaceRegex.Replace(questWork.ToString(), " ");
                ImGui.SetClipboardText(progressText);
                chatGui.Print(_LF("Copied '{0}' to clipboard", progressText));
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                QstWidgets.Tooltip(questWork.Tooltip);
            }

            if (currentQuest.Quest.Info.AlliedSociety != EAlliedSociety.None)
                ImGui.TextColored(QstTheme.TextMuted, $"{questWork.ClassJob} {UiUtils.SocietyName(currentQuest.Quest.Info.AlliedSociety)}");
        }
        else if (currentQuest.Quest.Id is QuestId)
        {
            ImGui.TextColored(QstTheme.TextMuted, currentQuest.Quest.Id == questController.NextQuest?.Quest.Id
                ? _L("(Next quest in story line not accepted)")
                : _L("(Not accepted)"));
        }
    }

    private void DrawOperations()
    {
        foreach (IOperationProvider provider in operations.Providers)
        {
            if (provider.GetStatusView() is not { } view)
                continue;

            using (ImRaii.TextWrapPos(0))
                ImGui.TextUnformatted(view.Status);

            if (view.Recovery is not { } recovery)
                continue;

            if (recovery.Detail != null)
            {
                using (ImRaii.TextWrapPos(0))
                    ImGui.TextUnformatted(recovery.Detail);
            }

            if (DrawRecoveryButton(recovery.ConfirmLabel, recovery.CanConfirm))
                questController.TryConfirmIdle(provider);

            using (ImRaii.TextWrapPos(0))
            {
                foreach (string instruction in recovery.Instructions)
                    ImGui.TextUnformatted(instruction);
            }
        }
    }

    private bool DrawRecoveryButton(string label, bool canConfirm)
    {
        using (ImRaii.Disabled(!canConfirm || questController.IsRunning ||
                              questController.AutomationType != QuestController.EAutomationType.Manual))
            return ImGui.Button(label);
    }

    private void DrawRunRow(QuestController.QuestProgress currentQuest, QuestStep? currentStep, QuestProgressInfo? questProgressInfo)
    {
        if (IsActive)
        {
            _lastActive = Environment.TickCount64;
            DrawStop();
        }
        else
        {
            if (DrawStart())
                StartRun(currentQuest, questProgressInfo);
            if (!questStarter.ResumesSingle && characterRun.StartsList && ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("On the character list: when this run ends, Questionable switches to the next ticked character."));
        }

        if (questController.CanSkipStep())
        {
            bool done = currentStep is { InteractionType: EInteractionType.Instruction } && questController.IsWaitingOnPlayer;
            ImGui.SameLine();
            if (done ? Genesis.Widgets.PrimaryButton(_L("Done")) : ImGui.Button(_L("Skip step")))
                questController.SkipStep();
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Skip the current step of the quest path."));
        }

        DrawStuckButton(currentQuest);
        DrawMapBuild();
    }

    // The button swaps in place, so a late or double click on Stop would start the next run.
    private bool DrawStart()
    {
        using (ImRaii.Disabled(Environment.TickCount64 - _lastActive < 500))
            return Genesis.Widgets.PrimaryButton(_L("Start"));
    }

    private void DrawStop()
    {
        if (Genesis.Widgets.DangerButton(_L("Stop")))
            StopAll();
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Stop all actions now."));
    }

    private void StartRun(QuestController.QuestProgress currentQuest, QuestProgressInfo? questProgressInfo)
    {
        if (questProgressInfo == null)
            questController.SetNextQuest(currentQuest.Quest);

        StartRun();
    }

    private void StartRun()
    {
        if (questStarter.TryResume("UI start"))
            return;

        if (characterRun.StartsList)
            characterRun.Start();
        else
            questStarter.Start("UI start");
    }

    private void StopAll()
    {
        if (!questController.HasExternalOperation)
            movementController.Stop();
        questController.StopFromUi("UI stop");
        gatheringController.Stop();
        characterRun.Cancel();
        retainerPass.Cancel();
        stopPolicy.CancelEnding();
    }

    private readonly record struct StopOption(FontAwesomeIcon Icon, string Label, string Arm, string Cancel, bool On, Action<bool> Set);

    private StopOption[] StopOptions() =>
    [
        new(FontAwesomeIcon.FlagCheckered, _L("After this quest"),
            _L("Stop after the current quest completes."), _L("Cancel scheduled stop after current quest."),
            questController.StopAfterCurrentQuest, x => questController.StopAfterCurrentQuest = x),
        new(FontAwesomeIcon.Exclamation, _L("After accepting the next quest"),
            _L("Stop after accepting the next quest."), _L("Cancel scheduled stop after accepting the next quest."),
            questController.StopAfterNextAccept, x => questController.StopAfterNextAccept = x),
        new(FontAwesomeIcon.Gem, _L("Before going to another zone"),
            _L("Stop before the next trip to another zone."), _L("Cancel the stop before the next zone trip."),
            questController.StopBeforeTeleport, x => questController.StopBeforeTeleport = x),
        new(FontAwesomeIcon.MapMarkerAlt, _L("After the next aetheryte"),
            _L("Stop after attuning to the next aetheryte."), _L("Cancel scheduled stop after attuning."),
            questController.StopAfterAttune, x => questController.StopAfterAttune = x),
    ];

    private void DrawStopIcons()
    {
        StopOption[] stops = StopOptions();
        using (ImRaii.Disabled(!questController.IsRunning))
        using (QstWidgets.SegmentGroup(stops.Any(x => x.On), stops.Length + 1))
        {
            foreach (StopOption stop in stops)
            {
                using ImRaii.IdDisposable id = ImRaii.PushId(stop.Label);
                if (QstWidgets.SegmentToggle(stop.Icon, stop.On, stop.Cancel, stop.Arm))
                    stop.Set(!stop.On);
                ImGui.SameLine();
            }

            string tooltip = _LF("When this run ends: {0}. Click to change it for this run only.",
                QuestStopPolicy.GetName(questController.EndActionOnce ?? configuration.Stop.EndAction));
            if (QstWidgets.SegmentToggle(FontAwesomeIcon.PowerOff, questController.EndActionOnce != null, tooltip, tooltip))
                ImGui.OpenPopup("##EndAction");
        }

        using ImRaii.PopupDisposable popup = ImRaii.Popup("##EndAction");
        if (popup)
            DrawEndActions();
    }

    private void DrawStopRows()
    {
        StopOption[] stops = StopOptions();
        string[] on = [.. stops.Where(x => x.On).Select(x => x.Label)];
        int chosen = on.Length + (questController.EndActionOnce != null ? 1 : 0);
        if (!QstWidgets.SavedSection(_L("When to stop"), "Stopping", chosen > 0 ? chosen : null, defaultOpen: false))
            return;

        using ImRaii.DisabledDisposable disabled = ImRaii.Disabled(!questController.IsRunning);
        Genesis.Widgets.ComboRow(_L("Stop early"), on.Length switch { 0 => _L("No"), 1 => on[0], _ => _LF("{0} chosen", on.Length) }, () =>
        {
            foreach (StopOption stop in stops)
            {
                bool value = stop.On;
                if (Genesis.Widgets.Check(stop.Label, ref value))
                    stop.Set(value);
            }
        });

        Configuration.EEndAction endAction = questController.EndActionOnce ?? configuration.Stop.EndAction;
        Genesis.Widgets.ComboRow(_L("When it ends"), QuestStopPolicy.GetName(endAction), DrawEndActions,
            _L("Only for this run. The Stopping page in settings has the one for every run."));
    }

    private void DrawEndActions()
    {
        if (ImGui.Selectable(_LF("Stopping page setting ({0})", QuestStopPolicy.GetName(configuration.Stop.EndAction)), questController.EndActionOnce == null))
            questController.EndActionOnce = null;

        foreach (Configuration.EEndAction action in Enum.GetValues<Configuration.EEndAction>())
        {
            if (ImGui.Selectable(QuestStopPolicy.GetName(action), questController.EndActionOnce == action))
                questController.EndActionOnce = action;
        }
    }

    private void DrawSimulationControls()
    {
        if (questController.SimulatedQuest == null)
            return;

        QuestController.QuestProgress? simulatedQuest = questController.SimulatedQuest;

        ImGui.Separator();
        ImGui.TextColored(QstTheme.Danger, _L("Quest sim active (experimental)"));
        ImGui.Text(_LF("Sequence: {0}", simulatedQuest.Sequence));

        using (ImRaii.Disabled(questController.HasExternalOperation || simulatedQuest.Sequence == 0))
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Minus))
            {
                byte oldSequence = simulatedQuest.Sequence;
                byte newSequence = simulatedQuest.Quest.Root.QuestSequence
                    .Select(x => x.Sequence)
                    .LastOrDefault(x => x < oldSequence, byte.MinValue);

                questController.MoveSimulation(newSequence, 0);
            }
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(questController.HasExternalOperation || simulatedQuest.Sequence >= 255))
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Plus))
            {
                byte oldSequence = simulatedQuest.Sequence;
                byte newSequence = simulatedQuest.Quest.Root.QuestSequence
                    .Select(x => x.Sequence)
                    .FirstOrDefault(x => x > oldSequence, byte.MaxValue);

                questController.MoveSimulation(newSequence, 0);
            }
        }

        QuestSequence? simulatedSequence = simulatedQuest.FindSequence();
        if (simulatedSequence != null)
        {
            using ImRaii.IdDisposable _ = ImRaii.PushId("SimulatedStep");

            ImGui.Text(_LF("Step: {0} / {1}", simulatedQuest.Step, simulatedSequence.Steps.Count - 1));

            using (ImRaii.Disabled(questController.HasExternalOperation || simulatedQuest.Step == 0))
            {
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Minus))
                    questController.MoveSimulation(simulatedQuest.Sequence,
                        Math.Min(simulatedQuest.Step - 1, simulatedSequence.Steps.Count - 1));
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(questController.HasExternalOperation || !questController.CanSkipStep()))
            {
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Plus))
                    questController.SkipStep();
            }

            if (ImGui.Button(_L("Clear sim")))
                questStarter.ClearSimulation();
        }
    }

    public void DrawTitleBarPill(string windowTitle)
    {
        string text;
        Vector4 color;

        if (operations.GetTitleBarPill() is { } pill)
            (text, color) = (pill.Text, pill.Warning ? QstTheme.Amber : QstTheme.Accent);
        else if (combatController.IsRunning)
            (text, color) = (_L("Combat"), QstTheme.Accent);
        else if (questController.IsRunning
                 && (questController.StopAfterCurrentQuest
                     || questController.StopAfterNextAccept
                     || questController.StopBeforeTeleport
                     || questController.StopAfterAttune))
            (text, color) = (_L("Stopping"), QstTheme.Amber);
        else if (questController.IsRunning)
            (text, color) = (_L("Running"), QstTheme.Success);
        else if (IsActive)
            (text, color) = (_L("Busy"), QstTheme.Accent);
        else
            (text, color) = (_L("Idle"), QstTheme.TextMuted);

        QstWidgets.TitleBarPill(text, color, windowTitle, alignCenter: configuration.General.TitleBarPillCenter);
    }

    private void DrawPriorityCrystal(bool sameLine = true)
    {
        if (sameLine)
            ImGui.SameLine();
        List<ElementId> started = questFunctions.StartedPriorityQuests;
        ImGui.TextColored(PriorityQuests.Count > 0 || started.Count > 0 ? QstTheme.Amber : QstTheme.Text, SeIconChar.Hydaelyn.ToIconString());
        if (ImGui.IsItemHovered())
        {
            List<PriorityQuestInfo> quests = [.. PriorityQuests.Where(x => !SetAsideQuests.Contains(x.QuestId, questFunctions.GetQuestSequence(x.QuestId)))];
            List<ElementId> classQuests = questFunctions.GetPriorityQuests(onlyClassAndRoleQuests: true);
            using ImRaii.TooltipDisposable tooltip = ImRaii.Tooltip();
            using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35);
            ImGui.TextUnformatted(_L("During the story, Questionable also does your class quests and other useful quests by itself. You don't have to do anything."));
            ImGui.Separator();
            if (quests.Count == 0 && started.Count == 0)
                ImGui.TextUnformatted(_L("None are ready right now."));

            DrawPriorityQuests(_L("Already started:"), started.Select(x => new PriorityQuestInfo(x)), x => StartedQuestTime(x.QuestId, classQuests.Contains(x.QuestId)), QstTheme.TextMuted);
            DrawPriorityQuests(_L("Up next:"), quests.Where(x => x.IsAvailable), x => PriorityQuestTime(x.QuestId, classQuests.Contains(x.QuestId)), QstTheme.TextMuted);
            DrawPriorityQuests(_L("Can't start yet:"), quests.Where(x => !x.IsAvailable), x => x.UnavailableReason, QstTheme.Amber);

            ImGui.Separator();
            using ImRaii.ColorDisposable muted = ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted);
            ImGui.TextUnformatted(_L("You can change this in Settings > Questing."));
        }
    }

    private void DrawPriorityQuests(string title, IEnumerable<PriorityQuestInfo> quests, Func<PriorityQuestInfo, string?> detail, Vector4 detailColor)
    {
        bool first = true;
        foreach (PriorityQuestInfo info in quests)
        {
            if (!questRegistry.TryGetQuest(info.QuestId, out Quest? quest))
                continue;
            if (first)
                ImGui.TextUnformatted(title);
            first = false;

            ImGui.Bullet();
            ImGui.TextUnformatted($"{quest.Info.Name} {SeIconChar.LevelEn.ToIconString()}{quest.Info.Level}");
            using (ImRaii.PushIndent())
            using (ImRaii.PushColor(ImGuiCol.Text, detailColor))
                ImGui.TextUnformatted(detail(info) ?? string.Empty);
        }
    }

    private string StartedQuestTime(ElementId questId, bool classQuest)
    {
        if (IsCurrent(questId))
            return _L("This is the current quest");
        return classQuest && questFunctions.CanContinue(questId)
            ? _L("Continues before the next story quest")
            : _L("Continues when it's at the top of your duty list");
    }

    private string PriorityQuestTime(ElementId questId, bool classQuest)
    {
        if (IsCurrent(questId))
            return _L("This is the current quest");
        return classQuest
            ? _L("The next time the story moves to another zone, or before the next story quest")
            : _L("The next time the story moves to another zone");
    }

    private bool IsCurrent(ElementId questId) => (questController.StartedQuest ?? questController.CurrentQuest)?.Quest.Id == questId;
}
