using static Questionable.Utils.CacheUtils;
namespace Questionable.Validation;

[RegisterSingleton]
internal sealed class QuestValidator
{
    private readonly ILogger<QuestValidator> _logger;
    private readonly IReadOnlyList<IQuestValidator> _validators;

    private List<ValidationIssue> _issues = [];
    private ILookup<ElementId?, ValidationIssue> _byQuest = Array.Empty<ValidationIssue>().ToLookup(x => x.ElementId);

    public QuestValidator(IEnumerable<IQuestValidator> validators, ILogger<QuestValidator> logger)
    {
        _validators = validators.ToList();
        _logger = logger;

        _logger.LogInformation("Validators: {Validators}",
            string.Join(", ", _validators.Select(x => x.GetType().Name)));
    }

    public IReadOnlyList<ValidationIssue> Issues => _issues;
    private CachedValue<int> _errorCount = new(ttlSeconds: 1);
    public volatile bool Running;
    private readonly Lock _lock = new();
    private IEnumerable<Quest>? _pending;
    public int IssueCount => _issues.Count;
    public int ErrorCount => _errorCount.Get(() => _issues.Count(x => x.Severity == EIssueSeverity.Error));

    public void Reset()
    {
        foreach (IQuestValidator validator in _validators)
            validator.Reset();
        _issues = [];
        _byQuest = _issues.ToLookup(x => x.ElementId);
    }

    public void Validate(IEnumerable<Quest> quests)
    {
        lock (_lock)
        {
            // A reload during a run would otherwise keep the old issues.
            if (Running)
            {
                _pending = quests;
                return;
            }

            Running = true;
        }

        Task.Factory.StartNew(() => Run(quests), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Run(IEnumerable<Quest> quests)
    {
        while (true)
        {
            try
            {
                _issues = [];
                _byQuest = _issues.ToLookup(x => x.ElementId);

                List<ValidationIssue> issues = [];
                foreach (Quest quest in quests)
                {
                    foreach (IQuestValidator validator in _validators)
                    {
                        try
                        {
                            foreach (ValidationIssue issue in validator.Validate(quest))
                            {
                                issues.Add(issue);
                            }
                        }
                        catch (ArgumentException e)
                        {
                            _logger.LogError(e, "Unable to validate {QuestId} {Name}", quest.Info.QuestId, quest.Info.Name);
                        }
                    }
                }

                List<ElementId?> disabledQuests = issues
                    .Where(x => x.Type == EIssueType.QuestDisabled)
                    .Select(x => x.ElementId)
                    .ToList();

                _issues = issues
                    .Where(x => !disabledQuests.Contains(x.ElementId) || x.Type == EIssueType.QuestDisabled)
                    .OrderBy(x => x.ElementId)
                    .ThenBy(x => x.Sequence)
                    .ThenBy(x => x.Step)
                    .ThenBy(x => x.Description)
                    .ToList();
                _byQuest = _issues.ToLookup(x => x.ElementId);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Unable to validate quests");
            }

            lock (_lock)
            {
                if (_pending is not { } next)
                {
                    Running = false;
                    return;
                }

                quests = next;
                _pending = null;
            }
        }
    }

    public List<ValidationIssue> GetIssues(ElementId elementId) => [.. _byQuest[elementId]];
}
