namespace Questionable.Controller;

internal static class SetAsideQuests
{
    internal sealed record Entry(byte Sequence, string WaitsFor, Func<bool>? CanContinue);

    private static readonly Dictionary<ElementId, Entry> Quests = [];

    public static IReadOnlyDictionary<ElementId, Entry> All => Quests;

    public static void Add(ElementId questId, byte sequence, string waitsFor, Func<bool>? canContinue = null) =>
        Quests[questId] = new(sequence, waitsFor, canContinue);

    public static bool Remove(ElementId questId) => Quests.Remove(questId);

    public static void Clear() => Quests.Clear();

    public static int Prune(Func<ElementId, byte> sequenceOf)
    {
        foreach (ElementId questId in Quests.Where(x => sequenceOf(x.Key) != x.Value.Sequence || x.Value.CanContinue?.Invoke() == true).Select(x => x.Key).ToList())
            Quests.Remove(questId);
        return Quests.Count;
    }

    public static bool Contains(ElementId? questId, byte sequence) =>
        questId != null && Quests.TryGetValue(questId, out Entry? entry) && entry.Sequence == sequence &&
        entry.CanContinue?.Invoke() != true;
}
