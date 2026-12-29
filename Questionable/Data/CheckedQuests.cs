using System.Text.Json;

namespace Questionable.Data;

internal sealed record CheckedQuests(Dictionary<ushort, string> Quests, HashSet<ushort> NotInterruptible, Dictionary<ushort, ushort> NextQuests,
    Dictionary<ushort, Dictionary<byte, ushort[]>>? PickUps = null, Dictionary<ushort, Dictionary<byte, ushort[]>>? Attunes = null,
    HashSet<ushort>? Favored = null, Dictionary<ushort, Dictionary<byte, uint[]>>? Targets = null,
    Dictionary<ushort, string>? Comments = null, Dictionary<ushort, Dictionary<byte, string>>? StageComments = null)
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
        root.Comment = Comments?.GetValueOrDefault(questId);
        if (StageComments?.GetValueOrDefault(questId) is { } comments)
        {
            foreach (QuestSequence stage in root.QuestSequence)
                stage.Comment = comments.GetValueOrDefault(stage.Sequence);
        }

        if (NextQuests.TryGetValue(questId, out ushort next))
            root.QuestSequence[^1].NextQuestId = new QuestId(next);
        return root;
    }

    internal IReadOnlyList<StageTarget> TargetsOf(ushort questId, byte stage, StageTargets targets)
    {
        IReadOnlyList<StageTarget> found = targets.For(questId, stage);
        return
        [
            .. Of(PickUps).Select(targets.PickUp).OfType<StageTarget>(),
            .. Of(Attunes).SelectMany(x => targets.Attune(x, Favored?.Contains(x) == true)),
            .. Of(Targets) is [_, ..] ids ? StageTargets.Named(found, ids,
                x => targets.Person(x) is { } person ? person with { Ambush = targets.HasAmbush(questId, stage) } : null) : found,
        ];

        T[] Of<T>(Dictionary<ushort, Dictionary<byte, T[]>>? extras) =>
            extras?.GetValueOrDefault(questId)?.GetValueOrDefault(stage) ?? [];
    }
}
