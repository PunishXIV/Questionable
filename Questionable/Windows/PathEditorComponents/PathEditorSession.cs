using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Questionable.Windows.PathEditorComponents;

[RegisterSingleton]
internal sealed class PathEditorSession(QuestRegistry questRegistry, QuestData questData)
{
    private QuestStep? _jsonFor;

    public ElementId? QuestId { get; private set; }
    public QuestInfo? Info { get; private set; }
    public QuestRoot? WorkingRoot { get; private set; }
    public Quest.ESource? Source { get; private set; }
    public int SelectedSequenceIndex { get; set; }
    public int SelectedStepIndex { get; set; }
    public bool Dirty { get; set; }
    public string? PendingJson { get; private set; }
    public List<string> JsonErrors { get; } = [];

    public bool HasPendingJson => PendingJson != null && _jsonFor != null && _jsonFor == SelectedStep;

    public QuestSequence? SelectedSequence =>
        WorkingRoot != null && SelectedSequenceIndex >= 0 && SelectedSequenceIndex < WorkingRoot.QuestSequence.Count
            ? WorkingRoot.QuestSequence[SelectedSequenceIndex]
            : null;

    public QuestStep? SelectedStep =>
        SelectedSequence is { } sequence && SelectedStepIndex >= 0 && SelectedStepIndex < sequence.Steps.Count
            ? sequence.Steps[SelectedStepIndex]
            : null;

    public void Load(ElementId questId)
    {
        RevertJson();
        QuestId = questId;
        Info = questData.TryGetQuestInfo(questId, out IQuestInfo? info) ? info as QuestInfo : null;

        Source = null;
        if (questRegistry.TryGetQuest(questId, out Quest? quest))
        {
            WorkingRoot = Clone(quest.Root);
            Source = quest.Source;
            Dirty = false;
        }
        else if (Info != null)
        {
            WorkingRoot = QuestRegistry.CreateQuestRoot(Info);
            Dirty = true;
        }
        else
            WorkingRoot = null;

        SelectedSequenceIndex = 0;
        SelectedStepIndex = 0;
    }

    public void Reload()
    {
        if (QuestId is not { } questId)
            return;

        (int sequence, int step) = (SelectedSequenceIndex, SelectedStepIndex);
        Load(questId);
        (SelectedSequenceIndex, SelectedStepIndex) = (sequence, step);
        if (SelectedStep == null)
            (SelectedSequenceIndex, SelectedStepIndex) = (0, 0);
    }

    // Loading takes seconds; edits made meanwhile have to stay.
    public void Refresh()
    {
        if (!Dirty && !HasPendingJson)
            Reload();
    }

    public void EditJson(QuestStep step, string json)
    {
        _jsonFor = step;
        PendingJson = json;
    }

    public void RevertJson()
    {
        _jsonFor = null;
        PendingJson = null;
        JsonErrors.Clear();
    }

    public bool ApplyJson(Func<JsonNode, List<string>> schemaCheck)
    {
        if (!HasPendingJson || SelectedSequence is not { } sequence ||
            ReadStep(PendingJson!, schemaCheck, JsonErrors) is not { } step)
            return false;

        sequence.Steps[SelectedStepIndex] = step;
        Dirty = true;
        RevertJson();
        return true;
    }

    internal static QuestStep? ReadStep(string json, Func<JsonNode, List<string>> schemaCheck, List<string> errors)
    {
        errors.Clear();
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException e)
        {
            errors.Add(e.Message);
            return null;
        }

        if (node is not JsonObject stepObject)
        {
            errors.Add(_L("A step has to be a JSON object."));
            return null;
        }

        // A misspelled property would vanish on Apply.
        JsonTypeInfo stepInfo = JsonOptions.Default.GetTypeInfo(typeof(QuestStep));
        errors.AddRange(stepObject
            .Select(x => x.Key)
            .Where(key => !string.Equals(key, "$", StringComparison.Ordinal) && stepInfo.Properties.All(x => !string.Equals(x.Name, key, StringComparison.Ordinal)))
            .Select(key => _LF("Unknown property '{0}'.", key)));
        errors.AddRange(schemaCheck(node));
        if (errors.Count > 0)
            return null;

        try
        {
            return node.Deserialize<QuestStep>(JsonOptions.Default);
        }
        catch (JsonException e)
        {
            errors.Add(e.Message);
            return null;
        }
    }

    private static QuestRoot Clone(QuestRoot root)
    {
        return JsonSerializer.SerializeToNode(root, JsonOptions.Default)!.Deserialize<QuestRoot>()!;
    }
}
