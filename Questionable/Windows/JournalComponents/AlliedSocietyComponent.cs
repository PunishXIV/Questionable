using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.Game;
using Genesis;
namespace Questionable.Windows.JournalComponents;

[RegisterSingleton]
internal sealed class AlliedSocietyComponent
(
    QuestFunctions questFunctions,
    QuestController questController,
    AlliedSocietyQuestFunctions alliedSocietyFunctions,
    QuestData questData,
    QuestRegistry questRegistry,
    JournalTable journalTable,
    Configuration configuration,
    DailiesController dailiesController,
    QuestReporter questReporter,
    IDalamudPluginInterface pluginInterface)
{
    private readonly Dictionary<EAlliedSociety, EType?> _types = [];
    private readonly DragOrder<EAlliedSociety> _dailiesDrag = new();
    private DailiesPlan.Outlook? _preview;
    private Dictionary<EAlliedSociety, string> _previewReasons = [];
    uint _needsAttention;
    uint _incomplete;

    internal enum EType
    {
        Combat,
        Crafting,
        Gathering,
        CraftingAndGathering,
    }
    public void Draw()
    {
        bool debug = configuration.Advanced.Debug;
        bool addPending = debug && DrawTesterTools();

        float width = (Widgets.Available - Widgets.CardGap) / 2f;
        Widgets.CardRow("Dailies", (width, false, () => DrawToday(debug)), (width, false, DrawOrder));
        DrawPreview();

        _needsAttention = 0;
        _incomplete = 0;

        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Allied Societies"));
        foreach (EAlliedSociety alliedSociety in alliedSocietyFunctions.GetAlliedSocieties())
            DrawSociety(alliedSociety, addPending, debug);
    }

    private void DrawToday(bool debug)
    {
        ImGui.TextColored(QstTheme.TextMuted, _L("Today"));
        ImGui.Spacing();

        uint allowances;
        unsafe
        {
            allowances = QuestManager.Instance()->GetBeastTribeAllowance();
        }

        ImGui.TextUnformatted(_LF("Allowances: {0}/12", allowances));
        if (_incomplete > 0)
        {
            ImGuiComponents.HelpMarker(_L("Quests marked with yellow have not been completed once yet on this character."),
                                       FontAwesomeIcon.InfoCircle, QstTheme.Amber);
        }

        if (debug && _needsAttention > 0)
        {
            ImGuiComponents.HelpMarker(_L("Societies needing tests: reported issues, old or insufficient reports, unreported paths, or missing paths. Hover a society for details. Unavailable reports do not add quests to the testing queue."),
                                       FontAwesomeIcon.InfoCircle, QstTheme.Accent);
            string attention = _LF("Needs attention: {0}", _needsAttention);
            QstWidgets.SameLineIfFits(ImGui.CalcTextSize(attention).X);
            ImGui.TextUnformatted(attention);
        }

        QstWidgets.ThinProgressBar(allowances / 12f, QstTheme.Accent);
        ImGui.Spacing();

        List<EAlliedSociety> societies = configuration.Dailies.Societies;
        string previewLabel = _preview == null ? _L("Preview") : _L("Hide preview");
        float preview = ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Eye, previewLabel);
        using (ImRaii.Disabled(societies.Count == 0 || !dailiesController.CanStart))
        {
            if (QstWidgets.BigButton(FontAwesomeIcon.Play, _L("Do dailies"), Widgets.Available - preview - ImGui.GetStyle().ItemSpacing.X))
                dailiesController.Start();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(societies.Count == 0
                ? _L("Tick the societies to include with the box in front of their name.")
                : _L("Does today's dailies for the ticked societies. Higher on the list gets your allowances first; unlocks and rank-ups go first.") +
                  "\n" + _L("A Realm Reborn societies take only as many as the number next to them."));

        ImGui.SameLine();
        using (ImRaii.Disabled(societies.Count == 0))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Eye, previewLabel))
            {
                _previewReasons = [];
                _preview = _preview == null ? dailiesController.Preview(societies, _previewReasons) : null;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Shows what Do dailies would do right now, without starting it."));
    }

    private void DrawOrder()
    {
        ImGui.TextColored(QstTheme.TextMuted, _L("Order"));
        ImGui.Spacing();

        List<EAlliedSociety> societies = configuration.Dailies.Societies;
        if (societies.Count == 0)
            ImGui.TextColored(QstTheme.TextMuted, _L("Tick the societies to include with the box in front of their name."));

        using ImRaii.DisabledDisposable disabled = ImRaii.Disabled(questController.IsRunning);
        for (int i = 0; i < societies.Count; i++)
        {
            _dailiesDrag.Handle(societies[i], enabled: societies.Count > 1);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted($"{i + 1}. {UiUtils.SocietyName(societies[i])}");
        }

        if (_dailiesDrag.End(societies))
            pluginInterface.SavePluginConfig(configuration);
    }

    private void DrawPreview()
    {
        if (_preview is not { } preview)
            return;

        using var card = QstWidgets.TitledCard(_L("Do dailies preview"));
        if (preview.StopReason != null)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.Amber))
                ImGui.TextWrapped(preview.StopReason);
        }

        DrawPreviewList(_L("Unlocks and rank-ups"), preview.RankUps);
        DrawPreviewList(_L("Dailies it would take"), preview.Dailies);
        using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted))
        {
            foreach ((QuestId id, string reason) in preview.Unfinished.Concat(preview.NotAccepted))
                ImGui.TextWrapped(_LF("Not accepted - {0}: {1}", questData.GetQuestInfo(id).Name, reason));
            foreach ((EAlliedSociety society, string reason) in _previewReasons)
                ImGui.TextWrapped(_LF("{0}: {1}", UiUtils.SocietyName(society), reason));
            if (preview.StopReason == null && preview.RankUps.Count == 0 && preview.Dailies.Count == 0 &&
                preview.Unfinished.Count == 0 && preview.NotAccepted.Count == 0 && _previewReasons.Count == 0)
                ImGui.TextUnformatted(_L("Nothing to do right now."));
        }
    }

    private void DrawPreviewList(string title, List<QuestId> ids)
    {
        if (ids.Count == 0)
            return;

        ImGui.TextUnformatted(title);
        for (int i = 0; i < ids.Count; i++)
            ImGui.TextUnformatted($"  {i + 1}. {questData.GetQuestInfo(ids[i]).Name}");
    }

    internal static Vector4? HeaderColor(bool debug, bool showReports, bool missing, EReportState state, bool incomplete) =>
        debug && missing && state != EReportState.Problems ? QstTheme.Accent :
        showReports && state != EReportState.Unknown ? ReportUi.Color(state) :
        incomplete ? QstTheme.Amber : null;

    private void DrawDailyCheckbox(EAlliedSociety alliedSociety)
    {
        using var disabled = ImRaii.Disabled(questController.IsRunning);
        List<EAlliedSociety> societies = configuration.Dailies.Societies;
        bool ticked = societies.Contains(alliedSociety);
        if (ImGui.Checkbox($"##Dailies{(int)alliedSociety}", ref ticked))
        {
            if (ticked)
                societies.Add(alliedSociety);
            else
                societies.RemoveAll(x => x == alliedSociety);
            pluginInterface.SavePluginConfig(configuration);
        }

        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Include in Do dailies"));
    }

    private void DrawDailyLimit(EAlliedSociety alliedSociety, float width)
    {
        using var disabled = ImRaii.Disabled(questController.IsRunning);
        Dictionary<EAlliedSociety, int> limits = configuration.Dailies.ArrLimits;
        int limit = limits.GetValueOrDefault(alliedSociety, DailiesController.ArrDailies);
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputInt($"##DailyLimit{(int)alliedSociety}", ref limit, 1))
        {
            limits[alliedSociety] = Math.Clamp(limit, 1, 12);
            pluginInterface.SavePluginConfig(configuration);
        }

        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("How many of this society's dailies Do dailies takes per run, highest rank first. A Realm Reborn societies offer three per rank."));
    }

    private bool DrawTesterTools()
    {
        bool addPending = false;
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Plus, _L("Add for testing")))
            addPending = true;
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Adds quests from expanded categories that need testing to Priority Quests, including unreported paths once reports have loaded."));
        ImGui.SameLine();

        bool preventQuestCompletion = configuration.Advanced.PreventQuestCompletion;
        bool abandonBeforeComplete = configuration.Advanced.AbandonQuestBeforeCompletion;
        bool removeWhenAbandoned = configuration.Advanced.RemoveFromPriorityWhenAbandoned;
        bool runCommandAfterStop = configuration.Stop.RunCommandAfterStop;
        using (QstWidgets.SegmentGroup(preventQuestCompletion || runCommandAfterStop, 4))
        {
            if (QstWidgets.SegmentToggle(FontAwesomeIcon.Stop, preventQuestCompletion,
                    _L("Prevent quest completion: on"), _L("Prevent quest completion: off")))
            {
                configuration.Advanced.PreventQuestCompletion = !preventQuestCompletion;
                pluginInterface.SavePluginConfig(configuration);
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(!preventQuestCompletion))
            {
                if (QstWidgets.SegmentToggle(FontAwesomeIcon.SignOutAlt, abandonBeforeComplete,
                        _L("Abandon quest before completion: on"), _L("Abandon quest before completion: off")))
                {
                    configuration.Advanced.AbandonQuestBeforeCompletion = !abandonBeforeComplete;
                    pluginInterface.SavePluginConfig(configuration);
                }
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(!preventQuestCompletion || !abandonBeforeComplete))
            {
                if (QstWidgets.SegmentToggle(FontAwesomeIcon.MinusCircle, removeWhenAbandoned,
                        _L("Remove from Priority Quests when abandoned: on"), _L("Remove from Priority Quests when abandoned: off")))
                {
                    configuration.Advanced.RemoveFromPriorityWhenAbandoned = !removeWhenAbandoned;
                    pluginInterface.SavePluginConfig(configuration);
                }
            }

            ImGui.SameLine();
            if (QstWidgets.SegmentToggle(FontAwesomeIcon.Terminal, runCommandAfterStop,
                    _L("Run commands (Stopping page): on"), _L("Run commands (Stopping page): off")))
            {
                configuration.Stop.RunCommandAfterStop = !runCommandAfterStop;
                pluginInterface.SavePluginConfig(configuration);
            }
        }

        return addPending;
    }

    private void DrawSociety(EAlliedSociety alliedSociety, bool addPending, bool debug)
    {
        List<IQuestInfo> quests = alliedSocietyFunctions.GetAvailableQuests(alliedSociety)
            .Select(x => questData.GetQuestInfo(x))
            .ToList();
        (EAlliedSocietyRank rank, ushort currentRep, ushort neededRep) = questFunctions.GetRankAndReputation(alliedSociety);

        List<(string Name, ReportStatus Status)> reports = [];
        List<string> missing = [];
        foreach (IQuestInfo info in quests.Where(x => x.QuestId.Value != 1569))
        {
            if (!questRegistry.TryGetQuest(info.QuestId, out Quest? path) ||
                (path.Root.Disabled && path.Root.Comment == null))
                missing.Add(info.Name);
            else if (!path.Root.Disabled && !(path.Root.Comment ?? "").Contains("FATE", StringComparison.Ordinal))
                reports.Add((info.Name, questReporter.StatusFor(path)));
        }
        ReportStatus group = ReportStatus.Worst(reports.Select(x => x.Status));
        if (missing.Count > 0 || reports.Any(x => x.Status.NeedsAttention))
            _needsAttention++;

        bool incomplete = quests.Any(x => !questFunctions.IsQuestComplete(x.QuestId));
        if (incomplete)
            _incomplete++;
        Vector4? color = HeaderColor(debug, configuration.Reports.ShowCounts, missing.Count > 0, group.State, incomplete);

        DrawDailyCheckbox(alliedSociety);
        ImGui.SameLine();
        float spacing = ImGui.GetStyle().ItemSpacing.X;
        float limitWidth = DailiesController.IsArr(alliedSociety) ? 90f * ImGuiHelpers.GlobalScale : 0f;
        bool isOpen;
        bool hovered;
        using (ImRaii.Disabled(quests.Count == 0))
        {
            (isOpen, hovered) = DrawSocietyRow(alliedSociety, color ?? QstTheme.Text, rank, currentRep, neededRep,
                Widgets.Available, limitWidth > 0f ? limitWidth + spacing : 0f);
        }

        if (limitWidth > 0f)
        {
            ImGui.SameLine();
            DrawDailyLimit(alliedSociety, limitWidth);
        }

        if (hovered && (debug ? reports.Count > 0 || missing.Count > 0 : configuration.Reports.ShowCounts && group.State != EReportState.Unknown))
        {
            string details = ReportUi.GroupDescription(reports);
            if (debug && missing.Count > 0)
                details += "\n" + _LF("Missing or disabled paths: {0}", string.Join(", ", missing));
            QstWidgets.Tooltip(details);
        }

        if (!isOpen || quests.Count == 0)
            return;

        using ImRaii.TableDisposable table = journalTable.Begin(string.Create(CultureInfo.InvariantCulture, $"AlliedSociety{(int)alliedSociety}"),
            repColumn: neededRep != 0);
        if (!table)
            return;

        if (alliedSociety <= EAlliedSociety.Ixal)
        {
            for (byte i = 1; i <= 8; ++i)
            {
                List<IQuestInfo> questsByRank = quests.Where(quest => (byte)((QuestInfo)quest).AlliedSocietyRank == i && !quest.QuestId.Value.Equals(1569)).ToList();
                if (questsByRank.Count == 0)
                    continue;

                JournalTable.BeginRow();
                ImGui.Text(UiUtils.RankName((EAlliedSocietyRank)i));
                foreach (IQuestInfo quest in questsByRank)
                    DrawQuest(quest, addPending);
            }
        }
        else
        {
            foreach (IQuestInfo quest in quests)
                DrawQuest(quest, addPending);
        }
    }

    private (bool Open, bool Hovered) DrawSocietyRow(EAlliedSociety society, Vector4 color, EAlliedSocietyRank rank, ushort currentRep,
        ushort neededRep, float width, float reserved)
    {
        float scale = ImGuiHelpers.GlobalScale;
        ImGuiStoragePtr storage = ImGui.GetStateStorage();
        string id = string.Create(CultureInfo.InvariantCulture, $"##AlliedSociety{(int)society}");
        uint key = ImGui.GetID(id);
        bool open = storage.GetBool(key, false);
        Vector2 size = new(width - reserved, ImGui.GetFrameHeight());
        Vector2 pos = ImGui.GetCursorScreenPos();
        if (ImGui.InvisibleButton(id, size))
        {
            open = !open;
            storage.SetBool(key, open);
        }

        bool hovered = ImGui.IsItemHovered();
        Vector2 after = ImGui.GetCursorScreenPos();
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        if (open || hovered)
            drawList.AddRectFilled(pos, pos + size, ImGui.GetColorU32(open ? QstTheme.AccentSoft : QstTheme.CardHovered), 6f * scale);

        float textTop = pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2f;
        uint muted = ImGui.GetColorU32(QstTheme.TextMuted);
        using (ImRaii.PushFont(UiBuilder.IconFont))
            drawList.AddText(new Vector2(pos.X + 6f * scale, textTop), muted,
                (open ? FontAwesomeIcon.AngleDown : FontAwesomeIcon.AngleRight).ToIconString());
        drawList.AddText(new Vector2(pos.X + 24f * scale, textTop), ImGui.GetColorU32(color), UiUtils.SocietyName(society));

        if (TypeName(society) is { } type)
        {
            ImGui.SetCursorScreenPos(new Vector2(pos.X + width * 0.25f, pos.Y + (size.Y - ImGui.GetTextLineHeight()) / 2f - 2f * scale));
            QstWidgets.Chip(type, QstTheme.TextMuted);
        }

        float left = pos.X + width * 0.58f;
        float right = pos.X + size.X - 8f * scale;
        bool unlocked = rank != EAlliedSocietyRank.None;
        drawList.AddText(new Vector2(left, pos.Y), muted, unlocked ? UiUtils.RankName(rank) : _L("Not unlocked yet"));
        if (neededRep != 0)
        {
            string rep = string.Create(CultureInfo.CurrentCulture, $"{currentRep:N0}/{neededRep:N0}");
            drawList.AddText(new Vector2(right - ImGui.CalcTextSize(rep).X, pos.Y), muted, rep);
        }

        ImGui.SetCursorScreenPos(new Vector2(left, pos.Y + size.Y - 6f * scale));
        bool full = unlocked && (neededRep == 0 || currentRep >= neededRep);
        Widgets.Bar(full ? 1f : neededRep == 0 ? 0f : (float)currentRep / neededRep, right - left, full ? QstTheme.Success : QstTheme.Accent);

        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(size);
        ImGui.SetCursorScreenPos(after);
        return (open, hovered);
    }

    private string? TypeName(EAlliedSociety society)
    {
        if (!_types.TryGetValue(society, out EType? type))
        {
            List<QuestInfo> quests = questData.GetAllByAlliedSociety(society);
            List<QuestInfo> dailies = quests.Where(x => x.IsRepeatable).ToList();
            type = GetSocietyType((dailies.Count > 0 ? dailies : quests)
                .Where(x => x.ClassJobs.Count > 0)
                .Select(x => (x.ClassJobs.Any(y => !y.IsCrafter() && !y.IsGatherer()),
                    x.ClassJobs.Any(y => y.IsCrafter()), x.ClassJobs.Any(y => y.IsGatherer()))));
            _types[society] = type;
        }

        return type switch
        {
            EType.Combat => _L("Combat"),
            EType.Crafting => _L("Crafting"),
            EType.Gathering => _L("Gathering"),
            EType.CraftingAndGathering => _L("Crafting & Gathering"),
            _ => null,
        };
    }

    internal static EType? GetSocietyType(IEnumerable<(bool Combat, bool Crafter, bool Gatherer)> quests)
    {
        int combat = 0, crafting = 0, gathering = 0, mixed = 0;
        foreach ((bool anyCombat, bool crafter, bool gatherer) in quests)
        {
            if (anyCombat)
                ++combat;
            else if (crafter && gatherer)
                ++mixed;
            else if (crafter)
                ++crafting;
            else if (gatherer)
                ++gathering;
        }

        if (combat + crafting + gathering + mixed == 0)
            return null;
        if (combat >= crafting + gathering + mixed)
            return EType.Combat;
        if (mixed > 0 || (crafting > 0 && gathering > 0))
            return EType.CraftingAndGathering;
        return crafting > 0 ? EType.Crafting : EType.Gathering;
    }

    private void DrawQuest(IQuestInfo questInfo, bool addPending)
    {
        journalTable.QuestRow(questInfo, nameof(AlliedSocietyComponent));
        if (addPending && questRegistry.TryGetQuest(questInfo.QuestId, out Quest? quest) &&
            questReporter.StatusFor(quest).NeedsAttention)
            questController.PriorityManager.Add(questInfo.QuestId);
    }
}
