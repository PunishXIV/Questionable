using System.Collections.Concurrent;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;

namespace Questionable.Domain;

[RegisterSingleton]
internal sealed class MeldTargets(QuestGameData gameData)
{
    private readonly ConcurrentDictionary<ushort, IReadOnlyList<MeldItem>> _items = [];

    // No materia named means any will do.
    internal readonly record struct MeldItem(byte Stage, uint NpcId, uint ItemId, bool HighQuality, IReadOnlyList<(uint Row, byte Grade)> Materia);

    internal IEnumerable<MeldItem> For(ushort questId, byte stage) => _items.GetOrAdd(questId, Read).Where(x => x.Stage == stage);

    private IReadOnlyList<MeldItem> Read(ushort questId)
    {
        if (gameData.FindByQuestId(questId) is not { } quest)
            return [];

        QuestSymbols symbols = QuestSymbols.From(quest);
        HashSet<uint> wanted = [.. symbols.All.Where(x => x.Key.StartsWith("RITEM", StringComparison.Ordinal)).Select(x => x.Value)];
        return wanted.Count == 0 || gameData.LoadScript(quest, out _) is not { } script ? []
            :
            [
                .. HandIn.Read(script)
                    .Where(x => x.NeedsMateria)
                    .Select(x => (HandIn: x, Stage: x.Sequence == null ? null : symbols.SequenceValue(x.Sequence), ItemId: symbols.Value(x.Item) ?? 0))
                    .Where(x => x.Stage != null && wanted.Contains(x.ItemId))
                    .Select(x => new MeldItem(x.Stage!.Value, x.HandIn.Npc == null ? 0 : symbols.DataId(x.HandIn.Npc) ?? 0, x.ItemId, x.HandIn.HighQuality, x.HandIn.Materia)),
            ];
    }
}
