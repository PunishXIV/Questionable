using System.Text.Json;

namespace Questionable.Data;

internal sealed record CheckedQuests(Dictionary<ushort, string> Quests, HashSet<ushort> NotInterruptible, Dictionary<ushort, ushort> NextQuests,
    Dictionary<ushort, Dictionary<byte, ushort[]>>? PickUps = null, Dictionary<ushort, Dictionary<byte, ushort[]>>? Attunes = null,
    HashSet<ushort>? Favored = null)
{
    internal const string FileName = "checked-quests.json";

    internal static CheckedQuests Read(Stream stream) =>
        JsonSerializer.Deserialize<CheckedQuests>(stream) ?? throw new InvalidDataException($"{FileName} is empty");

    internal static CheckedQuests? ReadFrom(DirectoryInfo questPaths)
    {
        FileInfo file = new(Path.Combine(questPaths.FullName, FileName));
        if (!file.Exists)
            return null;

        using FileStream stream = file.OpenRead();
        return Read(stream);
    }

    internal QuestRoot CreateRoot(ushort questId, IReadOnlyList<byte> stages)
    {
        QuestRoot root = ImplicitSteps.EmptyRoot(stages);
        root.Interruptible = !NotInterruptible.Contains(questId);
        if (NextQuests.TryGetValue(questId, out ushort next))
            root.QuestSequence[^1].NextQuestId = new QuestId(next);
        return root;
    }

    internal IReadOnlyList<StageTarget> ExtrasOf(ushort questId, byte stage, StageTargets targets)
    {
        return
        [
            .. Of(PickUps).Select(targets.PickUp).OfType<StageTarget>(),
            .. Of(Attunes).SelectMany(x => targets.Attune(x, Favored?.Contains(x) == true)),
        ];

        ushort[] Of(Dictionary<ushort, Dictionary<byte, ushort[]>>? extras) =>
            extras?.GetValueOrDefault(questId)?.GetValueOrDefault(stage) ?? [];
    }
}
