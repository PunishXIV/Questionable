using Dalamud.Interface.Utility;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class QueueComponent
{
    internal const string Source = "PriorityWindow";

    private readonly IChatGui _chatGui;

    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;

    private readonly QuestController _questController;
    private readonly QuestStarter _questStarter;
    private readonly CharacterRun _characterRun;
    private readonly QuestFunctions _questFunctions;
    private readonly PriorityPresets _presets;
    private readonly QuestSelector _questSelector;
    private readonly QuestTooltipComponent _questTooltipComponent;
    private readonly UiUtils _uiUtils;
    private readonly QuestJournalUtils _questJournalUtils;
    private readonly OpenQuestCleanUp _openQuestCleanUp;
    private const int MaxVisibleRows = 20;
    private readonly DragOrder<ElementId> _drag = new();
    private Job? _lastKnownJob;
    private string _presetName = string.Empty;
    private string? _selectedPresetName;
    private bool? _jobQuestsReplace;
    private List<ElementId> _jobQuestsLoaded = [];

    public QueueComponent(QuestController questController, QuestFunctions questFunctions, QuestSelector questSelector,
        QuestTooltipComponent questTooltipComponent, UiUtils uiUtils, IChatGui chatGui, PriorityPresets presets,
        IDalamudPluginInterface pluginInterface, Configuration configuration, QuestJournalUtils questJournalUtils,
        OpenQuestCleanUp openQuestCleanUp, QuestStarter questStarter, CharacterRun characterRun)
    {
        _questController = questController;
        _questStarter = questStarter;
        _characterRun = characterRun;
        _questFunctions = questFunctions;
        _questSelector = questSelector;
        _questTooltipComponent = questTooltipComponent;
        _uiUtils = uiUtils;
        _chatGui = chatGui;
        _presets = presets;
        _pluginInterface = pluginInterface;
        _configuration = configuration;
        _questJournalUtils = questJournalUtils;
        _openQuestCleanUp = openQuestCleanUp;

        _questSelector.SuggestionPredicate = quest =>
            !quest.Info.IsMainScenarioQuest &&
            !questFunctions.IsQuestUnobtainable(quest.Id) &&
            questController.PriorityManager.Quests.All(x => x.Id != quest.Id);
        _questSelector.DefaultPredicate = quest => questFunctions.IsQuestAccepted(quest.Id);
        _questSelector.OnSelect = quest => _questController.PriorityManager.Add(quest);
    }

    public event EventHandler? OpenRequested;

    public void Open() => OpenRequested?.Invoke(this, EventArgs.Empty);

    public unsafe void Draw()
    {
        Job currentJob = (Job)(PlayerState.Instance()->CurrentClassJobId);
        if (_lastKnownJob != null && currentJob != _lastKnownJob && _jobQuestsReplace is { } replace)
        {
            if (_questController.PriorityManager.Quests.All(x => _jobQuestsLoaded.Contains(x.Id)))
                LoadPreset(_presets.JobQuestsName, replace);
            else
                _jobQuestsReplace = null;
        }
        _lastKnownJob = currentJob;

        bool empty = _questController.PriorityManager.IsEmpty;
        using (QstWidgets.Section(_L("Quests to do first:").TrimEnd(':', '：')))
        {
            Genesis.Widgets.TextWrapped(_L("Order: this list, then class, primal and raid quests, then quests you track in the Duty List, then the story."), QstTheme.TextMuted);
            bool canInterrupt = _questController.PriorityManager.CanInterrupt;
            if (Genesis.Widgets.CheckRow(_L("Interrupt the current quest"), ref canInterrupt,
                    _L("When on, quests added here take over once the current quest heads to another zone. Class quests and a few story quests always finish first.\nWhen off, they wait until the current quest is done.\nTurns back on when the plugin restarts.")))
                _questController.PriorityManager.CanInterrupt = canInterrupt;
            _questSelector.DrawSelection();
            DrawSavedLists();
        }

        using (QstWidgets.Section(_LF("Current list ({0}):", _questController.PriorityManager.Quests.Count).TrimEnd(':', '：')))
        {
            if (empty)
                ImGui.TextColored(QstTheme.TextMuted, _L("No quests yet. Add one above or pick a saved list."));
            DrawQuestList();
            DrawRewardTotal();
        }

        DrawStartButton();
        QstWidgets.SameLineIfFits(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Broom, _L("Clean up")));
        _openQuestCleanUp.DrawButton();
        if (!_questController.PriorityManager.IsEmpty)
        {
            string removeLabel = _L("Remove finished quests");
            QstWidgets.SameLineIfFits(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Eraser, removeLabel));
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Eraser, removeLabel))
                _questController.PriorityManager.RemoveCompleted(
                    x => _questFunctions.IsPriorityQuestDone(x) ||
                         (!_questFunctions.IsQuestAccepted(x) && _questFunctions.IsQuestUnobtainable(x)),
                    _questFunctions.IsQuestAccepted);

            string clearLabel = _L("Clear all");
            QstWidgets.SameLineIfFits(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Trash, clearLabel));
            if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.Trash, clearLabel, _L("Hold CTRL to enable this button.")))
                _questController.PriorityManager.Clear();
        }

        if (_questController.PriorityManager.HasPendingAcceptOnly &&
            ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Inbox, _L("Change all to normal priority")))
            _questController.PriorityManager.ClearAllAcceptOnly();
    }

    private void DrawRewardTotal()
    {
        if (_questController.PriorityManager.IsEmpty)
            return;

        (ulong experience, ulong gil) = _questController.PriorityManager.GetRewardTotals(_questFunctions.IsPriorityQuestDone);
        ImGui.TextUnformatted(_LF("Total: {0} EXP, {1} gil",
            experience.ToString("N0", CultureInfo.CurrentCulture), gil.ToString("N0", CultureInfo.CurrentCulture)));
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Quests still to do. Synced quests (most society dailies) scale EXP to your level."));
    }

    private void DrawQuestList()
    {
        List<Quest> priorityQuests = [.. _questController.PriorityManager.Quests];
        if (priorityQuests.Count == 0)
            return;

        if (priorityQuests.Count <= MaxVisibleRows)
        {
            DrawQuestRows(priorityQuests, Genesis.Widgets.Available);
            return;
        }

        using ImRaii.ChildDisposable child = ImRaii.Child("##PriorityList",
            new Vector2(Genesis.Widgets.Available, MaxVisibleRows * ImGui.GetFrameHeightWithSpacing()), border: true);
        if (child)
            DrawQuestRows(priorityQuests, ImGui.GetContentRegionAvail().X);
    }

    private void DrawQuestRows(List<Quest> priorityQuests, float width)
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        float buttons;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            buttons = ImGui.CalcTextSize(FontAwesomeIcon.Edit.ToIconString()).X +
                      ImGui.CalcTextSize(FontAwesomeIcon.Times.ToIconString()).X +
                      style.FramePadding.X * 4 + style.ItemSpacing.X;
        }

        float right = ImGui.GetCursorPosX() + width;
        Quest? itemToRemove = null;
        for (int i = 0; i < priorityQuests.Count; ++i)
        {
            Quest quest = priorityQuests[i];
            using (ImRaii.PushId($"Quest{quest.Id}"))
            {
                bool acceptOnly = _questController.PriorityManager.IsAcceptOnly(quest.Id);
                bool repeats = quest.Info is QuestInfo { RepeatsAnytime: true };
                float nameEnd = right - buttons - style.ItemSpacing.X
                                - (acceptOnly ? ImGui.GetFrameHeight() + style.ItemSpacing.X : 0f)
                                - (repeats ? 80 * ImGuiHelpers.GlobalScale + style.ItemSpacing.X : 0f);

                _drag.Handle(quest.Id, enabled: priorityQuests.Count > 1);
                ImGui.SameLine();
                bool hovered;
                using (ImRaii.TextWrapPos(nameEnd))
                    hovered = _uiUtils.DrawQuestRow(quest.Id, quest.Info.Name);
                if (hovered)
                    _questTooltipComponent.Draw(quest.Info);

                _questJournalUtils.ShowContextMenu(quest.Info, quest, Source);

                if (acceptOnly)
                {
                    bool accepted = _questFunctions.IsQuestAccepted(quest.Id);
                    ImGui.SameLine();
                    ImGui.AlignTextToFramePadding();
                    using (_pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                        ImGui.TextColored(accepted ? QstTheme.Success : QstTheme.Accent,
                            FontAwesomeIcon.Inbox.ToIconString());
                    if (ImGui.IsItemHovered())
                        QstWidgets.Tooltip(accepted
                            ? _L("Accepted; completion follows the normal quest order.")
                            : _L("Accept only: Questionable picks this quest up but doesn't do it. It's accepted before any other quest here is completed."));
                }

                if (repeats)
                {
                    int times = _questController.PriorityManager.TimesLeft(quest.Id);
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(80 * ImGuiHelpers.GlobalScale);
                    if (ImGui.InputInt("##Times", ref times, 1))
                        _questController.PriorityManager.SetTimes(quest.Id, Math.Clamp(times, 1, 99));
                    if (ImGui.IsItemHovered())
                        QstWidgets.Tooltip(_L("How many more times to do this repeatable quest before moving on to the next one."));
                }

                ImGui.SameLine();
                ImGui.SetCursorPosX(right - buttons);
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Edit))
                    (bool success, string filename) = QuestRegistry.OpenEditor(quest.Info);
                if (ImGui.IsItemHovered())
                    QstWidgets.Tooltip(_L("Edit quest path"));
                ImGui.SameLine();

                if (ImGuiComponentsLocal.IconButton(string.Create(CultureInfo.InvariantCulture, $"##Remove{i}"), FontAwesomeIcon.Times))
                    itemToRemove = quest;
                if (ImGui.IsItemHovered())
                    QstWidgets.Tooltip(_L("Remove from Priority Quests"));

                if (_questFunctions.StoryLockedAetheryte(quest.Id) is { } lockedAetheryte)
                    ImGui.TextColored(QstTheme.TextMuted, _LF("Aetheryte locked: {0}", AetheryteData.NameOf(lockedAetheryte)));
            }
        }

        bool move = _drag.End(out int from, out int to);
        if (itemToRemove != null)
            _questController.PriorityManager.Remove(itemToRemove);
        else if (move)
            _questController.PriorityManager.Move(from, to);
    }

    private void ExportToClipboard()
    {
        QuestClipboard.Copy(_questController.PriorityManager.Quests.Select(x => x.Id));
        _chatGui.Print(_L("Copied quests to clipboard."), CommandHandler.MessageTag, CommandHandler.TagColor);
    }

    private void ImportFromClipboard(List<ElementId> questIds) => _questController.PriorityManager.Import(questIds);

    private void DrawSavedLists()
    {
        Dictionary<string, List<string>> userLists = _configuration.Priority.Presets;

        bool empty = _questController.PriorityManager.IsEmpty;
        string replaceLabel = _L("Replace");
        string addLabel = _L("Add");
        float buttons = empty
            ? 0
            : ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.ExchangeAlt, replaceLabel) +
              ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Plus, addLabel) +
              2 * ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(Genesis.Widgets.Available - buttons);
        if (ImGui.BeginCombo("##PresetSelection", _selectedPresetName ?? _L("Saved lists..."), ImGuiComboFlags.HeightLarge))
        {
            if (userLists.Count > 0)
            {
                ImGui.TextDisabled(_L("Yours"));
                foreach (string name in userLists.Keys)
                {
                    if (ImGui.Selectable(name, string.Equals(_selectedPresetName, name, StringComparison.Ordinal)))
                        PickPreset(name, empty);
                }

                ImGui.Separator();
            }

            ImGui.TextDisabled(_L("Built-in"));
            foreach (IGrouping<PriorityPresets.EGroup, PriorityPresets.Preset> group in _presets.Grouped(_configuration.Advanced.Debug))
            {
                ImGui.TextDisabled("  " + PriorityPresets.GroupName(group.Key));
                using var indent = ImRaii.PushIndent();
                foreach (PriorityPresets.Preset preset in group)
                {
                    if (ImGui.Selectable(preset.Short ?? preset.Name, string.Equals(_selectedPresetName, preset.Name, StringComparison.Ordinal)))
                        PickPreset(preset.Name, empty);
                    if (preset.Hint != null && ImGui.IsItemHovered())
                        QstWidgets.Tooltip(preset.Hint);
                }
            }

            ImGui.EndCombo();
        }

        if (!empty)
        {
            using (ImRaii.Disabled(_selectedPresetName == null))
            {
                ImGui.SameLine();
                if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.ExchangeAlt, replaceLabel,
                        _L("Hold CTRL to replace the list with this saved list.")))
                    LoadPreset(_selectedPresetName!, replace: true);

                ImGui.SameLine();
                if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Plus, addLabel))
                    LoadPreset(_selectedPresetName!, replace: false);
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    QstWidgets.Tooltip(_L("Add this saved list to the end of the list"));
            }
        }

        bool noQuests = _questController.PriorityManager.IsEmpty;
        using (ImRaii.Disabled(noQuests))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Save, _L("Save as...")))
                ImGui.OpenPopup("##SaveList");
        }

        if (_selectedPresetName != null && userLists.ContainsKey(_selectedPresetName))
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(!ImGui.IsKeyDown(ImGuiKey.ModCtrl)))
            {
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Trash))
                {
                    userLists.Remove(_selectedPresetName);
                    _selectedPresetName = null;
                    SaveConfig();
                }
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                QstWidgets.Tooltip(_L("Delete this saved list (hold CTRL)"));
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(noQuests))
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Copy))
                ExportToClipboard();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Copy the list to the clipboard"));

        ImGui.SameLine();
        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Paste))
            ImportFromClipboard(QuestClipboard.Paste());

        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Add quests from the clipboard to the end of the list"));

        if (_configuration.Advanced.Debug)
        {
            ImGui.SameLine();
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Redo))
                _presets.Reload();
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Reload the built-in lists"));
        }

        DrawSavePopup(userLists);
    }

    private void DrawSavePopup(Dictionary<string, List<string>> userLists)
    {
        using ImRaii.PopupDisposable popup = ImRaii.Popup("##SaveList");
        if (!popup)
            return;

        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        ImGui.InputTextWithHint("##PresetName", _L("Name..."), ref _presetName, 128);

        string name = _presetName.Trim();
        bool isBuiltIn = _presets.BuiltIn.Any(x => string.Equals(x.Name, name, StringComparison.Ordinal));
        bool exists = userLists.ContainsKey(name);
        using (ImRaii.Disabled(name.Length == 0 || isBuiltIn || (exists && !ImGui.IsKeyDown(ImGuiKey.ModCtrl))))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Save, _L("Save")))
            {
                SavePreset(name);
                _presetName = string.Empty;
                ImGui.CloseCurrentPopup();
            }
        }

        if (isBuiltIn)
            ImGui.TextColored(QstTheme.Danger, _L("A built-in list already has this name."));
        else if (exists)
            ImGui.TextColored(QstTheme.Amber, _L("Hold CTRL to overwrite your saved list."));
    }

    private void PickPreset(string name, bool load)
    {
        _selectedPresetName = name;
        if (load)
            LoadPreset(name, replace: true);
    }

    private void DrawStartButton()
    {
        using (ImRaii.Disabled(_questController.PriorityManager.IsEmpty || _questController.IsRunning ||
                               _questController.HasExternalOperation))
        {
            if (Genesis.Widgets.PrimaryButton(_L("Start")))
            {
                if (_characterRun.StartsList)
                    _characterRun.Start();
                else
                    _questStarter.Start("Priority start");
            }
        }

        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_characterRun.StartsList
                ? _L("On the character list: when this run ends, Questionable switches to the next ticked character.")
                : _L("Start questing. Quests in this list go first."));
    }

    private void LoadPreset(string name, bool replace)
    {
        if (replace)
            _questController.PriorityManager.Clear();

        if (_presets.TryGetByName(name, out List<ElementId>? quests))
            _questController.PriorityManager.Import(quests);
        _jobQuestsReplace = string.Equals(name, _presets.JobQuestsName, StringComparison.Ordinal) ? replace : null;
        _jobQuestsLoaded = [.. _questController.PriorityManager.Quests.Select(x => x.Id)];
    }

    private void SavePreset(string name)
    {
        List<string> questIds = _questController.PriorityManager.Quests
            .Select(q => q.Id.ToString())
            .ToList();
        _configuration.Priority.Presets[name] = questIds;
        _selectedPresetName = name;
        SaveConfig();
    }

    private void SaveConfig() => _pluginInterface.SavePluginConfig(_configuration);
}
