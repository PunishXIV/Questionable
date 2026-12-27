// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using Dalamud.Interface.Utility;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
using Quest = Questionable.Domain.Quest;
namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class QuestStepsComponent(QuestGameData gameData, IDataManager dataManager, TerritoryData territoryData)
{
    private const int NextRows = 3;
    private const int MaxRows = 12;

    private readonly Dictionary<uint, string> _names = [];
    private (ElementId Quest, byte Sequence, string Text)? _journal;
    private ElementId? _shownFor;
    private bool _showDone;
    private bool _showAll;

    public void Draw(QuestController.QuestProgress progress)
    {
        (List<QuestStep> steps, int current) = Flatten(progress.Quest.Root.QuestSequence, progress.Sequence, progress.Step);
        if (steps.Count == 0)
            return;

        if (_shownFor != progress.Quest.Id)
        {
            _shownFor = progress.Quest.Id;
            _showDone = _showAll = false;
        }

        if (!QstWidgets.SavedSection(Count(steps.Count, current), "QuestSteps", defaultOpen: false))
            return;

        (int first, int end) = Visible(steps.Count, current, _showDone, _showAll);
        float scale = ImGuiHelpers.GlobalScale;
        using ImRaii.StyleDisposable spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { Y = QstWidgets.ListRowGap });
        bool hasMore = _showAll || end < steps.Count;
        int rows = end - first + (current > 0 ? 1 : 0) + (hasMore ? 1 : 0);
        using ImRaii.ChildDisposable child = ImRaii.Child("##QuestSteps",
            new Vector2(Genesis.Widgets.Available, QstWidgets.ListHeight(Math.Min(rows, MaxRows))), border: false);
        if (!child)
            return;

        float labels = Math.Max(70f * scale, Enumerable.Range(first, end - first).Max(x => ImGui.CalcTextSize(Action(steps[x])).X)) + 10f * scale;
        if (current > 0 && QstWidgets.ListRow("Done", _LF("{0} done", current), string.Empty, _showDone ? _L("Hide") : _L("Show"), labels))
            _showDone = !_showDone;

        for (int i = first; i < end; i++)
        {
            QuestStep step = steps[i];
            QstWidgets.ListRow(string.Create(CultureInfo.InvariantCulture, $"Step{i}"), Action(step), Who(step), territoryData.GetName(step.TerritoryId) ?? string.Empty, labels, i == current);
        }

        if (hasMore &&
            QstWidgets.ListRow("More", _showAll ? string.Empty : _LF("{0} more", steps.Count - end), string.Empty,
                _showAll ? _L("Show fewer") : _L("Show"), labels))
            _showAll = !_showAll;
    }

    public static string Count(QuestController.QuestProgress progress)
    {
        (List<QuestStep> steps, int current) = Flatten(progress.Quest.Root.QuestSequence, progress.Sequence, progress.Step);
        return steps.Count == 0 ? string.Empty : Count(steps.Count, current);
    }

    private static string Count(int steps, int current) => _LF("Step {0} of {1}", Math.Min(current + 1, steps), steps);

    internal static (List<QuestStep> Steps, int Current) Flatten(IEnumerable<QuestSequence> sequences, byte sequence, int step)
    {
        List<QuestStep> steps = [];
        int current = 0;
        foreach (QuestSequence part in sequences.OrderBy(x => x.Sequence))
        {
            if (part.Sequence < sequence)
                current += part.Steps.Count;
            else if (part.Sequence == sequence)
                current += Math.Min(step, part.Steps.Count);
            steps.AddRange(part.Steps);
        }

        return (steps, current);
    }

    // The end is exclusive.
    internal static (int First, int End) Visible(int count, int current, bool showDone, bool showAll)
    {
        current = Math.Min(current, count - 1);
        int end = current + 1 + NextRows;
        return (showDone ? 0 : current, showAll || end + 1 >= count ? count : end);
    }

    public string Where(QuestStep step) =>
        Who(step) is { Length: > 0 } who ? who : territoryData.GetName(step.TerritoryId) ?? string.Empty;

    public string JournalText(QuestController.QuestProgress progress)
    {
        if (progress.Quest.Id is not QuestId questId)
            return string.Empty;

        if (_journal is not { } journal || journal.Quest != progress.Quest.Id || journal.Sequence != progress.Sequence)
            _journal = journal = (progress.Quest.Id, progress.Sequence, gameData.JournalText(questId.Value, progress.Sequence));
        return journal.Text;
    }

    private static string Action(QuestStep step) =>
        step is { InteractionType: EInteractionType.Interact, DataId: >= 1_000_000 and < 2_000_000 }
            ? _L("Talk")
            : ActiveQuestComponent.StepLabel(step.InteractionType);

    private string Who(QuestStep step)
    {
        if (step.InteractionType == EInteractionType.Duty && step.DutyOptions is { } duty)
            return territoryData.GetCfc(duty.ContentFinderConditionId)?.Name ?? string.Empty;
        if (step.DataId is { } dataId && ObjectName(dataId) is { Length: > 0 } name)
            return name;
        return step.ItemId is { } itemId ? UiUtils.Capitalized(dataManager.ItemName(itemId)) : string.Empty;
    }

    private string ObjectName(uint dataId)
    {
        if (!_names.TryGetValue(dataId, out string? name))
            _names[dataId] = name = UiUtils.Capitalized(gameData.ObjectName(dataId));
        return name;
    }
}
