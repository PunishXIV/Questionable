using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Addon = Lumina.Excel.Sheets.Addon;
using static Questionable.Domain.QuestInfo;
namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class QuestTooltipComponent
(
    QuestRegistry questRegistry,
    QuestData questData,
    TerritoryData territoryData,
    QuestFunctions questFunctions,
    UiUtils uiUtils,
    RedoUtil redoUtil,
    Configuration configuration,
    QuestReporter questReporter)
{

    private void DrawEntry(IQuestInfo entry)
    {
        (Vector4 color, FontAwesomeIcon _, string status) = uiUtils.GetQuestStyle(entry.QuestId);
        ImGui.Text(entry.Name);
        ImGui.TextColored(color, status);
        if (entry is AetherCurrentZoneInfo zone)
        {
            int attuned = zone.CurrentIds.Count - questFunctions.GetMissingAetherCurrents((AetherCurrentId)zone.QuestId).Count;
            ImGui.Text(_LF("Field aether currents attuned: {0}/{1}", attuned, zone.CurrentIds.Count));
        }
    }

    public void Draw(IQuestInfo questInfo)
    {
        using ImRaii.TooltipDisposable tooltip = ImRaii.Tooltip();
        DrawInner(questInfo, showItemRewards: true);
    }

    public void DrawInner(IQuestInfo questInfo, bool showItemRewards)
    {
        if (questInfo is not QuestInfo info)
        {
            DrawEntry(questInfo);
            return;
        }

        unsafe
        {
            string levelText = $"{SeIconChar.LevelEn.ToIconString()}{questInfo.Level}";
            if (PlayerState.Instance()->CurrentLevel < questInfo.Level)
                ImGui.TextColored(QstTheme.Danger, levelText);
            else
                ImGui.Text(levelText);
        }
        ImGui.SameLine();

        (Vector4 color, FontAwesomeIcon _, string tooltipText) = uiUtils.GetQuestStyle(questInfo.QuestId);
        ImGui.TextColored(color, tooltipText);
        ImGui.SameLine();
        ImGui.TextUnformatted($"#{questInfo.QuestId}");

        if (questInfo.Patch != null)
        {
            ImGui.SameLine();
            ImGui.Text(questInfo.Patch);
        }

        if (info is QuestInfo { IsSeasonalEvent: true })
        {
            ImGui.SameLine();
            ImGui.TextUnformatted(_L("Event"));
        }

        if (questInfo.IsRepeatable && !string.Equals(tooltipText, _L("Repeatable"), StringComparison.Ordinal))
        {
            ImGui.SameLine();
            ImGui.TextUnformatted(_L("Repeatable"));
        }

        if (info is QuestInfo { CompletesInstantly: true })
        {
            ImGui.SameLine();
            ImGui.TextUnformatted(_L("Instant"));
        }

        if (questRegistry.TryGetQuest(questInfo.QuestId, out Quest? quest))
        {
            if (quest.Root.Disabled)
            {
                ImGui.SameLine();
                ImGui.TextColored(QstTheme.Danger, _L("Disabled"));
            }

            if (quest.Root.Author.Count == 1)
                ImGui.Text(_LF("Author: {0}", quest.Root.Author[0]));
            else if (quest.Root.Author.Count > 1)
                ImGui.Text(_LF("Authors: {0}", string.Join(", ", quest.Root.Author)));

            if (quest.Root.Comment != null)
                ImGui.Text(_LF("Comment: {0}", quest.Root.Comment));

            RedoIndex redoIndex = redoUtil.GetChapter(quest.Id.Value);
            if (redoIndex.Index != -1)
                ImGui.Text(_LF("NG+: {0}", redoIndex));

            ReportStatus status = questReporter.StatusFor(quest);
            if (status.State != EReportState.Unknown)
            {
                using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35);
                ImGui.TextColored(ReportUi.Color(status), ReportUi.Description(status));
            }
        }
        else
        {
            ImGui.SameLine();
            ImGui.TextColored(QstTheme.Danger, _L("No quest path"));
            ImGui.Text($"{info.IssuerLocation.Territory.PlaceName.Value.Name}");
        }

        const int DoWDoM = 1080;
        const int DoHDoL = 1081;
        string category = info.ClassJobCategory switch
        {
            _ when info.ClassJobCategory.RowId.Equals(34) => _T<Addon>(DoWDoM),
            _ when info.ClassJobCategory.RowId.Equals(35) => _T<Addon>(DoHDoL),
            _ when info.ClassJobCategory.RowId.Equals(142) => _T<Addon>(DoWDoM),
            _ => info.ClassJobCategory.Name.ToMacroString(),
        };
        ImGui.Text(_LF("Job: {0}", category));

        if (questInfo.AlliedSociety != EAlliedSociety.None)
            ImGui.Text(_LF("Society: {0}", UiUtils.SocietyName(questInfo.AlliedSociety)));

        if (info.AlliedSocietyRank != EAlliedSocietyRank.None)
            ImGui.Text(info.NeedsFullReputation
                ? _LF("Rank: {0} (maxed)", UiUtils.RankName(info.AlliedSocietyRank))
                : _LF("Rank: {0}", UiUtils.RankName(info.AlliedSocietyRank)));

        DrawQuestUnlocks(questInfo, 0, showItemRewards);
    }

    private readonly HashSet<IQuestInfo> _shown = [];
    private IQuestInfo _rootQuest = null!;
    private void DrawQuestUnlocks(IQuestInfo questInfo, int depth, bool showItemRewards)
    {
        if (depth == 0)
        {
            _shown.Clear();
            _rootQuest = questInfo;
            if (!questFunctions.prereqCache.ContainsKey(_rootQuest.QuestId.Value))
            {
                questFunctions.prereqCache[_rootQuest.QuestId.Value] = [];
                questFunctions.PopulatePrereqCache(_rootQuest.QuestId.Value, _rootQuest);
            }
        }
        if (depth >= 20)
            return;

        if (depth != 0 && questInfo.IsMainScenarioQuest)
            return;

        if (depth > 0)
            ImGui.Indent();

        if (questInfo.PreviousQuests.Count > 0)
        {
            if (depth == 0)
                ImGui.Separator();

            if (questInfo.PreviousQuests.Count > 1 && depth < 10)
            {
                if (questInfo.PreviousQuestJoin == EQuestJoin.All && questInfo.PreviousQuests.Count > 2)
                    ImGui.Text(_L("Requires all:"));
                else if (questInfo.PreviousQuestJoin == EQuestJoin.AtLeastOne)
                    ImGui.Text(_L("Requires:"));
            }

            foreach (PreviousQuestInfo previous in questInfo.PreviousQuests)
            {
                if (questData.TryGetQuestInfo(previous.QuestId, out IQuestInfo? previousInfo))
                {
                    questFunctions.prereqCache[_rootQuest.QuestId.Value].Add(previousInfo);
                    (Vector4 iconColor, FontAwesomeIcon icon, string _) = uiUtils.GetQuestStyle(previous.QuestId);
                    if (!questRegistry.IsKnownQuest(previousInfo.QuestId))
                        iconColor = QstTheme.TextMuted;

                    if (!_shown.Contains(previousInfo))
                    {
                        uiUtils.ChecklistItem(
                            FormatName(previousInfo,
                                questFunctions.IsQuestComplete(previous.QuestId) ? byte.MinValue : previous.Sequence), iconColor, icon);
                        _shown.Add(previousInfo);
                    }

                    if (previousInfo is QuestInfo previousQuest && (depth <= 2 || icon != FontAwesomeIcon.Check))
                        DrawQuestUnlocks(previousQuest, depth + 1, showItemRewards: false);
                }
                else
                {
                    using ImRaii.DisabledDisposable _ = ImRaii.Disabled();
                    uiUtils.ChecklistItem(_LF("Unknown quest ({0})", previous.QuestId), QstTheme.TextMuted,
                        FontAwesomeIcon.Question);
                }
            }
        }

        if (questInfo is QuestInfo actualQuestInfo)
        {
            if (actualQuestInfo.MoogleDeliveryLevel > 0 || actualQuestInfo.IsMoogleDeliveryQuest)
                ImGui.Text(_LF("Requires carrier level {0}", actualQuestInfo.MoogleDeliveryLevel));


            if (depth == 0 && actualQuestInfo.QuestLocks.Count > 0)
            {
                ImGui.Separator();
                if (actualQuestInfo.QuestLocks.Count > 1)
                {
                    if (actualQuestInfo.QuestLockJoin == EQuestJoin.All)
                        ImGui.Text(_L("Blocked once all of these are completed:"));
                    else if (actualQuestInfo.QuestLockJoin == EQuestJoin.AtLeastOne)
                        ImGui.Text(_L("Blocked once any of these is completed:"));
                }
                else
                    ImGui.Text(_L("Blocked once this is completed:"));

                foreach (QuestId lockId in actualQuestInfo.QuestLocks)
                {
                    IQuestInfo lockInfo = questData.GetQuestInfo(lockId);
                    (Vector4 iconColor, FontAwesomeIcon icon, string _) = uiUtils.GetQuestStyle(lockId);
                    if (!questRegistry.IsKnownQuest(lockInfo.QuestId))
                        iconColor = QstTheme.TextMuted;

                    uiUtils.ChecklistItem(FormatName(lockInfo), iconColor, icon);
                }
            }

            if (depth == 0 && actualQuestInfo.PreviousInstanceContent.Count > 0)
            {
                ImGui.Separator();
                if (actualQuestInfo.PreviousInstanceContent.Count > 1)
                {
                    if (questInfo.PreviousQuestJoin == EQuestJoin.All)
                        ImGui.Text(_L("Requires all:"));
                    else if (questInfo.PreviousQuestJoin == EQuestJoin.AtLeastOne)
                        ImGui.Text(_L("Requires one:"));
                }
                else
                    ImGui.Text(_L("Requires:"));

                foreach (ushort instanceId in actualQuestInfo.PreviousInstanceContent)
                {
                    string instanceName = territoryData.GetInstanceName(instanceId) ?? _L("?");
                    (Vector4 iconColor, FontAwesomeIcon icon) = UiUtils.GetInstanceStyle(instanceId);
                    uiUtils.ChecklistItem(instanceName, iconColor, icon);
                }
            }

            if (depth == 0 && actualQuestInfo.GrandCompany != GrandCompany.None)
            {
                ImGui.Separator();
                string companyName = actualQuestInfo.GrandCompany.ToFormattedText();

                GrandCompany currentGrandCompany = questFunctions.GetGrandCompany();
                uiUtils.ChecklistItem(_LF("Grand Company: {0}", companyName), actualQuestInfo.GrandCompany == currentGrandCompany);
            }

            if (depth == 0 && actualQuestInfo.GrandCompanyRank != EGrandCompanyRank.None)
            {
                ImGui.Separator();
                string rankName = actualQuestInfo.GrandCompanyRank.ToFormattedText();

                EGrandCompanyRank currentGrandCompanyRank = questFunctions.GetGrandCompanyRank();
                uiUtils.ChecklistItem(_LF("GC Rank: {0} (#{1} >= #{2})", rankName, (byte)actualQuestInfo.GrandCompanyRank, (byte)questFunctions.GetGrandCompanyRank()), actualQuestInfo.GrandCompanyRank == currentGrandCompanyRank);
            }

            if (showItemRewards && actualQuestInfo.ItemRewards.Count > 0)
            {
                ImGui.Separator();
                ImGui.Text(_L("Item rewards:"));
                foreach (ItemReward reward in actualQuestInfo.ItemRewards)
                    ImGui.BulletText(reward.Name);
            }

            bool unlocksShown = false;
            if (showItemRewards && actualQuestInfo.InstanceContentUnlock != 0)
            {
                ImGui.Separator();
                if (!unlocksShown)
                {
                    ImGui.Text(_L("Unlocks:"));
                    unlocksShown = true;
                }
                string instanceName = territoryData.GetInstanceName(actualQuestInfo.InstanceContentUnlock) ?? "?";
                (Vector4 iconColor, FontAwesomeIcon icon) = UiUtils.GetInstanceStyle(actualQuestInfo.InstanceContentUnlock);
                uiUtils.ChecklistItem(instanceName, iconColor, icon);
            }

            if (showItemRewards && actualQuestInfo.ActionUnlock.Count > 0)
            {
                ImGui.Separator();
                if (!unlocksShown)
                {
                    ImGui.Text(_L("Unlocks:"));
                }
                foreach (string reward in actualQuestInfo.ActionUnlock)
                    ImGui.BulletText(reward);
            }
        }

        if (depth > 0)
            ImGui.Unindent();
    }

    private string FormatName(IQuestInfo questInfo, byte sequence = 0)
    {
        string name = questInfo.Name;
        if (configuration.Advanced.AdditionalStatusInformation && sequence != 0)
            name += $" {SeIconChar.ItemLevel.ToIconString()}";

        if (questInfo.IsMainScenarioQuest)
            name += $" ({questInfo.QuestId}, MSQ)";
        else
            name += $" ({questInfo.QuestId})";

        return name;
    }
}
