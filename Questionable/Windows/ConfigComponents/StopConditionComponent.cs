using Dalamud.Interface.Utility;
using Genesis;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
namespace Questionable.Windows.ConfigComponents;

[RegisterSingleton]
internal sealed class StopConditionComponent : ConfigComponent
{
    private readonly IClientState _clientState;
    private readonly QuestRegistry _questRegistry;
    private readonly QuestSelector _acceptQuestSelector;
    private readonly QuestSelector _completeQuestSelector;
    private readonly QuestTooltipComponent _questTooltipComponent;
    private readonly UiUtils _uiUtils;
    private readonly PriorityPresets _presets;
    private readonly Configuration.EEndAction[] _endActions = Enum.GetValues<Configuration.EEndAction>();
    private static readonly Configuration.EDestination[] Destinations =
    [
        Configuration.EDestination.None, Configuration.EDestination.HomeWorld,
        Configuration.EDestination.Auto, Configuration.EDestination.GrandCompany,
    ];

    public StopConditionComponent(
        IDalamudPluginInterface pluginInterface,
        QuestSelector questSelector,
        QuestFunctions questFunctions,
        QuestRegistry questRegistry,
        QuestTooltipComponent questTooltipComponent,
        UiUtils uiUtils,
        PriorityPresets presets,
        IClientState clientState,
        Configuration configuration)
        : base(pluginInterface, configuration)
    {
        _questRegistry = questRegistry;
        _questTooltipComponent = questTooltipComponent;
        _uiUtils = uiUtils;
        _presets = presets;
        _clientState = clientState;

        _completeQuestSelector = questSelector;
        _completeQuestSelector.SuggestionPredicate = quest => configuration.Stop.QuestsToStopAfter.TrueForAll(x => x != quest.Id);
        _completeQuestSelector.DefaultPredicate = quest =>
            quest.Info.IsMainScenarioQuest && !questFunctions.IsQuestComplete(quest.Id) &&
            !questFunctions.IsQuestUnobtainable(quest.Id);
        _completeQuestSelector.OnSelect = quest =>
        {
            configuration.Stop.QuestsToStopAfter.Add(quest.Id);
            Save();
        };

        _acceptQuestSelector = new QuestSelector(questRegistry)
        {
            SuggestionPredicate = quest => configuration.Stop.QuestsToStopWhenAccepted.TrueForAll(x => x != quest.Id),
            DefaultPredicate = quest =>
                    quest.Info.IsMainScenarioQuest && !questFunctions.IsQuestAcceptedOrComplete(quest.Id) &&
                    !questFunctions.IsQuestUnobtainable(quest.Id),
            OnSelect = quest =>
                {
                    configuration.Stop.QuestsToStopWhenAccepted.Add(quest.Id);
                    Save();
                },
        };
    }

    public void Draw()
    {
        DrawConditions();
        using (ImRaii.Disabled(!Configuration.Stop.Enabled))
            DrawQuestStops();
        DrawAfterStop();
    }

    private void DrawConditions()
    {
        using IDisposable section = QstWidgets.Section(_L("Stop the run when"));

        bool enabled = DrawSwitch(_L("Use stop conditions"),
            () => Configuration.Stop.Enabled,
            value => Configuration.Stop.Enabled = value);

        using var disabled = ImRaii.Disabled(!enabled);
        using var indent = ImRaii.PushIndent();

        DrawCheck(_L("Stop at level"),
            () => Configuration.Stop.LevelToStopAfter,
            value => Configuration.Stop.LevelToStopAfter = value);

        using (ImRaii.PushIndent())
        {
            string levelLabel = _L("Level");
            unsafe
            {
                short currentLevel = PlayerState.Instance()->CurrentLevel;
                if (currentLevel > 0)
                    levelLabel += " " + _LF("(Current: {0})", currentLevel);
            }

            DrawNumber(levelLabel,
                () => Configuration.Stop.TargetLevel,
                value => Configuration.Stop.TargetLevel = value, 1, 100);
        }

        DrawCheck(_L("Stop when the Priority Quests list is empty"),
            () => Configuration.Stop.PriorityListEmpty,
            value => Configuration.Stop.PriorityListEmpty = value,
            _L("Questionable only does your Priority Quests, then stops instead of going on with the story or other quests."));

        DrawCheck(_L("Stop Do dailies before unlock and rank-up quests"),
            () => Configuration.Stop.BeforeRankUpQuests,
            value => Configuration.Stop.BeforeRankUpQuests = value,
            _L("Do dailies stops when a society's unlock or rank-up quest is next, so you can play it yourself. Start dailies again afterwards and it carries on."));
    }

    private void DrawQuestStops()
    {
        using (QstWidgets.Section(_L("Stop after completing any of these quests:")))
        {
            DrawQuestStopSection(
                "Complete",
                _completeQuestSelector,
                Configuration.Stop.QuestsToStopAfter,
                () =>
                {
                    Configuration.Stop.QuestsToStopAfter.Clear();
                    Configuration.Stop.PresetsAfterQuest.Clear();
                },
                withPreset: true);

            DrawCheck(_L("Remove from the list once completed"),
                () => Configuration.Stop.RemoveWhenCompleteConditionMet,
                value => Configuration.Stop.RemoveWhenCompleteConditionMet = value);
        }

        using (QstWidgets.Section(_L("Stop after accepting any of these quests:")))
        {
            DrawQuestStopSection(
                "Accept",
                _acceptQuestSelector,
                Configuration.Stop.QuestsToStopWhenAccepted,
                () => Configuration.Stop.QuestsToStopWhenAccepted.Clear());
        }
    }

    private void DrawAfterStop()
    {
        using IDisposable section = QstWidgets.Section(_L("After the run stops"));

        // A saved pick that is no longer offered must not be reset.
        Configuration.EDestination[] destinations = Destinations.Contains(Configuration.Stop.Destination)
            ? Destinations
            : [.. Destinations, Configuration.Stop.Destination];
        DrawComboOption(_L("Go to"), destinations, destinations.Select(QuestStopPolicy.GetName).ToArray(),
            () => Configuration.Stop.Destination, x => Configuration.Stop.Destination = x,
            _L("Travels there with Lifestream first. The commands below wait until you have arrived."));

        bool runCommand = DrawSwitch(_L("Run commands"),
            () => Configuration.Stop.RunCommandAfterStop,
            value => Configuration.Stop.RunCommandAfterStop = value);

        using (ImRaii.PushIndent())
        {
            string command = Configuration.Stop.CommandAfterStop;
            Vector2 commandSize = new(Widgets.Available - ImGui.GetFontSize() - ImGui.GetStyle().ItemSpacing.X,
                ImGui.GetTextLineHeight() * (command.Count(c => c == '\n') + 1) + ImGui.GetStyle().FramePadding.Y * 2);
            using (ImRaii.Disabled(!runCommand))
            {
                if (ImGui.InputTextMultiline("##Command", ref command, 512, commandSize))
                {
                    Configuration.Stop.CommandAfterStop = command;
                    Save();
                }
                if (ImGui.IsItemDeactivatedAfterEdit())
                    Save();
            }
            ImGuiComponentsLocal.HelpMarker(
                _L("Press Enter for another command, one per line. Plugin commands and game commands both work. Never runs after these stops:"),
                QuestStopPolicy.ExcludedStopReasons.ToArray());
        }

        DrawNumber(_L("Wait before the next step (seconds)"),
            () => Configuration.Stop.WaitSeconds,
            value => Configuration.Stop.WaitSeconds = value, 0, QuestStopPolicy.MaxWaitSeconds, 5,
            _L("For SND scripts or other long commands: wait this long before logging out, closing the game or switching characters. Lifestream travel is waited for anyway."));

        DrawComboOption(_L("After that"), _endActions, _endActions.Select(QuestStopPolicy.GetName).ToArray(),
            () => Configuration.Stop.EndAction, x => Configuration.Stop.EndAction = x,
            _L("What Questionable does once the commands have run. The game shows its own countdown, which you can cancel. With a character list, this waits for the last character."));

        DrawCheck(_L("Do this after a problem stop too (stuck, too many deaths, missing path)"),
            () => Configuration.Stop.RunAfterProblemStop, x => Configuration.Stop.RunAfterProblemStop = x,
            _L("Off: travel, commands and the action above only run after a normal finish (nothing left, a stop condition, or a stop button in the quest window). A character list also stops at a character that hit a problem."));
    }

    private void DrawQuestStopSection(string sectionId, QuestSelector selector, List<ElementId> quests,
        Action clearAll, bool withPreset = false)
    {
        using (ImRaii.PushId(sectionId))
        {
            selector.DrawSelection();

            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Paste, _L("Paste")))
            {
                foreach (ElementId questId in QuestClipboard.Paste())
                {
                    if (!quests.Contains(questId) && _questRegistry.IsKnownQuest(questId))
                        quests.Add(questId);
                }

                Save();
            }

            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Adds quests copied from a stop list or Priority Quests."));

            if (quests.Count > 0)
            {
                ImGui.SameLine();
                if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Copy, _L("Copy")))
                    QuestClipboard.Copy(quests);

                ImGui.SameLine();
                if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.Trash, _L("Clear all"), _L("Hold CTRL to enable this button.")))
                {
                    clearAll();
                    Save();
                }
            }

            Quest? itemToRemove = null;
            for (int i = 0; i < quests.Count; i++)
            {
                ElementId questId = quests[i];

                if (!_questRegistry.TryGetQuest(questId, out Quest? quest))
                    continue;

                using (ImRaii.PushId($"Quest{questId}"))
                {
                    float right = ImGui.GetCursorPosX() + Widgets.Available;
                    if (withPreset)
                    {
                        DrawPresetCombo(questId);
                        ImGui.SameLine();
                    }

                    if (_uiUtils.DrawQuestRow(questId, quest.Info.Name))
                        _questTooltipComponent.Draw(quest.Info);

                    using (ImRaii.PushFont(UiBuilder.IconFont))
                    {
                        ImGui.SameLine();
                        ImGui.SetCursorPosX(right - ImGui.CalcTextSize(FontAwesomeIcon.Times.ToIconString()).X -
                                            ImGui.GetStyle().FramePadding.X * 2);
                    }

                    if (ImGuiComponentsLocal.IconButton(string.Create(CultureInfo.InvariantCulture, $"##Remove{i}"), FontAwesomeIcon.Times))
                        itemToRemove = quest;
                }
            }

            if (itemToRemove != null)
            {
                quests.Remove(itemToRemove.Id);
                if (withPreset)
                    Configuration.Stop.SetPreset(itemToRemove.Id, null);
                Save();
            }
        }
    }

    private void DrawPresetCombo(ElementId questId)
    {
        string? presetId = Configuration.Stop.GetPreset(questId);
        string stop = _L("Stop");
        string preview = presetId == null ? stop : _presets.GetName(presetId) ?? _L("(missing preset)");

        ImGui.SetNextItemWidth(170 * ImGuiHelpers.GlobalScale);
        bool open = ImGui.BeginCombo("##Preset", preview, ImGuiComboFlags.HeightLarge);
        if (!open && ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("When this quest is done: stop, or add a preset to Priority Quests and keep going."));
        if (!open)
            return;

        string? picked = presetId;
        if (ImGui.Selectable(stop, presetId == null))
            picked = null;

        if (Configuration.Priority.Presets.Count > 0)
        {
            ImGui.Separator();
            ImGui.TextDisabled(_L("Custom"));
            foreach (string name in Configuration.Priority.Presets.Keys)
            {
                string id = PriorityPresets.CustomPrefix + name;
                if (ImGui.Selectable(name, string.Equals(presetId, id, StringComparison.Ordinal)))
                    picked = id;
            }
        }

        ImGui.Separator();
        ImGui.TextDisabled(_L("Built-in"));
        foreach (IGrouping<PriorityPresets.EGroup, PriorityPresets.Preset> group in _presets.Grouped(Configuration.Advanced.Debug))
        {
            ImGui.TextDisabled("  " + PriorityPresets.GroupName(group.Key));
            using var indent = ImRaii.PushIndent();
            foreach (PriorityPresets.Preset preset in group)
            {
                string id = PriorityPresets.BuiltInPrefix + preset.Key;
                if (ImGui.Selectable(preset.Short ?? preset.Name, string.Equals(presetId, id, StringComparison.Ordinal)))
                    picked = id;
            }
        }

        ImGui.EndCombo();

        if (!string.Equals(picked, presetId, StringComparison.Ordinal))
        {
            Configuration.Stop.SetPreset(questId, picked);
            Save();
        }
    }
}
