using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class QuestPriorityManager(
    QuestRegistry questRegistry,
    ILogger<QuestPriorityManager> logger,
    IChatGui chatGui)
{
    private const char ClipboardSeparator = ';';
    private readonly List<Quest> _quests = [];

    private readonly HashSet<ElementId> _acceptOnly = [];
    private readonly HashSet<ElementId> _redoing = [];
    private readonly Dictionary<ElementId, int> _times = [];

    public IReadOnlyList<Quest> Quests => _quests;

    public bool CanInterrupt { get; set; } = true;
    public bool IsDailiesRun { get; set; }
    public bool IsManualRun { get; set; } = true;
    public bool IsSingleRun { get; set; }
    public int Count => _quests.Count;
    public bool IsEmpty => _quests.Count == 0;

    public IEnumerable<Quest> AcceptOnlyQuests => _quests.Where(q => _acceptOnly.Contains(q.Id));

    public bool HasPendingAcceptOnly => _acceptOnly.Count > 0;

    public bool IsAcceptOnly(ElementId elementId) => _acceptOnly.Contains(elementId);

    public void MarkAcceptOnly(ElementId elementId)
    {
        Add(elementId);
        if (Contains(elementId))
            _acceptOnly.Add(elementId);
    }

    public void ClearAcceptOnly(ElementId elementId) => _acceptOnly.Remove(elementId);

    public int TimesLeft(ElementId elementId) => _times.GetValueOrDefault(elementId, 1);

    public void SetTimes(ElementId elementId, int times)
    {
        if (times > 1)
            _times[elementId] = times;
        else
            _times.Remove(elementId);
    }

    public void ClearAllAcceptOnly() => _acceptOnly.Clear();

    public IReadOnlyList<Quest> QueueOpenQuests(IEnumerable<ElementId> openQuests)
    {
        List<Quest> added = [];
        foreach (ElementId questId in openQuests)
        {
            if (Contains(questId))
                continue;

            if (!questRegistry.TryGetQuest(questId, out Quest? quest))
                continue;

            Add(quest);
            added.Add(quest);
        }

        if (added.Count > 0)
        {
            logger.LogInformation("Clean up: queued {Count} open quest(s): {QuestIds}",
                added.Count, string.Join(", ", added.Select(x => x.Id)));
        }

        return added;
    }

    public (ulong Experience, ulong Gil) GetRewardTotals(Func<ElementId, bool> isDone)
    {
        ulong experience = 0, gil = 0;
        foreach (Quest quest in _quests.Where(x => !isDone(x.Id)))
        {
            if (quest.Info is QuestInfo info)
            {
                experience += info.Experience;
                gil += info.Gil;
            }
        }

        return (experience, gil);
    }

    public bool Contains(Quest quest) => _quests.Exists(q => q.Id == quest.Id);

    public bool Contains(ElementId elementId) => _quests.Exists(q => q.Id == elementId);

    public bool Add(Quest quest)
    {
        if (_quests.Contains(quest))
            return false;

        _quests.Add(quest);
        return true;
    }

    public bool Add(ElementId elementId)
    {
        if (questRegistry.TryGetQuest(elementId, out Quest? quest) && !_quests.Contains(quest))
            _quests.Add(quest);

        return true;
    }

    public bool Insert(int index, ElementId elementId)
    {
        try
        {
            if (questRegistry.TryGetQuest(elementId, out Quest? quest) && !_quests.Contains(quest))
                _quests.Insert(index, quest);
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to insert quest in priority list");
            chatGui.PrintError(_L("Couldn't add the quest to Priority Quests. Check /xllog for details."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return false;
        }
    }

    public void Remove(Quest quest) => Remove(quest.Id);

    public void Remove(ElementId elementId)
    {
        int index = _quests.FindIndex(q => q.Id == elementId);
        if (index != -1)
        {
            logger.LogDebug("Removing {Index}: {Name}", index, _quests[index].Info.Name);
            _quests.RemoveAt(index);
        }

        _acceptOnly.Remove(elementId);
        _times.Remove(elementId);
    }

    public void Move(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= _quests.Count || newIndex < 0 || newIndex >= _quests.Count)
            return;

        Quest quest = _quests[oldIndex];
        _quests.RemoveAt(oldIndex);
        _quests.Insert(newIndex, quest);
    }

    // A repeatable stays complete in the game, so a redone one is dropped once it leaves the journal.
    public void DropRedone(Func<ElementId, bool> isAccepted)
    {
        foreach (Quest quest in _quests.Where(x => x.Info is QuestInfo { RepeatsAnytime: true }).ToList())
        {
            if (isAccepted(quest.Id))
                _redoing.Add(quest.Id);
            else if (_redoing.Remove(quest.Id))
            {
                if (TimesLeft(quest.Id) > 1)
                    SetTimes(quest.Id, TimesLeft(quest.Id) - 1);
                else
                    Remove(quest.Id);
            }
        }
    }

    public void RemoveCompleted(Func<ElementId, bool> isComplete, Func<ElementId, bool> isAccepted)
    {
        _quests.RemoveAll(q => isComplete(q.Id) && TimesLeft(q.Id) == 1);
        _quests.RemoveAll(q => _acceptOnly.Contains(q.Id) && isAccepted(q.Id));
        _acceptOnly.RemoveWhere(id => _quests.TrueForAll(q => q.Id != id));
        foreach (ElementId id in _times.Keys.Where(id => _quests.TrueForAll(q => q.Id != id)).ToList())
            _times.Remove(id);
    }

    public void Clear()
    {
        _quests.Clear();
        _acceptOnly.Clear();
        _times.Clear();
    }

    public void Import(IEnumerable<ElementId> questIds)
    {
        foreach (ElementId elementId in questIds)
        {
            Add(elementId);
        }
    }

    public string Export() => string.Join(ClipboardSeparator, _quests.Select(x => x.Id.ToString()));
}
