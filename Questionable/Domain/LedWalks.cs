using System.Collections.Concurrent;
using Lumina.Excel;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using ExcelQuest = Lumina.Excel.Sheets.Quest;

namespace Questionable.Domain;

internal sealed class LedWalks(QuestGameData gameData)
{
    private const string LedQuest = "ET_SENDOU";
    private const uint BlocksEnd = 1024;
    private const uint BlockSize = 16;
    private const uint OpOffset = 8;
    private const ushort WalksTo = 5;
    private const ushort AppearsAt = 27;

    private readonly ConcurrentDictionary<ushort, List<Row>> _rows = [];

    private readonly record struct Row(uint First, uint Last, uint Goal, IReadOnlyList<uint> Companions);

    internal readonly record struct Walk(Vector3 Start, Vector3 End, Vector3? Goal, IReadOnlyList<uint> Companions);

    internal IEnumerable<Walk> Of(ushort questId, ExcelQuest quest, uint territoryId)
    {
        foreach (Row row in _rows.GetOrAdd(questId, _ => Read(quest)))
        {
            if (gameData.PathPoint(row.First, territoryId) is { } start && gameData.PathPoint(row.Last, territoryId) is { } end)
                yield return new(start, end, gameData.PathPoint(row.Goal, territoryId), row.Companions);
        }
    }

    private List<Row> Read(ExcelQuest quest)
    {
        IReadOnlyDictionary<string, uint> symbols = QuestSymbols.From(quest).All;
        if (!symbols.ContainsKey(LedQuest) || gameData.LoadScript(quest, out _) is not { } script)
            return [];

        ExcelSheet<RawRow> events = gameData.GameData.Excel.GetSheet<RawRow>(name: "SequentialEvent");
        uint[] companions =
        [
            .. QuestScriptAnalysis.EnumerateNamedFunctions(script).Select(x => LuaSymbolWalk.Deep(x).ToArray()).Where(x => x.Contains("PLANDEF_TalkChaseTarget"))
                .SelectMany(x => x).Where(x => x.StartsWith("ACTOR", StringComparison.Ordinal) && symbols.ContainsKey(x)).Select(x => symbols[x]).Distinct(),
        ];
        List<Row> rows = [];
        foreach ((string symbol, uint id) in symbols)
        {
            if (!symbol.StartsWith("SEQEV_", StringComparison.Ordinal) || events.GetRowOrDefault(id) is not { } row || row.ReadUInt32(BlocksEnd) is not (5445 or 5450))
                continue;

            uint[] path = Points(row, WalksTo);
            if (path.Length > 1)
                rows.Add(new(path[0], path[^1], Points(row, AppearsAt).FirstOrDefault(), companions));
        }

        return rows;
    }

    private static uint[] Points(RawRow row, ushort op)
    {
        List<uint> points = [];
        for (uint block = 0; block < BlocksEnd; block += BlockSize)
        {
            if (row.ReadUInt16(block + OpOffset) == op)
                points.Add(row.ReadUInt32(block));
        }

        return [.. points];
    }
}
