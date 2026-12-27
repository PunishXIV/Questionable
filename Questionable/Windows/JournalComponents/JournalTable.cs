namespace Questionable.Windows.JournalComponents;

[RegisterSingleton]
internal sealed class JournalTable(
    QuestRegistry questRegistry,
    QuestFunctions questFunctions,
    UiUtils uiUtils,
    QuestTooltipComponent questTooltipComponent,
    IDalamudPluginInterface pluginInterface,
    QuestJournalUtils questJournalUtils,
    QuestValidator questValidator,
    QuestController questController,
    RedoUtil redoUtil,
    QuestReporter questReporter,
    Configuration configuration)
{
    private bool _repColumn;
    private bool _owned;

    public static EPathSupport GetSupport(bool removed, QuestRoot? root, IReadOnlyCollection<EIssueSeverity> issues,
        bool untested = false)
    {
        if (removed)
            return EPathSupport.Removed;
        if ((root?.Comment ?? "").Contains("FATE", StringComparison.Ordinal))
            return EPathSupport.Fate;
        if (root is not { Disabled: false })
            return EPathSupport.Missing;
        if (issues.Contains(EIssueSeverity.Error))
            return EPathSupport.LoadError;
        if (untested)
            return EPathSupport.Untested;
        return issues.Count > 0 ? EPathSupport.Issues : EPathSupport.Supported;
    }

    public ImRaii.TableDisposable Begin(string id, bool repColumn = false,
        bool pinHeader = false, bool owned = false)
    {
        _repColumn = repColumn;
        _owned = owned;
        ImGuiTableFlags flags = ImGuiTableFlags.NoSavedSettings;
        if (pinHeader)
            flags |= ImGuiTableFlags.ScrollY;
        ImRaii.TableDisposable table = ImRaii.Table(id, repColumn ? 7 : 6, flags, new Vector2(Genesis.Widgets.Available, 0));
        if (!table)
            return table;

        if (pinHeader)
            ImGui.TableSetupScrollFreeze(0, 1);

        float scale = ImGui.GetIO().FontGlobalScale;
        ImGui.TableSetupColumn(_L("Name"), ImGuiTableColumnFlags.NoHide);
        ImGui.TableSetupColumn(_L("Level"), ImGuiTableColumnFlags.WidthFixed, (repColumn ? 38 : 45) * scale);
        ImGui.TableSetupColumn(_L("EXP"), ImGuiTableColumnFlags.WidthFixed, (repColumn ? 66 : 90) * scale);
        ImGui.TableSetupColumn(_L("Gil"), ImGuiTableColumnFlags.WidthFixed, (repColumn ? 48 : 75) * scale);
        if (repColumn)
            ImGui.TableSetupColumn(_L("Reputation"), ImGuiTableColumnFlags.WidthFixed, 70 * scale);
        ImGui.TableSetupColumn(_L("Supported"), ImGuiTableColumnFlags.WidthFixed, (repColumn ? 70 : 100) * scale);
        ImGui.TableSetupColumn(owned ? _L("Owned") : _L("Completed"), ImGuiTableColumnFlags.WidthFixed, (repColumn ? 115 : 125) * scale);
        ImGui.TableHeadersRow();
        return table;
    }

    public static void BeginRow(float height = 0)
    {
        ImGui.TableNextRow(ImGuiTableRowFlags.None, height);
        ImGui.TableNextColumn();
    }

    public WideNameEnd WideName()
    {
        ImGui.TableSetColumnIndex(_repColumn ? 5 : 4);
        float right = ImGui.GetCursorScreenPos().X - ImGui.GetStyle().CellPadding.X;
        ImGui.TableSetColumnIndex(0);

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        ImGui.PushClipRect(drawList.GetClipRectMin(), new Vector2(right, drawList.GetClipRectMax().Y), false);
        return default;
    }

    internal readonly struct WideNameEnd : IDisposable
    {
        public void Dispose() => ImGui.PopClipRect();
    }

    public void Counts(int supported, int total, int completed, int obtainable)
    {
        SupportedCell();
        DrawCount(supported, total);
        ImGui.TableNextColumn();
        DrawCount(completed, obtainable);
    }

    public void SupportedCell()
    {
        for (int i = _repColumn ? 5 : 4; i > 0; --i)
            ImGui.TableNextColumn();
    }

    public void QuestRow(IQuestInfo questInfo, string source, string? label = null, bool? unlocked = null)
    {
        // Every row needs the same height, or the list jumps while scrolling past skipped rows.
        float height = MathF.Ceiling(ImGui.GetTextLineHeightWithSpacing()) + 1 + ImGui.GetStyle().CellPadding.Y * 2;
        BeginRow(height);
        if (!ImGui.IsRectVisible(new Vector2(1, height)))
            return;

        questRegistry.TryGetQuest(questInfo.QuestId, out Quest? quest);
        EReportState state = quest != null ? questReporter.StatusFor(quest).State : EReportState.Unknown;
        using (ImRaii.PushColor(ImGuiCol.Text, ReportUi.Color(state), state != EReportState.Unknown))
            ImGui.TreeNodeEx(label ?? GetName(questInfo, quest),
                ImGuiTreeNodeFlags.Leaf | ImGuiTreeNodeFlags.NoTreePushOnOpen | ImGuiTreeNodeFlags.SpanFullWidth);
        if (ImGui.IsItemHovered())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            DrawTooltip(questInfo, label != null, _owned ? unlocked : null);
        }

        if (ImGui.IsItemClicked() && questInfo is QuestInfo)
            questJournalUtils.MoveToIssuer(questInfo);

        questJournalUtils.ShowContextMenu(questInfo, quest, source);
        DrawPriorityMarker(quest);

        QuestInfo? info = questInfo as QuestInfo;
        ImGui.TableNextColumn();
        if (info != null)
            ImGui.TextUnformatted(info.Level.ToString(CultureInfo.CurrentCulture));
        ImGui.TableNextColumn();
        if (info is { Experience: > 0 })
            ImGui.TextUnformatted(info.Experience.ToString("N0", CultureInfo.CurrentCulture));
        ImGui.TableNextColumn();
        if (info is { Gil: > 0 })
            ImGui.TextUnformatted(info.Gil.ToString("N0", CultureInfo.CurrentCulture));

        if (_repColumn)
        {
            ImGui.TableNextColumn();
            if (questInfo is QuestInfo { SocietyRepValue: > 0 } society)
                ImGui.TextUnformatted($"+{society.SocietyRepValue}");
        }

        ImGui.TableNextColumn();
        DrawSupport(questInfo, quest);
        ImGui.TableNextColumn();
        DrawCompletion(questInfo, unlocked);
    }

    internal static void DrawCount(int count, int total)
    {
        string widest = 9999.ToString(CultureInfo.CurrentCulture);
        using var monoFont = ImRaii.PushFont(UiBuilder.MonoFont);

        if (total == 0)
            ImGui.TextColored(QstTheme.TextMuted, $"{" ".PadLeft(widest.Length)} - {" ".PadRight(widest.Length)}");
        else if (count == 0)
        {
            ImGui.TextUnformatted($"{"-".PadLeft(widest.Length)} / {total.ToString(CultureInfo.CurrentCulture).PadRight(widest.Length)}?");
        }
        else
        {
            string text =
                $"{count.ToString(CultureInfo.CurrentCulture).PadLeft(widest.Length)} / {total.ToString(CultureInfo.CurrentCulture).PadRight(widest.Length)}";
            if (count == total)
                ImGui.TextColored(QstTheme.Success, text);
            else
                ImGui.TextUnformatted(text);
        }
    }

    private string GetName(IQuestInfo questInfo, Quest? quest)
    {
        string name = $"{questInfo.Name} ({questInfo.QuestId})";
        if (quest is { Id: QuestId } && redoUtil.GetChapter(quest.Id.Value) is { Index: 0 } redoIndex)
            name = string.Create(CultureInfo.CurrentCulture, $"{name}   ({redoIndex.Chapter.ChapterName})");
        return name;
    }

    private void DrawTooltip(IQuestInfo questInfo, bool reward, bool? owned)
    {
        if (!reward)
        {
            questTooltipComponent.Draw(questInfo);
            return;
        }

        using ImRaii.TooltipDisposable tooltip = ImRaii.Tooltip();
        if (owned is { } isOwned)
            ImGui.Text(isOwned ? _L("You own this.") : _L("You don't own this yet. Items from the quest count once used."));
        ImGui.Text(_LF("Obtained from: {0}", questInfo.Name));
        using (ImRaii.PushIndent())
            questTooltipComponent.DrawInner(questInfo, showItemRewards: false);
    }

    private void DrawPriorityMarker(Quest? quest)
    {
        if (quest == null)
            return;

        bool acceptOnly = questController.PriorityManager.IsAcceptOnly(quest.Id);
        if (!acceptOnly && !questController.PriorityManager.Contains(quest))
            return;

        bool accepted = acceptOnly && questFunctions.IsQuestAccepted(quest.Id);
        ImGui.SameLine();
        using (pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
            ImGui.TextColored(
                acceptOnly ? (accepted ? QstTheme.Success : QstTheme.Accent) : QstTheme.Amber,
                (acceptOnly ? FontAwesomeIcon.Inbox : FontAwesomeIcon.AngleDoubleUp).ToIconString());
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(acceptOnly
                ? (accepted ? _L("Accepted; completion follows the normal quest order.") : _L("Accept only: Questionable picks this quest up but doesn't do it. It's accepted before any other quest here is completed."))
                : _L("This quest is in Priority Quests."));
    }

    private void DrawSupport(IQuestInfo questInfo, Quest? quest)
    {
        float spacing;
        using (pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
            spacing = ImGui.GetColumnWidth() / 2 - ImGui.CalcTextSize(FontAwesomeIcon.Check.ToIconString()).X;
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + spacing);

        string defaultReason = _L("<no reason specified>");
        string reason = quest != null ? (quest.Root.Comment ?? defaultReason).Split('\n', 2)[0] : defaultReason;
        string addendum = !reason.Equals(defaultReason, StringComparison.Ordinal) ? "\n" + _LF("Reason: {0}", reason) : "";

        List<EIssueSeverity> issues = quest is { Root.Disabled: false }
            ? [.. questValidator.GetIssues(quest.Id).Select(x => x.Severity)]
            : [];
        switch (GetSupport(QuestFunctions.IsQuestRemoved(questInfo.QuestId), quest?.Root, issues, quest?.Source == Quest.ESource.GameData))
        {
            case EPathSupport.Removed:
                if (uiUtils.ChecklistItem("", QstTheme.TextMuted, FontAwesomeIcon.Minus))
                    QstWidgets.Tooltip(_L("This quest is not available.") + addendum);
                break;
            case EPathSupport.Fate:
                if (uiUtils.ChecklistItem("", QstTheme.Accent, FontAwesomeIcon.ExclamationTriangle))
                    QstWidgets.Tooltip(_L("This quest requires completing a FATE.") + addendum);
                break;
            case EPathSupport.LoadError:
                if (uiUtils.ChecklistItem("", QstTheme.Danger, FontAwesomeIcon.ExclamationTriangle))
                    QstWidgets.Tooltip(_L("This quest could not be loaded.") + addendum);
                break;
            case EPathSupport.Issues:
                if (uiUtils.ChecklistItem("", QstTheme.Info, FontAwesomeIcon.InfoCircle))
                    QstWidgets.Tooltip(_L("This quest had validation issues.") + addendum);
                break;
            case EPathSupport.Untested:
                if (uiUtils.ChecklistItem("", QstTheme.Amber, FontAwesomeIcon.Flask))
                    QstWidgets.Tooltip(_L("This quest has no path. Questionable reads its steps from the game, which nobody has tested yet.") + addendum);
                break;
            case EPathSupport.Supported:
                if (uiUtils.ChecklistItem("", complete: true))
                    QstWidgets.Tooltip(_L("This quest is supported.") + addendum);
                break;
            default:
                if (uiUtils.ChecklistItem("", complete: false))
                    QstWidgets.Tooltip(_L("This quest isn't supported yet.") + addendum);
                break;
        }

        if (configuration.Stop.QuestsToStopWhenAccepted.Contains(questInfo.QuestId) ||
            configuration.Stop.QuestsToStopAfter.Contains(questInfo.QuestId))
        {
            ImGui.SameLine();
            using (pluginInterface.UiBuilder.IconFontFixedWidthHandle.Push())
                ImGui.TextColored(QstTheme.Amber, FontAwesomeIcon.StopCircle.ToIconString());
            if (ImGui.IsItemHovered())
                QstWidgets.Tooltip(_L("This quest is on the Stopping page."));
        }
    }

    private void DrawCompletion(IQuestInfo questInfo, bool? unlocked)
    {
        if (unlocked is { } done)
        {
            if (uiUtils.ChecklistItem("", done))
                QstWidgets.Tooltip(done ? _L("Unlocked") : _L("Not unlocked yet"));
            return;
        }

        (Vector4 color, FontAwesomeIcon icon, string text) = uiUtils.GetQuestStyle(questInfo.QuestId);
        uint? iconOverride = questInfo is QuestInfo info ? QuestJournalUtils.GetIconOverride(info, icon) : null;
        if (uiUtils.ChecklistItem(text.Split(':')[0], color, icon, iconOverride: iconOverride))
            QstWidgets.Tooltip(text);
    }
}
