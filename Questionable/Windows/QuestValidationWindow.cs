using System.Text.Json;
namespace Questionable.Windows;

[RegisterSingleton]
internal sealed class QuestValidationWindow : LWindow
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly QuestData _questData;
    private readonly QuestValidator _questValidator;
    private readonly QuestTooltipComponent _questTooltipComponent;
    private readonly RedoUtil _redoUtil;
    private readonly PathEditorWindow _pathEditorWindow;
    private string _filter = "";

    public QuestValidationWindow(
        QuestValidator questValidator,
        QuestData questData,
        QuestTooltipComponent questTooltipComponent,
        RedoUtil redoUtil,
        PathEditorWindow pathEditorWindow,
        IDalamudPluginInterface pluginInterface)
        : base(_L("Quest Validation") + "###QuestionableValidator")
    {
        _questValidator = questValidator;
        _questData = questData;
        _pluginInterface = pluginInterface;
        _questTooltipComponent = questTooltipComponent;
        _redoUtil = redoUtil;
        _pathEditorWindow = pathEditorWindow;

        Size = new Vector2(600, 200);
        SizeCondition = ImGuiCond.Once;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(600, 200),
        };
    }

    public override void DrawContent()
    {
        if (ImGuiComponentsLocal.IconButton("###QuestValidationCopy", FontAwesomeIcon.Copy))
            ImGui.SetClipboardText(JsonSerializer.Serialize(_questValidator.Issues, JsonOptions.Default));
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Copy the list to the clipboard"));

        ImGui.SameLine();

        ImGui.SetNextItemWidth(-1);
        _ = ImGui.InputTextWithHint("###QuestValidationFilter", _L("Filter quest validation results"), ref _filter, maxLength: 100);

        using ImRaii.TableDisposable table = ImRaii.Table("QuestSelection", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit);
        if (!table)
        {
            ImGui.Text(_L("Not table"));
            return;
        }

        ImGui.TableSetupColumn("");
        ImGui.TableSetupColumn(_L("Quest"));
        ImGui.TableSetupColumn(_L("Seq"));
        ImGui.TableSetupColumn(_L("Step"));
        ImGui.TableSetupColumn(_L("Issue"), ImGuiTableColumnFlags.WidthStretch, 1.0f);
        ImGui.TableHeadersRow();

        int row = 0;
        foreach (ValidationIssue issue in _questValidator.Issues.OrderBy(i => i.Description, StringComparer.OrdinalIgnoreCase))
        {
            string questName = issue.ElementId != null ? $"{issue.ElementId} {_questData.GetQuestInfo(issue.ElementId).Name}" : string.Empty;
            if (!questName.Contains(_filter, StringComparison.OrdinalIgnoreCase) &&
                !issue.Description.Contains(_filter, StringComparison.OrdinalIgnoreCase))
                continue;
            using ImRaii.IdDisposable id = ImRaii.PushId(row++);
            ImGui.TableNextRow();
            if (ImGui.TableNextColumn())
            {
                if (issue.ElementId != null)
                {
                    IQuestInfo quest = _questData.GetQuestInfo(issue.ElementId);
                    bool copy = ImGuiComponentsLocal.IconButton($"###ValidationWindowCopy{quest.QuestId.Value}", FontAwesomeIcon.Copy);
                    if (ImGui.IsItemHovered())
                        QstWidgets.Tooltip(_L("Copy as file name"));
                    if (copy)
                    {
                        string fileName = $"{quest.QuestId}_{quest.SimplifiedName}.json";
                        ImGui.SetClipboardText(fileName);
                    }

                    ImGui.SameLine();
                    bool edit = ImGuiComponentsLocal.IconButton($"###ValidationWindowEdit{quest.QuestId.Value}", FontAwesomeIcon.Edit);
                    bool editExternal = ImGui.IsItemClicked(ImGuiMouseButton.Right);
                    if (ImGui.IsItemHovered())
                        QstWidgets.Tooltip(_L("Left click: Open in Path Editor\nRight click: Open in your default .json text editor"));
                    if (edit)
                        _pathEditorWindow.Open(quest.QuestId);
                    else if (editExternal)
                        QuestRegistry.OpenEditor(quest);

                    RedoIndex redoIndex = _redoUtil.GetChapter(quest.QuestId.Value);
                    if (redoIndex.Index != -1)
                    {
                        ImGui.SameLine();
                        ImGui.TextUnformatted($"#{redoIndex.SimplifiedIndex}");
                    }
                }
            }

            if (ImGui.TableNextColumn())
            {
                if (issue.ElementId != null)
                {
                    ImGui.AlignTextToFramePadding();
                    ImGui.TextUnformatted(questName);
                    if (ImGui.IsItemHovered())
                        _questTooltipComponent.Draw(_questData.GetQuestInfo(issue.ElementId));
                }
            }

            if (ImGui.TableNextColumn())
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(issue.Sequence?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            }

            if (ImGui.TableNextColumn())
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(issue.Step?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            }

            if (ImGui.TableNextColumn())
            {
                ImGui.AlignTextToFramePadding();
                using (_ = _pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                {
                    if (issue.Severity == EIssueSeverity.Error)
                    {
                        using ImRaii.ColorDisposable color = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Danger);
                        ImGui.TextUnformatted(FontAwesomeIcon.ExclamationTriangle.ToIconString());
                    }
                    else
                    {
                        using ImRaii.ColorDisposable color = ImRaii.PushColor(ImGuiCol.Text, QstTheme.Info);
                        ImGui.TextUnformatted(FontAwesomeIcon.InfoCircle.ToIconString());
                    }
                }

                ImGui.SameLine();
                using var wrap = ImRaii.TextWrapPos(0);
                ImGui.TextUnformatted(issue.Description);
            }
        }
    }
}
