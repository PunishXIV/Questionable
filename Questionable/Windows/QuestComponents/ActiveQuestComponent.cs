using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Dalamud.Interface.Utility;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;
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
    GameIcons gameIcons,
    QuestReporter questReporter,
    ILogger<ActiveQuestComponent> logger)
{
    [GeneratedRegex(@"\s\s+", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000, "en-US")]
    private static partial Regex MultipleWhitespaceRegex { get; }
    private List<PriorityQuestInfo> PriorityQuests => questFunctions.NextPriorityQuests;
    private bool anyAvailable;
    private bool anyUnavailable;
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

        anyAvailable = false;
        anyUnavailable = false;
        foreach (var p in PriorityQuests)
        {
            if (p.IsAvailable) anyAvailable = true;
            else anyUnavailable = true;
            if (anyAvailable && anyUnavailable) break;
        }

        if (pathDataUpdater.WaitingForPluginUpdate)
        {
            using ImRaii.ColorDisposable _ = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Accent);
            ImGui.Text(_L("New version available!"));
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (ImGui.IsItemClicked())
                commandManager.ProcessCommand("/xlplugins");
        }

        using Genesis.Widgets.CardScope card = QstWidgets.Card();
        if (currentQuest != null)
            DrawCurrentQuest(currentQuest, currentQuestType, isMinimized);
        else
            DrawNoQuest(isMinimized);
        DrawSetAside();
    }

    private unsafe void DrawDebugButtons(QuestController.QuestProgress? currentQuest)
    {
        if (!configuration.Advanced.Debug)
            return;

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

    private void DrawReportButton(QuestController.QuestProgress currentQuest)
    {
        ImGui.SameLine();
        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.CommentDots))
            ImGui.OpenPopup("##QuestReport");
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Report how this quest's path went"));
        DrawReportPopup(currentQuest);
    }

    private void DrawReportPopup(QuestController.QuestProgress currentQuest)
    {
        using ImRaii.PopupDisposable popup = ImRaii.Popup("##QuestReport");
        if (!popup)
            return;

        ImGui.TextColored(QstTheme.TextMuted, _L("How did this quest's path go?"));
        ImGui.Separator();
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

    private void DrawCommunityChip(Quest quest)
    {
        ReportStatus status = questReporter.StatusFor(quest);
        if (status.State == EReportState.Unknown)
            return;

        if (NextChip(ReportUi.Label(status), ReportUi.Color(status)))
            QstWidgets.Tooltip(ReportUi.Description(status));
    }

    private static bool NextChip(string text, Vector4 color)
    {
        QstWidgets.SameLineIfFits(Genesis.Widgets.ChipWidth(text));
        return QstWidgets.Chip(text, color);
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
        DrawQuestNames(currentQuest, currentQuestType);
        QuestProgressInfo? questWork = DrawQuestWork(currentQuest, isMinimized);

        if (combatController.IsRunning)
            ImGui.TextColored(QstTheme.Accent, _L("In combat"));
        else if (questController.CurrentTaskState is { } currentTaskState)
        {
            ImGui.TextColored(QstTheme.Accent, currentTaskState);
        }
        else if (questController.DebugState is { Length: > 0 } debugState)
            ImGui.TextColored(QstTheme.TextMuted, debugState);

        try
        {
            QuestSequence? currentSequence = currentQuest.FindSequence();
            QuestStep? currentStep = currentSequence?.FindStep(currentQuest.Step);
            string comment = currentStep?.Comment ??
                             currentSequence?.Comment ??
                             currentQuest.Quest.Root.Comment ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(comment))
            {
                bool manualStep = currentStep is
                {
                    InteractionType:
                    EInteractionType.Instruction or
                    EInteractionType.WaitForManualProgress or
                    EInteractionType.Snipe
                };
                using ImRaii.ColorDisposable color =
                    ImRaii.PushColor(ImGuiCol.Text, manualStep ? QstTheme.Accent : QstTheme.TextMuted);

                const int maxInlineLines = 5;
                float wrapWidth = Genesis.Widgets.Available;
                float lineHeight = ImGui.GetTextLineHeight();
                Vector2 textSize = ImGui.CalcTextSize(comment, hideTextAfterDoubleHash: false, wrapWidth);
                int lineCount = Math.Max(1, (int)MathF.Round(textSize.Y / lineHeight, MidpointRounding.ToEven));

                if (lineCount > maxInlineLines)
                {
                    float childHeight = ImGui.GetTextLineHeightWithSpacing() * maxInlineLines;
                    using ImRaii.ChildDisposable child =
                        ImRaii.Child("##questComment", new Vector2(wrapWidth, childHeight), border: true);
                    if (child)
                    {
                        using ImRaii.TextWrapDisposable wrap = ImRaii.TextWrapPos(0);
                        ImGui.TextUnformatted(comment);
                    }
                }
                else
                    ImGui.TextUnformatted(comment);
            }

            if (!isMinimized && configuration.Advanced.Debug)
            {
                string stats = questController.ToStatString();
                float lineHeight = ImGui.GetTextLineHeightWithSpacing();
                if (!string.IsNullOrWhiteSpace(stats))
                {
                    using ImRaii.DisabledDisposable _ = ImRaii.Disabled();
                    ImGui.TextUnformatted(stats);
                }
            }

            DrawQuestButtons(currentQuest, currentStep, questWork, isMinimized);
        }
        catch (Exception e)
        {
            ImGui.TextColored(QstTheme.Danger, e.ToString());
            logger.LogError(e, "Could not handle active quest buttons");
        }

        DrawSimulationControls();
    }

    private void DrawSetAside()
    {
        if (SetAsideQuests.All.Count == 0)
            return;

        if (!QstWidgets.Chip(_LF("{0} set aside", SetAsideQuests.All.Count), QstTheme.Amber))
            return;

        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        IEnumerable<string> names = SetAsideQuests.All.Keys
            .Select(x => questRegistry.TryGetQuest(x, out Quest? quest) ? quest.Info.Name : x.ToString());
        QstWidgets.Tooltip(string.Join("\n", names) + "\n\n" +
                         _L("These wait on a dungeon, trial or raid AutoDuty won't run. Run it yourself, or click to bring them back."));
        if (ImGui.IsItemClicked())
            SetAsideQuests.Clear();
    }

    private void DrawNoQuest(bool isMinimized)
    {
        if (pathDataUpdater.Status != _L("Idle") && (DateTime.Now - pathDataUpdater.StatusLastChanged).TotalSeconds < 30)
        {
            ImGui.Text(pathDataUpdater.Status);
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_LF("Data version {0}", configuration.PathData.InstalledDataVersion));
        }
        else if (questFunctions.LevelLockedMainScenario() is var (lockedMsq, _))
            ImGui.TextColored(QstTheme.Amber, _LF("Next story quest '{0}' needs level {1}", lockedMsq.Name, lockedMsq.Level));
        else
            ImGui.Text(_L("No supported quests"));
        DrawPriorityCrystal();
        if (!isMinimized)
        {
            var color = QstTheme.TextMuted;
            if (questRegistry.Count < 500)
                color = QstTheme.Danger;
            ImGui.TextColored(color, _LF("{0} quests loaded", questRegistry.Count));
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

            const int maxRows = 10;
            var trackedQuests = GetTrackedQuests();
            if (trackedQuests.Count > maxRows)
            {
                float rowHeight = ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
                using ImRaii.ChildDisposable child = ImRaii.Child("##trackedQuests",
                    new Vector2(Genesis.Widgets.Available, rowHeight * maxRows), border: true);
                if (child)
                    DrawTrackedQuests(trackedQuests);
            }
            else
                DrawTrackedQuests(trackedQuests);
        }

        if (IsActive)
            _lastActive = Environment.TickCount64;
        else if (storyCatchUp.Enabled && questFunctions.LevelLockedMainScenario() != null)
        {
            string label = _L("Start");
            float width = Math.Max(110f * ImGuiHelpers.GlobalScale, ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Play, label));
            using (ImRaii.Disabled(Environment.TickCount64 - _lastActive < 500))
            {
                if (QstWidgets.BigButton(FontAwesomeIcon.Play, label, width))
                    StartRun();
            }

            ImGui.SameLine();
        }

        if (QstWidgets.RailButton(FontAwesomeIcon.Stop, _L("Stop"), _L("Stop all actions now.")))
        {
            if (!questController.HasExternalOperation)
                movementController.Stop();
            questController.Stop(_L("Manual (no active quest)"));
            gatheringController.Stop();
        }

        ImGui.SameLine();
        quickAccessComponent.DrawTroubleshootingButton(showLabel: true);
        DrawDebugButtons(currentQuest: null);

        if (isMinimized)
            DrawMinimizedTools(withReload: false);
    }

    private unsafe void DrawTrackedQuests(ImmutableList<IQuestInfo> trackedQuests)
    {
        foreach (IQuestInfo info in trackedQuests)
        {
            if (!questFunctions.prereqCache.ContainsKey(info.QuestId.Value))
                questFunctions.PopulatePrereqCache(info.QuestId.Value, info);
            (bool isLocked, string[]? reasons) = questFunctions.IsQuestLocked(info.QuestId);
            QuestManager* questManager = QuestManager.Instance();
            (var questColor, var icon, string status) = uiUtils.GetQuestStyle(info.QuestId);
            bool acceptedButHidden = questFunctions.IsQuestAccepted(info.QuestId) && questManager->GetQuestById(info.QuestId.Value)->IsHidden;
            if (uiUtils.ChecklistItem(
                $"{info.Name} ({info.QuestId})",
                questColor,
                icon,
                iconOverride: QuestJournalUtils.GetIconOverride((QuestInfo)info, icon),
                onClick: () =>
                {
                    AgentQuestJournal.Instance()->OpenForQuest(info.QuestId.Value, type: 1);
                }))
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (reasons != null && reasons.Length > 0)
                    QstWidgets.Tooltip(status + "\n  " + string.Join("\n  ", reasons));
                else if (acceptedButHidden)
                    QstWidgets.Tooltip(_L("This quest is accepted, but is hidden in your Journal."));
                else
                    QstWidgets.Tooltip(status);
            }
        }
    }

    private void DrawMinimizedTools(bool withReload)
    {
        quickAccessComponent.DrawPriorityQuestsButton();
        ImGui.SameLine();
        quickAccessComponent.DrawJournalProgressButton();
        ImGui.SameLine();
        quickAccessComponent.DrawRedeemButton();
        ImGui.SameLine();
        quickAccessComponent.DrawDeliveriesButton();
        ImGui.SameLine();
        quickAccessComponent.DrawDailiesButton();
        if (!withReload)
            return;

        ImGui.SameLine();
        quickAccessComponent.DrawReloadDataButton();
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
                        QuestId.FromRowId(questManager->NormalQuests[questManager->TrackedQuests[i].Index].QuestId), out var info))
                quests = quests.Append(info);
        for (int i = questManager->NormalQuests.Length - 1; i >= 0; --i)
            if (questData.TryGetQuestInfo(QuestId.FromRowId(questManager->NormalQuests[i].QuestId), out var info) && !quests.Contains(info))
                quests = quests.Append(info);
        return quests.ToImmutableList();
    }

    private void DrawQuestNames(QuestController.QuestProgress currentQuest,
        QuestController.ECurrentQuestType? currentQuestType)
    {
        if (currentQuestType == QuestController.ECurrentQuestType.Simulated)
        {
            using ImRaii.ColorDisposable _ = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Danger);
            ImGui.TextUnformatted(_L("Simulated quest: ") +
                _LF("{0} ({1}) / {2} / {3}",
                    currentQuest.Quest.Info.Name,
                    currentQuest.Quest.Id,
                    currentQuest.Sequence,
                    currentQuest.Step));
            DrawPriorityCrystal();
        }
        else
        {
            QuestController.QuestProgress? startedQuest = questController.StartedQuest;
            if (startedQuest != null)
                DrawStartedQuest(currentQuest, startedQuest);

            QuestController.QuestProgress? nextQuest = questController.NextQuest;
            if (nextQuest != null)
            {
                using ImRaii.ColorDisposable _ = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Amber);
                ImGui.TextUnformatted(
                    _L("Next quest: ") +
                    _LF("{0} ({1}) / {2} / {3}",
                        nextQuest.Quest.Info.Name,
                        nextQuest.Quest.Id,
                        nextQuest.Sequence,
                        nextQuest.Step));
            }
        }
    }

    private void DrawStartedQuest(QuestController.QuestProgress currentQuest, QuestController.QuestProgress startedQuest)
    {
        QuestSequence? metaSequence = currentQuest.FindSequence();
        uint? iconOverride = currentQuest.Quest.Info is QuestInfo startedInfo
            ? QuestJournalUtils.GetIconOverride(startedInfo, FontAwesomeIcon.PersonWalkingArrowRight)
            : null;

        bool hasLevelCondition = configuration.Stop.Enabled && configuration.Stop.LevelToStopAfter;
        bool hasCompleteConditions = configuration.Stop.Enabled &&
                                          configuration.Stop.QuestsToStopAfter.Any(x =>
                                              !questFunctions.IsQuestComplete(x) &&
                                              !questFunctions.IsQuestUnobtainable(x));
        bool hasAcceptConditions = configuration.Stop.Enabled &&
                                        configuration.Stop.QuestsToStopWhenAccepted.Any(x =>
                                            !questFunctions.IsQuestAcceptedOrComplete(x) &&
                                            !questFunctions.IsQuestUnobtainable(x));
        bool preventQuestCompletion = configuration.Advanced.PreventQuestCompletion;

        bool showStopClock = hasLevelCondition || hasCompleteConditions || hasAcceptConditions || preventQuestCompletion;

        float spacing = ImGui.GetStyle().ItemSpacing.X;
        float marks = ImGui.CalcTextSize(SeIconChar.Hydaelyn.ToIconString()).X;
        if (showStopClock)
            marks += ImGui.CalcTextSize(SeIconChar.Clock.ToIconString()).X + spacing;
        float marksAt = ImGui.GetCursorPosX() + Genesis.Widgets.Available - marks;
        using (ImRaii.TextWrapPos(marksAt - spacing))
            DrawQuestTitle(currentQuest, startedQuest, iconOverride);

        ImGui.SameLine();
        ImGui.SetCursorPosX(marksAt);
        if (showStopClock)
            DrawStopClock(hasLevelCondition, hasCompleteConditions, hasAcceptConditions, preventQuestCompletion);
        DrawPriorityCrystal(sameLine: showStopClock);

        DrawStepChips(metaSequence, currentQuest.Step);
        DrawCommunityChip(currentQuest.Quest);
        if (startedQuest.Quest.Root.Disabled)
            NextChip(_L("Disabled"), QstTheme.Danger);
        if (configuration.Advanced.Debug)
            NextChip(questController.AutomationType.ToString(), QstTheme.Accent);
        DrawStartedJobChip(currentQuest);
        DrawPatchChip(currentQuest);

        QstWidgets.ThinProgressBar(CalculateQuestProgress(currentQuest),
            questController.IsRunning ? QstTheme.Success : QstTheme.Amber);

        using (ImRaii.Disabled())
        {
            ImGui.TextUnformatted(_LF("Seq {0} · Step {1}/{2}",
                currentQuest.Sequence,
                currentQuest.Step != 255 ? currentQuest.Step + 1 : 255,
                metaSequence?.Steps.Count ?? 0));
        }
    }

    private void DrawQuestTitle(QuestController.QuestProgress currentQuest, QuestController.QuestProgress startedQuest,
        uint? iconOverride)
    {
        if (startedQuest.Quest.Source == Quest.ESource.UserDirectory)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                ImGui.TextColored(QstTheme.Danger, FontAwesomeIcon.FilePen.ToIconString());
            }

            ImGui.SameLine(0);

            if (ImGui.IsItemHovered())
            {
                QstWidgets.Tooltip(
                    _L("Loaded from your own Quests folder (pluginConfigs\\Questionable\\Quests), even if Questionable has a newer version."));
            }
        }

        if (iconOverride is { } iconId && gameIcons.DrawInline(iconId))
            ImGui.TextUnformatted(currentQuest.Quest.Info.Name);
        else
            ImGui.TextUnformatted(_L("Quest: ") + currentQuest.Quest.Info.Name);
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

    private static void DrawPatchChip(QuestController.QuestProgress currentQuest)
    {
        var patch = QuestPatchMapper.GetPatch(currentQuest.Quest.Id.Value);
        Job? classQuestJob = currentQuest.Quest.Info.ClassJobs.Count == 1 ? currentQuest.Quest.Info.ClassJobs[0] : null;
        var parts = new List<string> { $"#{currentQuest.Quest.Id}" };

        if (classQuestJob != null)
            parts.Add($"{classQuestJob}");
        if (patch != null)
            parts.Add(patch);
        parts.Add(SeIconChar.LevelEn.ToIconString() + currentQuest.Quest.GetQuestInfo().Level);

        string levelPatchText = string.Join(' ', parts);
        NextChip(levelPatchText, QstTheme.Info);
        if (patch != null)
        {
            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                QstWidgets.Tooltip(_LF("This quest was added to the game in Patch {0}.\nClick here to view the changelog from this patch.", patch));
            }
            if (ImGui.IsItemClicked())
                MoreInfoUtils.SearchConsoleGamesWiki($"Patch {patch}");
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
        EInteractionType.Combat => _L("Combat"),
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

    private void DrawStepChips(QuestSequence? metaSequence, int step)
    {
        if (metaSequence?.FindStep(step) is { } metaStep)
        {
            QstWidgets.Chip(StepLabel(metaStep.InteractionType), QstTheme.Accent);
            if (metaStep.DataId is { } metaDataId && configuration.Advanced.Debug)
            {
                NextChip(metaDataId.ToString(CultureInfo.InvariantCulture), QstTheme.TextMuted);
            }
        }
        else
        {
            QstWidgets.Chip(_L("Pending"), QstTheme.Accent);
        }
    }

    private void DrawStartedJobChip(QuestController.QuestProgress currentQuest)
    {
        var acceptedJob = classJobUtils.LookupQuestStartJob(currentQuest.Quest.Id);
        if (acceptedJob is not Job.ADV)
        {
            NextChip($"{acceptedJob}", QstTheme.Accent);
            if (ImGui.IsItemClicked())
                classJobUtils.SwitchJob(acceptedJob);
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        }
    }

    private QuestProgressInfo? DrawQuestWork(QuestController.QuestProgress currentQuest, bool isMinimized)
    {
        QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(currentQuest.Quest.Id);

        if (questWork != null)
        {
            if (isMinimized || !configuration.Advanced.Debug)
                return questWork;


            Vector4 color;
            unsafe
            {
                Vector4* ptr = ImGui.GetStyleColorVec4(ImGuiCol.TextDisabled);
                if (ptr != null)
                    color = *ptr;
                else
                    color = QstTheme.Accent;
            }

            using ImRaii.ColorDisposable styleColor = ImRaii.PushColor(ImGuiCol.Text, color);
            ImGui.TextUnformatted($"{questWork}");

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
                ImGui.SameLine();
                using (ImRaii.PushFont(UiBuilder.IconFont))
                {
                    ImGui.Text(FontAwesomeIcon.Copy.ToIconString());
                }
            }

            if (currentQuest.Quest.Info.AlliedSociety != EAlliedSociety.None)
            {
                ImGui.SameLine();
                ImGui.Text($"/ {questWork.ClassJob} {UiUtils.SocietyName(currentQuest.Quest.Info.AlliedSociety)}");
            }
        }
        else if (currentQuest.Quest.Id is QuestId)
        {
            using ImRaii.DisabledDisposable disabled = ImRaii.Disabled();

            if (currentQuest.Quest.Id == questController.NextQuest?.Quest.Id)
                ImGui.TextUnformatted(_L("(Next quest in story line not accepted)"));
            else
                ImGui.TextUnformatted(_L("(Not accepted)"));
        }

        return questWork;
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

    private void DrawQuestButtons(QuestController.QuestProgress currentQuest, QuestStep? currentStep,
        QuestProgressInfo? questProgressInfo, bool isMinimized)
    {
        DrawRunRow(currentQuest, currentStep, questProgressInfo, isMinimized);
        if (isMinimized)
            DrawMinimizedTools(withReload: true);
        DrawStopRow(currentQuest, isMinimized);
        DrawEndActionMenu();
    }

    private void DrawRunRow(QuestController.QuestProgress currentQuest, QuestStep? currentStep,
        QuestProgressInfo? questProgressInfo, bool isMinimized)
    {
        bool active = IsActive;
        if (active)
            _lastActive = Environment.TickCount64;

        bool debug = configuration.Advanced.Debug;
        bool canSkip = !isMinimized && questController.CanSkipStep();
        string label = active ? _L("Stop") : _L("Start");
        float spacing = ImGui.GetStyle().ItemSpacing.X;
        float icon = ImGui.GetFrameHeight() + spacing;
        float width = Math.Max(110f * ImGuiHelpers.GlobalScale, ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Play, label));

        float labelled = width + icon + (debug ? icon : 0f)
                         + ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.LifeRing, _L("Stuck?")) + spacing;
        if (canSkip)
            labelled += ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.ArrowCircleRight, _L("Skip")) + spacing;
        bool showLabels = labelled <= Genesis.Widgets.Available;

        if (active)
        {
            if (QstWidgets.BigButton(FontAwesomeIcon.Stop, label, width, stop: true))
                StopAll();
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Stop all actions now."));
        }
        else
        {
            // The button swaps in place, so a late or double click on Stop would start the next run.
            using (ImRaii.Disabled(Environment.TickCount64 - _lastActive < 500))
            {
                if (QstWidgets.BigButton(FontAwesomeIcon.Play, label, width))
                    StartRun(currentQuest, questProgressInfo);
            }

            if (!questStarter.ResumesSingle && characterRun.StartsList && ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("On the character list: when this run ends, Questionable switches to the next ticked character."));

            ImGui.SameLine();
            if (QstWidgets.RailButton(FontAwesomeIcon.Stop, _L("Stop"), _L("Stop all actions now.")))
                StopAll();
        }

        if (debug)
        {
            ImGui.SameLine();
            if (QstWidgets.RailButton(FontAwesomeIcon.StepForward, _L("Step"), _L("Do the next step, then stop."),
                    enabled: !questController.IsRunning && !questController.HasExternalOperation))
                questStarter.StartSingleStep("UI step");
        }

        if (canSkip)
        {
            bool done = currentStep is { InteractionType: EInteractionType.Instruction }
                        && questController.HasCurrentTaskMatching(out WaitAtEnd.StepOrSequence? _);
            ImGui.SameLine();
            if (QstWidgets.RailButton(FontAwesomeIcon.ArrowCircleRight, _L("Skip"), _L("Skip the current step of the quest path."),
                    tint: done ? QstTheme.SuccessButton : null, showLabel: showLabels))
                questController.SkipStep();
        }

        ImGui.SameLine();
        quickAccessComponent.DrawTroubleshootingButton(showLabels);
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

    private void DrawStopRow(QuestController.QuestProgress currentQuest, bool isMinimized)
    {
        DrawStopToggles();
        if (!isMinimized)
            DrawQuestMapButton(currentQuest);
        DrawDebugButtons(currentQuest);
        DrawReportButton(currentQuest);
    }

    private void DrawQuestMapButton(QuestController.QuestProgress currentQuest)
    {
        if (!commandManager.Commands.ContainsKey("/questinfo"))
            return;

        ImGui.SameLine();
        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Atlas))
            commandManager.ProcessCommand($"/questinfo {currentQuest.Quest.Id}");
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right) && commandManager.Commands.ContainsKey("/questgraph"))
            commandManager.ProcessCommand($"/questgraph {currentQuest.Quest.Id}");

        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(commandManager.Commands.ContainsKey("/questgraph")
                ? _LF("Left click: Show information about '{0}' in Quest Map plugin.\nRight click: Show its quest graph.", currentQuest.Quest.Info.Name)
                : _LF("Show information about '{0}' in Quest Map plugin.", currentQuest.Quest.Info.Name));
    }

    private void DrawStopToggles()
    {
        bool anyStopArmed = questController.StopAfterCurrentQuest
                            || questController.StopAfterNextAccept
                            || questController.StopBeforeTeleport
                            || questController.StopAfterAttune;
        using ImRaii.DisabledDisposable disabled = ImRaii.Disabled(!questController.IsRunning);
        using QstWidgets.SegmentGroupScope group = QstWidgets.SegmentGroup(anyStopArmed, 5);

        if (QstWidgets.SegmentToggle(FontAwesomeIcon.FlagCheckered, questController.StopAfterCurrentQuest,
                _L("Cancel scheduled stop after current quest."),
                _L("Stop after the current quest completes.")))
            questController.StopAfterCurrentQuest = !questController.StopAfterCurrentQuest;

        ImGui.SameLine();

        if (QstWidgets.SegmentToggle(FontAwesomeIcon.Exclamation, questController.StopAfterNextAccept,
                _L("Cancel scheduled stop after accepting the next quest."),
                _L("Stop after accepting the next quest.")))
            questController.StopAfterNextAccept = !questController.StopAfterNextAccept;

        ImGui.SameLine();

        if (QstWidgets.SegmentToggle(FontAwesomeIcon.Gem, questController.StopBeforeTeleport,
                _L("Cancel the stop before the next zone trip."),
                _L("Stop before the next trip to another zone.")))
            questController.StopBeforeTeleport = !questController.StopBeforeTeleport;

        ImGui.SameLine();

        if (QstWidgets.SegmentToggle(FontAwesomeIcon.MapMarkerAlt, questController.StopAfterAttune,
                _L("Cancel scheduled stop after attuning."),
                _L("Stop after attuning to the next aetheryte.")))
            questController.StopAfterAttune = !questController.StopAfterAttune;

        ImGui.SameLine();

        Configuration.EEndAction endAction = questController.EndActionOnce ?? configuration.Stop.EndAction;
        string endTooltip = _LF("When this run ends: {0}. Click to change it for this run only.",
            QuestStopPolicy.GetName(endAction));
        if (QstWidgets.SegmentToggle(FontAwesomeIcon.PowerOff, questController.EndActionOnce != null,
                endTooltip, endTooltip))
            ImGui.OpenPopup("##EndAction");
    }

    private void DrawEndActionMenu()
    {
        using ImRaii.PopupDisposable popup = ImRaii.Popup("##EndAction");
        if (!popup)
            return;

        ImGui.TextDisabled(_L("When this run ends"));
        if (ImGui.MenuItem(_LF("Stopping page setting ({0})", QuestStopPolicy.GetName(configuration.Stop.EndAction)),
                string.Empty, questController.EndActionOnce == null))
            questController.EndActionOnce = null;

        foreach (Configuration.EEndAction action in Enum.GetValues<Configuration.EEndAction>())
        {
            if (ImGui.MenuItem(QuestStopPolicy.GetName(action), string.Empty, questController.EndActionOnce == action))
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
        else
            (text, color) = (_L("Idle"), QstTheme.TextMuted);

        QstWidgets.TitleBarPill(text, color, windowTitle, alignCenter: configuration.General.TitleBarPillCenter);
    }

    private static float CalculateQuestProgress(QuestController.QuestProgress progress)
    {
        List<QuestSequence> sequences = progress.Quest.Root.QuestSequence;
        int totalSteps = sequences.Sum(x => x.Steps.Count);
        if (totalSteps == 0)
            return 0f;

        int currentSequenceSteps = sequences.FirstOrDefault(x => x.Sequence == progress.Sequence)?.Steps.Count ?? 0;
        int doneSteps = sequences.Where(x => x.Sequence < progress.Sequence).Sum(x => x.Steps.Count)
                        + Math.Min(progress.Step, currentSequenceSteps);
        return Math.Clamp(doneSteps / (float)totalSteps, 0f, 1f);
    }

    private void DrawPriorityCrystal(bool sameLine = true)
    {
        if (sameLine)
            ImGui.SameLine();
        List<ElementId> started = questFunctions.StartedPriorityQuests;
        ImGui.TextColored(anyAvailable || anyUnavailable || started.Count > 0 ? QstTheme.Amber : QstTheme.Text, SeIconChar.Hydaelyn.ToIconString());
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
