using Newtonsoft.Json;

namespace Questionable.Controller;

internal sealed class DailiesPlan(IReadOnlyList<EAlliedSociety> societies,
    IReadOnlyDictionary<EAlliedSociety, int>? arrLimits = null, Func<EAlliedSociety, int>? doneToday = null)
{
    internal sealed record Entry(QuestId Id, EAlliedSociety Society, bool Daily, bool Accepted, bool Ready,
        EAlliedSocietyRank Rank, byte Sequence, uint Territory, Vector3? Position, bool CraftReady = false,
        string? BlockReason = null, bool KeepCurrent = false, bool Later = false, bool WorkLeft = false);

    private readonly EAlliedSociety[] _order = [.. societies];
    private readonly Dictionary<QuestId, int> _attempts = [];
    private readonly HashSet<QuestId> _seen = [];
    private readonly HashSet<QuestId> _accepted = [];
    private readonly Dictionary<QuestId, EAlliedSociety> _societyOf = [];
    private readonly HashSet<QuestId> _stories = [];
    private EAlliedSociety? _society;
    public HashSet<QuestId> Completed { get; } = [];
    public Dictionary<QuestId, string> Skipped { get; } = [];
    public Dictionary<QuestId, string> Blocked { get; } = [];
    public string? StopReason { get; private set; }

    public Entry? Choose(IReadOnlyList<Entry> entries, int allowances, uint territory, Vector3? position,
        ElementId? current = null, IReadOnlyDictionary<EAlliedSociety, int>? repRoom = null)
    {
        foreach (Entry entry in entries)
            _societyOf[entry.Id] = entry.Society;
        List<Entry> available = [.. entries.Where(x => societies.Contains(x.Society) &&
            !Completed.Contains(x.Id) && !Skipped.ContainsKey(x.Id) &&
            _attempts.GetValueOrDefault(x.Id) < 2 && (x.Accepted || x.Ready || x.BlockReason != null))];
        foreach (Entry entry in available.Where(x => x.Accepted))
        {
            _seen.Add(entry.Id);
            _accepted.Add(entry.Id);
            Blocked.Remove(entry.Id);
        }

        foreach (Entry entry in available.Where(x => !x.Accepted))
        {
            if (entry.BlockReason != null)
                Blocked[entry.Id] = entry.BlockReason;
            else
                Blocked.Remove(entry.Id);
        }

        Entry? held = available.FirstOrDefault(x => x.Id == current && x.Accepted &&
            x.KeepCurrent && x.BlockReason == null);
        if (held != null)
            return Pick(held);

        Entry? story = available.FirstOrDefault(x => !x.Daily && x.Accepted && x.Id == current);
        story ??= Travel(available.Where(x => !x.Daily && (x.Accepted || x.Ready)), territory, position).FirstOrDefault();
        if (story != null)
        {
            _stories.Add(story.Id);
            if (story.BlockReason != null)
            {
                StopReason = story.BlockReason;
                return null;
            }
            return Pick(story);
        }

        List<QuestId> planned = PlanDailies(available, allowances, Taken, repRoom);
        List<Entry> work = [.. available.Where(x => x.Daily && (x.Accepted || planned.Contains(x.Id)))];
        foreach (Entry blocked in work.Where(x => x.BlockReason != null).ToList())
        {
            Skipped[blocked.Id] = blocked.BlockReason!;
            work.Remove(blocked);
        }
        if (work.Count == 0)
            return null;

        Entry? craft = Travel(work.Where(x => x.Accepted && x.CraftReady), territory, position).FirstOrDefault();
        if (craft != null)
            return Pick(craft);

        if (_society == null || !work.Exists(x => x.Society == _society))
            _society = Travel(work, territory, position).First().Society;
        List<Entry> batch = [.. work.Where(x => x.Society == _society)];
        Entry? accept = Travel(batch.Where(x => !x.Accepted && !x.Later), territory, position).FirstOrDefault() ??
                        Travel(batch.Where(x => !x.Accepted), territory, position).FirstOrDefault();
        if (accept != null)
            return Pick(accept);

        List<Entry> unfinished = [.. batch.Where(x => x.Sequence != 255 || x.WorkLeft)];
        List<Entry> stages = unfinished.Count > 0 ? unfinished : batch;
        uint zone = stages.Exists(x => x.Territory == territory)
            ? territory
            : stages.GroupBy(x => x.Territory).OrderByDescending(x => x.Count()).First().Key;
        return Pick(Travel(stages.Where(x => x.Territory == zone), territory, position).First());
    }

    // A restart forgets this run's dailies; the game still knows which were done today.
    private int Taken(EAlliedSociety society) => doneToday == null
        ? _accepted.Count(x => _societyOf.GetValueOrDefault(x) == society)
        : doneToday(society) + _accepted.Count(x => _societyOf.GetValueOrDefault(x) == society && !Completed.Contains(x));

    private List<QuestId> PlanDailies(List<Entry> available, int allowances, Func<EAlliedSociety, int> accepted,
        IReadOnlyDictionary<EAlliedSociety, int>? repRoom) =>
        DailiesController.Plan(societies,
            society => available.Where(x => x.Society == society && x.Daily && !x.Accepted && x.Ready && x.BlockReason == null)
                // The new rank's dailies are only offered once the day's set is accepted.
                .Select(x => (x.Id, x.Later ? EAlliedSocietyRank.None : x.Rank)), _ => true, allowances,
            society => Math.Min(DailiesController.Room(society, accepted(society), arrLimits),
                repRoom?.GetValueOrDefault(society, int.MaxValue) ?? int.MaxValue));

    internal sealed record Outlook(List<QuestId> RankUps, List<QuestId> Dailies, Dictionary<QuestId, string> Unfinished,
        Dictionary<QuestId, string> NotAccepted, string? StopReason);

    // Mirrors Choose; keep them in step.
    public Outlook Preview(IReadOnlyList<Entry> entries, int allowances,
        IReadOnlyDictionary<EAlliedSociety, int>? repRoom = null)
    {
        List<Entry> available = [.. entries.Where(x => societies.Contains(x.Society) && (x.Accepted || x.Ready || x.BlockReason != null))];
        List<Entry> stories = [.. available.Where(x => !x.Daily && (x.Accepted || x.Ready))];
        string? stop = stories.FirstOrDefault(x => x.BlockReason != null)?.BlockReason;
        List<QuestId> dailies = stop != null
            ? []
            : [.. available.Where(x => x.Daily && x.Accepted && x.BlockReason == null).Select(x => x.Id),
                .. PlanDailies(available, allowances,
                    society => available.Count(x => x.Society == society && x.Accepted) + (doneToday?.Invoke(society) ?? 0), repRoom)];
        return new(
            stop != null ? [] : [.. stories.Where(x => x.BlockReason == null).Select(x => x.Id)],
            dailies,
            available.Where(x => x.Daily && x.Accepted && x.BlockReason != null).ToDictionary(x => x.Id, x => x.BlockReason!),
            available.Where(x => !x.Accepted && x.BlockReason != null && !stories.Contains(x)).ToDictionary(x => x.Id, x => x.BlockReason!),
            stop);
    }

    internal static string PreviewJson(Outlook outlook, IReadOnlyDictionary<EAlliedSociety, string> societyReasons) =>
        JsonConvert.SerializeObject(new
        {
            outlook.StopReason,
            RankUps = outlook.RankUps.Select(x => x.ToString()),
            Planned = outlook.Dailies.Select(x => x.ToString()),
            Unfinished = outlook.Unfinished.ToDictionary(x => x.Key.ToString(), x => x.Value),
            NotAccepted = outlook.NotAccepted.ToDictionary(x => x.Key.ToString(), x => x.Value),
            Societies = societyReasons.ToDictionary(x => x.Key.ToString(), x => x.Value),
        });

    public string Result(bool finished, IReadOnlyDictionary<EAlliedSociety, string> societyReasons) =>
        JsonConvert.SerializeObject(new
        {
            Finished = finished,
            StopReason,
            Done = Completed.Where(x => !_stories.Contains(x)).Select(x => x.ToString()),
            RankUps = Completed.Where(_stories.Contains).Select(x => x.ToString()),
            Unfinished = _accepted.Where(x => !Completed.Contains(x))
                .ToDictionary(x => x.ToString(), x => Skipped.GetValueOrDefault(x, "")),
            NotAccepted = Blocked.Concat(Skipped.Where(x => !_accepted.Contains(x.Key) && !Blocked.ContainsKey(x.Key)))
                .ToDictionary(x => x.Key.ToString(), x => x.Value),
            Societies = societyReasons.ToDictionary(x => x.Key.ToString(), x => x.Value),
        });

    private IEnumerable<Entry> Travel(IEnumerable<Entry> entries, uint territory, Vector3? position) =>
        entries.OrderBy(x => x.Territory == territory ? 0 : 1)
            .ThenBy(x => x.Territory == territory && position is { } here && x.Position is { } there
                ? Vector3.DistanceSquared(here, there) : float.MaxValue)
            .ThenBy(x => Array.IndexOf(_order, x.Society));

    private Entry Pick(Entry entry)
    {
        _seen.Add(entry.Id);
        if (!entry.Daily)
            _stories.Add(entry.Id);
        return entry;
    }

    public void Accepted(ElementId id)
    {
        if (id is QuestId questId)
        {
            _seen.Add(questId);
            _accepted.Add(questId);
            Blocked.Remove(questId);
        }
    }

    public void Complete(ElementId id)
    {
        if (id is QuestId questId && _seen.Contains(questId))
            Completed.Add(questId);
    }

    public EDailiesFailure Fail(ElementId id, string reason)
    {
        if (id is not QuestId questId || !_seen.Contains(questId))
            return EDailiesFailure.Stop;
        if (_stories.Contains(questId))
        {
            StopReason = reason;
            return EDailiesFailure.Stop;
        }
        int attempt = _attempts.GetValueOrDefault(questId) + 1;
        _attempts[questId] = attempt;
        if (attempt == 1)
            return EDailiesFailure.Retry;
        if (_accepted.Contains(questId))
            Skipped[questId] = reason;
        else
            Blocked[questId] = reason;
        return EDailiesFailure.Skip;
    }

    public bool WasAccepted(ElementId id) => id is QuestId questId && _accepted.Contains(questId);

    public int FinishedDailies => Completed.Count(x => !_stories.Contains(x));
    public int FinishedStories => Completed.Count(_stories.Contains);
    public int Unfinished => _accepted.Count(x => !Completed.Contains(x));
}
