using Dalamud.Game.Text.SeStringHandling.Payloads;
using Questionable.AutoGen.Plugin;
namespace Questionable.Windows.JournalComponents;

[RegisterSingleton]
internal sealed class QuestJournalUtils
(
    QuestController questController,
    QuestStarter questStarter,
    QuestFunctions questFunctions,
    ICommandManager commandManager,
    Configuration configuration,
    IDalamudPluginInterface pluginInterface,
    MovementController movementController,
    IGameGui gameGui,
    PathEditorWindow pathEditorWindow,
    QuestReportsWindow questReportsWindow,
    QuestSimWindow questSimWindow,
    RedoUtil redoUtil,
    DraftQuestPathService draftQuestPathService,
    QuestReporter questReporter,
    IChatGui chatGui)
{
    public void ShowContextMenu(IQuestInfo questInfo, Quest? quest, string source)
    {
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##QuestPopup{questInfo.QuestId}");

        using ImRaii.PopupDisposable popup = ImRaii.Popup($"##QuestPopup{questInfo.QuestId}");
        if (!popup)
            return;

        // Only worked out while the menu is open: this runs for every row on every frame.
        List<IQuestInfo> prereqs = [];
        if (questFunctions.prereqCache.TryGetValue(questInfo.QuestId.Value, out HashSet<IQuestInfo>? value))
            prereqs = value.Where(q => !questFunctions.IsQuestComplete(q.QuestId)).ToList();
        prereqs.Sort(Comparer<IQuestInfo>.Create((x, y) =>
        {
            var xCount = questFunctions.prereqCache.TryGetValue(x.QuestId.Value, out var xList) ? xList.Count : 0;
            var yCount = questFunctions.prereqCache.TryGetValue(y.QuestId.Value, out var yList) ? yList.Count : 0;
            return xCount.CompareTo(yCount);
        }));

        bool inPriority = quest != null && questController.PriorityManager.Contains(quest);
        if (source != QueueComponent.Source || inPriority)
        {
            using (ImRaii.Disabled(disabled: true))
            {
                var _ = ImGui.MenuItem(_L("Priority Quests"));
            }

            using (ImRaii.PushIndent())
            {
                if (source != QueueComponent.Source)
                {
                    using (ImRaii.Disabled(quest == null))
                    {
                        if (ImGui.MenuItem(_L("Add to Priority Quests")) && quest != null)
                            questController.PriorityManager.Add(quest.Id);

                        if (ImGui.MenuItem(_L("Add to Priority Quests as accept only")) && quest != null)
                            questController.PriorityManager.MarkAcceptOnly(quest.Id);
                    }
                    using (ImRaii.Disabled(prereqs.Count == 0 || quest == null))
                    {
                        if (ImGui.MenuItem(_L("Add all to Priority Quests")) && quest != null)
                        {
                            foreach (var prereq in prereqs)
                                if (!questFunctions.IsQuestUnobtainable(prereq.QuestId) && !questFunctions.IsQuestComplete(prereq.QuestId))
                                    questController.PriorityManager.Add(prereq.QuestId);
                            questController.PriorityManager.Add(quest.Id);
                        }

                        if (ImGui.MenuItem(_L("Add all to Priority Quests as accept only")) && quest != null)
                        {
                            foreach (var prereq in prereqs)
                                if (!questFunctions.IsQuestUnobtainable(prereq.QuestId) && !questFunctions.IsQuestComplete(prereq.QuestId))
                                    questController.PriorityManager.MarkAcceptOnly(prereq.QuestId);
                            questController.PriorityManager.MarkAcceptOnly(quest.Id);
                        }
                    }
                }
                else if (inPriority && quest != null)
                {
                    if (questController.PriorityManager.IsAcceptOnly(quest.Id))
                    {
                        if (ImGui.MenuItem(_L("Change to normal")))
                            questController.PriorityManager.ClearAcceptOnly(quest.Id);
                    }
                    else
                    {
                        if (ImGui.MenuItem(_L("Change to accept only")))
                            questController.PriorityManager.MarkAcceptOnly(quest.Id);
                    }
                }
            }
        }

        using (ImRaii.Disabled(disabled: true))
        {
            var _ = ImGui.MenuItem(_L("Quest"));
        }

        using (ImRaii.PushIndent())
        {
            using (ImRaii.Disabled(quest == null || !questFunctions.IsReadyToAcceptQuest(questInfo.QuestId)))
            {
                if (ImGui.MenuItem(_L("Start as next quest")))
                {
                    questController.SetNextQuest(quest);
                    questStarter.Start(source);
                }

                if (ImGui.MenuItem(_L("Set as next quest")))
                    questController.SetNextQuest(quest);
            }

            if (ImGui.MenuItem(_L("Locate quest issuer")))
            {
                MoveToIssuer(questInfo, teleport: false);
            }

            bool hasQuestMap = commandManager.Commands.ContainsKey("/questinfo");
            using (ImRaii.Disabled(questInfo.QuestId is not QuestId || !hasQuestMap))
            {
                if (ImGui.MenuItem(_L("View in Quest Map")))
                    if (commandManager.Commands.ContainsKey("/questgraph"))
                        commandManager.ProcessCommand($"/questgraph {questInfo.QuestId}");
                    else
                        commandManager.ProcessCommand($"/questinfo {questInfo.QuestId}");
            }
            using (ImRaii.Disabled(questInfo.QuestId is not QuestId))
            {
                if (ImGui.MenuItem("View on Console Games Wiki"))
                    MoreInfoUtils.SearchConsoleGamesWiki(questInfo.SimplifiedName);
            }
            if (configuration.Advanced.Debug)
            {
                RedoIndex redoIndex = redoUtil.GetChapter(questInfo.QuestId.Value);
                bool redoActive = redoUtil.IsActive();
                using (ImRaii.Disabled(redoActive || redoIndex.Chapter.RowId == 0 || redoIndex.Chapter.ChapterName.ToString(null, CultureInfo.CurrentCulture).Length == 0))
                {
                    if (ImGui.MenuItem(_L("Start NG+ here")))
                    {
                        if (redoActive)
                            redoUtil.SendCommand();
                        else
                            redoUtil.SendCommand(questRedoChapter: redoIndex.Chapter);
                    }
                }
                if (redoActive && ImGui.MenuItem(_L("Stop NG+")))
                    redoUtil.SendCommand();
            }
        }

        using (ImRaii.Disabled(disabled: true))
        {
            var _ = ImGui.MenuItem(_L("Stop"));
        }

        using (ImRaii.PushIndent())
        {
            if (ImGui.MenuItem(_L("Stop after completing")) &&
                !configuration.Stop.QuestsToStopAfter.Contains(questInfo.QuestId))
            {
                configuration.Stop.QuestsToStopAfter.Add(questInfo.QuestId);
                pluginInterface.SavePluginConfig(configuration);
            }

            if (ImGui.MenuItem(_L("Stop after accepting")) &&
                !configuration.Stop.QuestsToStopWhenAccepted.Contains(questInfo.QuestId))
            {
                configuration.Stop.QuestsToStopWhenAccepted.Add(questInfo.QuestId);
                pluginInterface.SavePluginConfig(configuration);
            }
        }

        using (ImRaii.Disabled(quest == null))
        {
            using var menu = ImRaii.Menu(_L("Report this quest's path"));
            if (quest is { } reportable && (bool)menu)
            {
                foreach ((EProblemKind? kind, string label) in QuestReporter.Choices())
                {
                    if (!ImGui.MenuItem(label))
                        continue;

                    chatGui.Print(questReporter.SendFor(reportable, kind)
                            ? _L("Thanks, your report was sent.")
                            : _L("This quest can't be reported: its path isn't from Questionable's published path data."),
                        CommandHandler.MessageTag, CommandHandler.TagColor);
                }
            }
        }

        if (!configuration.Advanced.Debug)
            return;

        using (ImRaii.Disabled(disabled: true))
        {
            var _ = ImGui.MenuItem(_L("Path data"));
        }

        using (ImRaii.PushIndent())
        {
            if (ImGui.MenuItem(_L("Open in Path Editor")))
                pathEditorWindow.Open(questInfo.QuestId);

            if (configuration.Reports.AdminToken.Length > 0 && ImGui.MenuItem(_L("Community reports")))
                questReportsWindow.Open(questInfo);

            if (ImGui.MenuItem(_L("Edit quest path")))
                (bool success, string filename) = QuestRegistry.OpenEditor(questInfo);

            if (draftQuestPathService.CanGenerateDrafts &&
                ImGui.MenuItem(_L("Generate draft path")))
            {
                draftQuestPathService.GenerateDraft(questInfo);
            }

            if (ImGui.MenuItem(_L("Sim quest")))
                questSimWindow.Open(quest);
        }
    }

    internal static void ShowFilterContextMenu(QuestJournalComponent journal)
    {
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Filter, ("Filter")))
            ImGui.OpenPopup("##QuestFilters");

        using ImRaii.PopupDisposable popup = ImRaii.Popup("##QuestFilters");
        if (!popup)
            return;

        if (ImGui.Checkbox(_L("Show only available quests"), ref journal.Filter.AvailableOnly) ||
            ImGui.Checkbox(_L("Show only feature quests"), ref journal.Filter.BlueOnly) ||
            ImGui.Checkbox(_L("Hide quests without a path"), ref journal.Filter.HideNoPaths) ||
            ImGui.Checkbox(_L("Hide completed quests"), ref journal.Filter.HideCompleted) ||
            ImGui.Checkbox(_L("Hide unobtainable quests"), ref journal.Filter.HideUnobtainable) ||
            ImGui.Checkbox(_L("Hide repeatable quests"), ref journal.Filter.HideRepeatable))
        {
            journal.UpdateFilter();
            journal.SaveFilter();
        }
    }

    public void ShowGroupContextMenu(string id, List<IQuestInfo> quests)
    {
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            ImGui.OpenPopup($"##QuestGroupPopup{id}");

        using ImRaii.PopupDisposable popup = ImRaii.Popup($"##QuestGroupPopup{id}");
        if (!popup)
            return;

        DrawPriorityItems(quests);

        if (ImGui.MenuItem(_L("Accept all quests")))
        {
            foreach (IQuestInfo quest in quests)
            {
                // Only quests we can accept now; another class's level is enough, the accept step switches to it.
                if (questFunctions.CanQueueSociety(quest.QuestId) &&
                    questFunctions.IsReadyToAcceptQuest(quest.QuestId, ignoreLevel: true) &&
                    questFunctions.HasClassJobAtQuestLevel(quest.QuestId))
                    questController.PriorityManager.MarkAcceptOnly(quest.QuestId);
            }
        }

        if (configuration.Advanced.Debug && ImGui.MenuItem(_L("Sim first quest")))
            if (quests.Count >= 1)
                questStarter.SimulateQuest(quests[0], 0, 0);
    }

    public void DrawPriorityItems(List<IQuestInfo> quests)
    {
        if (ImGui.MenuItem(_L("Add all to Priority Quests")))
            AddToPriority(quests);

        if (ImGui.MenuItem(_L("Remove all from Priority Quests")))
        {
            foreach (IQuestInfo quest in quests)
                questController.PriorityManager.Remove(quest.QuestId);
        }
    }

    private void AddToPriority(IEnumerable<IQuestInfo> quests)
    {
        foreach (IQuestInfo quest in quests)
            if (!questFunctions.IsQuestUnobtainable(quest.QuestId) && !questFunctions.IsQuestComplete(quest.QuestId))
                questController.PriorityManager.Add(quest.QuestId);
    }

    public void MoveToIssuer(IQuestInfo questInfo, bool teleport = true)
    {
        if (questInfo is not QuestInfo info)
            return;

        var location = info.IssuerLocation;
        Svc.Log.Debug(location.ToString() ?? "SheetLevel()");
        var mapLink = new MapLinkPayload(
            location.Territory.RowId,
            location.Map.RowId,
            location.MapCoords.X,
            location.MapCoords.Z
        );
        var _ = gameGui.OpenMapWithMapLink(mapLink);
        if (!teleport)
            return;
        // Thrown from window drawing it breaks the whole window (another plugin moving, MappingTheRealm missing).
        try
        {
            movementController.NavigateTo(EMovementType.None, questInfo.IssuerDataId, location.Position, new()
            {
                StopDistance = 20f,
                VerticalStopDistance = 5f,
            }, location.Territory.RowId);
        }
        catch (MovementController.PathfindingException e)
        {
            Svc.Chat.PrintError(DalamudInitializer.GetPathfindingError(e.Reason), CommandHandler.MessageTag, CommandHandler.TagColor);
        }
    }

    public static uint? GetIconOverride(QuestInfo questInfo, FontAwesomeIcon? icon = null, Vector4? color = null)
    {
        const uint QuestionIcon = 71226;
        const uint BlueRepeatable = 71342;
        uint? iconOverride = null;
        if (color != null)
        {
            if (color == QstTheme.Info)
                iconOverride = BlueRepeatable;
            else if (icon is FontAwesomeIcon.Running)
                iconOverride = questInfo.AvailableIcon + 1;
        }
        else if (icon is FontAwesomeIcon.Running)
            iconOverride = questInfo.AvailableIcon;
        if (icon is FontAwesomeIcon.PersonWalkingArrowRight)
            iconOverride = questInfo.ActiveIcon;
        if (icon is FontAwesomeIcon.Lock)
            iconOverride = questInfo.InvalidIcon;
        if (icon is FontAwesomeIcon.Check)
            iconOverride = questInfo.CompleteIcon;
        if (questInfo.IsRepeatable && iconOverride % 10 < 2)
            iconOverride += (2 - iconOverride % 10);
        if (icon is FontAwesomeIcon.QuestionCircle)
            iconOverride = QuestionIcon;
        return iconOverride;
    }
}
