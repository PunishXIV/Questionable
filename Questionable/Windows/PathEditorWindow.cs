using Dalamud.Interface.Utility;
using Questionable.Windows.PathEditorComponents;

namespace Questionable.Windows;

[RegisterSingleton]
internal sealed class PathEditorWindow : LWindow
{
    private readonly PathEditorSession _session;
    private readonly StepFormComponent _stepFormComponent;
    private readonly StepCaptureComponent _stepCaptureComponent;
    private readonly QuestController _questController;
    private readonly QuestValidator _questValidator;
    private readonly QuestSelector _questSelector;
    private readonly IChatGui _chatGui;
    private readonly JsonSchemaValidator _schema;

    private ElementId? _pendingQuestId;

    public PathEditorWindow(PathEditorSession session, StepFormComponent stepFormComponent,
        StepCaptureComponent stepCaptureComponent, QuestController questController, QuestValidator questValidator,
        QuestSelector questSelector, IChatGui chatGui, JsonSchemaValidator schema)
        : base(_L("Path Editor") + "###QuestionablePathEditor")
    {
        _session = session;
        _stepFormComponent = stepFormComponent;
        _stepCaptureComponent = stepCaptureComponent;
        _questController = questController;
        _questValidator = questValidator;
        _questSelector = questSelector;
        _chatGui = chatGui;
        _schema = schema;

        Size = new Vector2(760, 480);
        SizeCondition = ImGuiCond.Once;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(640, 360)
        };

        _questSelector.OnSelect = quest => Request(quest.Id);
        _questSelector.Opens = true;
    }

    public void Open(ElementId questId)
    {
        Request(questId);
        Open();
    }

    public void Open()
    {
        IsOpenAndUncollapsed = true;
        BringToFront();
    }

    private void Request(ElementId questId)
    {
        if (_session.QuestId == questId)
            return;

        if ((_session.Dirty || _session.HasPendingJson) && _session.QuestId != null)
            _pendingQuestId = questId;
        else
            _session.Load(questId);
    }

    private bool CanSave => _session.Dirty && !_session.HasPendingJson && _session.Info != null && _session.WorkingRoot != null;

    public override void DrawContent()
    {
        if (CanSave && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) && ImGui.GetIO().KeyCtrl &&
            ImGui.IsKeyPressed(ImGuiKey.S))
            Save();

        DrawToolbar();
        DrawUnsavedChangesGuard();

        using (ImRaii.ChildDisposable tree = ImRaii.Child("PathEditorTree",
                   new Vector2(240 * ImGuiHelpers.GlobalScale, 0), border: true))
        {
            using ImRaii.DisabledDisposable locked = ImRaii.Disabled(_session.HasPendingJson);
            if (tree)
                DrawSequenceTree();
        }

        ImGui.SameLine();

        using ImRaii.ChildDisposable detail = ImRaii.Child("PathEditorDetail", Vector2.Zero, border: false);
        if (detail)
        {
            using (ImRaii.Disabled(_session.HasPendingJson))
                _stepCaptureComponent.Draw(_session);
            if (QstWidgets.SectionHeader(_L("Step"), "PathEditorStep"))
                _stepFormComponent.Draw(_session);
            DrawValidationFooter();
        }
    }

    private void DrawToolbar()
    {
        _questSelector.DrawSelection();

        if (_session.Info is { } info)
        {
            ImGui.TextUnformatted(QuestRegistry.GetFilename(info));
            if (_session.Source == Quest.ESource.UserDirectory)
            {
                ImGui.SameLine();
                if (QstWidgets.Chip(_L("your saved copy"), QstTheme.Info))
                    QstWidgets.Tooltip(_L("Loaded from your Quests folder; it overrides Questionable's own path for this quest."));
            }

            if (_session.Dirty)
            {
                ImGui.SameLine();
                QstWidgets.Chip(_L("unsaved"), QstTheme.Accent);
            }
        }
        else
        {
            using ImRaii.DisabledDisposable _ = ImRaii.Disabled();
            ImGui.TextUnformatted(_L("Select a quest to edit."));
        }

        using (ImRaii.Disabled(!CanSave))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Save, _L("Save"), QstTheme.SuccessButton))
                Save();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Writes the path to your user quest directory and reloads all quest data (Ctrl+S).\nSaving reformats the file (property order, omitted defaults)."));

        ImGui.SameLine();
        using (ImRaii.Disabled(!_session.Dirty))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Undo, _L("Discard")))
                _session.Reload();
        }

        if (_session.Source == Quest.ESource.UserDirectory && _session.QuestId is { } savedId)
        {
            ImGui.SameLine();
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            {
                if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Trash, _L("Remove my saved copy"), QstTheme.Danger))
                    RemoveSavedCopy(savedId);
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                QstWidgets.Tooltip(_L("Hold CTRL to delete your saved file. Questionable's own path is used again."));
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(_session.Dirty || _session.QuestId == null))
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Sync))
            {
                _questController.Reload();
                _session.Reload();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Reload this quest from disk, e.g. after editing the file in a text editor. Save or discard your changes first."));

        ImGui.SameLine();
        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.FolderOpen))
            QuestRegistry.OpenFolder();
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Open Quests folder"));

        if (_session.Info is { } editableInfo)
        {
            ImGui.SameLine();
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.ExternalLinkAlt))
                QuestRegistry.OpenEditor(editableInfo);
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Open this quest in your default .json text editor"));
        }
    }

    private void DrawUnsavedChangesGuard()
    {
        if (_pendingQuestId is not { } pendingQuestId)
            return;

        ImGui.TextColored(QstTheme.Accent, _L("You have unsaved changes."));
        ImGui.SameLine();
        if (ImGui.SmallButton(_L("Save first")) &&
            (!_session.HasPendingJson || _session.ApplyJson(_schema.CheckStep)) && Save())
        {
            _session.Load(pendingQuestId);
            _pendingQuestId = null;
        }

        ImGui.SameLine();
        if (ImGui.SmallButton(_L("Discard changes")))
        {
            _session.Load(pendingQuestId);
            _pendingQuestId = null;
        }

        ImGui.SameLine();
        if (ImGui.SmallButton(_L("Cancel")))
            _pendingQuestId = null;
    }

    private void DrawSequenceTree()
    {
        QuestRoot? root = _session.WorkingRoot;
        if (root == null)
        {
            using ImRaii.DisabledDisposable _ = ImRaii.Disabled();
            ImGui.TextWrapped(_L("Select a quest above, or open the editor from the Journal's right-click menu."));
            return;
        }

        for (int sequenceIndex = 0; sequenceIndex < root.QuestSequence.Count; sequenceIndex++)
        {
            QuestSequence sequence = root.QuestSequence[sequenceIndex];
            using ImRaii.IdDisposable id = ImRaii.PushId(sequenceIndex);
            using ImRaii.TreeNodeDisposable node = ImRaii.TreeNode(
                _LF("Sequence {0}", sequence.Sequence) + $"###Sequence{sequenceIndex}",
                ImGuiTreeNodeFlags.DefaultOpen);
            if (!node)
                continue;

            for (int stepIndex = 0; stepIndex < sequence.Steps.Count; stepIndex++)
            {
                QuestStep step = sequence.Steps[stepIndex];
                bool selected = _session.SelectedSequenceIndex == sequenceIndex
                                && _session.SelectedStepIndex == stepIndex;
                bool current = _questController.CurrentQuest is { } progress && progress.Quest.Id.Equals(_session.QuestId) &&
                               progress.Sequence == sequence.Sequence && progress.Step == stepIndex;
                List<(Vector4 Color, string Text)> problems = StepFormComponent.Problems(step);
                using (ImRaii.PushColor(ImGuiCol.Text, current ? QstTheme.Accent : QstTheme.Amber, current || problems.Count > 0))
                {
                    if (ImGui.Selectable($"{(current ? "> " : "")}{_stepFormComponent.StepLabel(stepIndex, step)}###Step{stepIndex}",
                            selected))
                    {
                        _session.SelectedSequenceIndex = sequenceIndex;
                        _session.SelectedStepIndex = stepIndex;
                    }
                }

                if (ImGui.IsItemHovered() && (current || problems.Count > 0))
                {
                    IEnumerable<string> lines = problems.Select(x => x.Text);
                    if (current)
                        lines = lines.Prepend(_L("The game is on this step."));
                    QstWidgets.Tooltip(string.Join('\n', lines));
                }
            }

            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Plus))
            {
                uint territoryId = sequence.Steps.LastOrDefault()?.TerritoryId
                                   ?? _session.Info?.IssuerLocation.Territory.RowId ?? 0;
                sequence.Steps.Add(new QuestStep(EInteractionType.Interact, null, null, territoryId));
                _session.SelectedSequenceIndex = sequenceIndex;
                _session.SelectedStepIndex = sequence.Steps.Count - 1;
                _session.Dirty = true;
            }

            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("Add a step to this sequence"));

            if (sequence.Steps.Count == 0)
            {
                ImGui.SameLine();
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Trash, QstTheme.Danger))
                {
                    root.QuestSequence.RemoveAt(sequenceIndex);
                    _session.SelectedSequenceIndex = 0;
                    _session.SelectedStepIndex = 0;
                    _session.Dirty = true;
                    return;
                }

                if (ImGui.IsItemHovered())
                    QstWidgets.Tooltip(_L("Remove this empty sequence"));
            }
        }

        ImGui.Spacing();
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Plus, _L("Add Sequence")))
        {
            byte nextSequence = root.QuestSequence
                .Select(x => x.Sequence)
                .Where(x => x < 255)
                .DefaultIfEmpty((byte)0)
                .Max();
            QuestSequence newSequence = new()
            {
                Sequence = (byte)Math.Min(nextSequence + 1, 254),
                Steps = []
            };
            int insertIndex = root.QuestSequence.FindIndex(x => x.Sequence == 255);
            if (insertIndex < 0)
                insertIndex = root.QuestSequence.Count;
            root.QuestSequence.Insert(insertIndex, newSequence);
            _session.Dirty = true;
        }
    }

    private void DrawValidationFooter()
    {
        if (_session.QuestId == null)
            return;

        List<ValidationIssue> issues = _questValidator.GetIssues(_session.QuestId);
        if (issues.Count == 0)
            return;

        if (!QstWidgets.SectionHeader(_L("Validation"), "PathEditorValidation", count: issues.Count))
            return;

        foreach (ValidationIssue issue in issues)
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                if (issue.Severity == EIssueSeverity.Error)
                    ImGui.TextColored(QstTheme.Danger, FontAwesomeIcon.ExclamationTriangle.ToIconString());
                else
                    ImGui.TextColored(QstTheme.Info, FontAwesomeIcon.InfoCircle.ToIconString());
            }

            ImGui.SameLine();
            ImGui.TextWrapped($"{issue.Sequence?.ToString(CultureInfo.InvariantCulture) ?? "-"} / " +
                              $"{issue.Step?.ToString(CultureInfo.InvariantCulture) ?? "-"}: {issue.Description}");
        }
    }

    private void RemoveSavedCopy(ElementId questId)
    {
        int removed = QuestRegistry.RemoveUserPath(questId);
        _chatGui.Print(_LF("Removed {0} saved file(s) for this quest.", removed), CommandHandler.MessageTag, CommandHandler.TagColor);
        _questController.Reload();
        _session.Load(questId);
    }

    private bool Save()
    {
        if (_session.Info == null || _session.WorkingRoot == null || _session.QuestId == null)
            return false;

        (bool success, string message) = QuestRegistry.SaveUserPath(_session.Info, _session.WorkingRoot);
        if (success)
        {
            _chatGui.Print(_LF("Saved quest path to '{0}'", message), CommandHandler.MessageTag,
                CommandHandler.TagColor);
            _questController.Reload();
            _session.Reload();
        }
        else
            _chatGui.PrintError(message, CommandHandler.MessageTag, CommandHandler.TagColor);

        return success;
    }
}
