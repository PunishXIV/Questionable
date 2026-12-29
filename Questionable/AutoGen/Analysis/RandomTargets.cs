using System.Text.RegularExpressions;
using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

// Society quests roll a number on accept; the script lists which targets count for each roll (1234).
internal sealed partial class RandomTargets
{
    private const string TableSuffix = "RANDOM_SELECT_TABLE";

    private readonly Dictionary<byte, List<Roll>> _stages = [];

    private sealed record Roll(int Variable, bool High, IReadOnlyList<HashSet<uint>> Rows);

    internal static RandomTargets From(LuaProto script, QuestSymbols symbols)
    {
        RandomTargets random = new();
        random.Read(script, symbols);
        return random;
    }

    private void Read(LuaProto script, QuestSymbols symbols)
    {
        foreach (LuaProto inner in script.Protos)
            Read(inner, symbols);
        if (script.Protos.FirstOrDefault(x => string.Equals(x.Name, "isInRandomSelectTable", StringComparison.Ordinal)) is not { } select)
            return;

        Dictionary<string, HashSet<uint>[]> tables = Tables(script, symbols);
        byte? stage = null;
        Match variable = Match.Empty;
        foreach (uint code in select.Code)
        {
            if (Name(select, LuaInstruction.C(code)) is not { } name)
                continue;

            if (LuaInstruction.Op(code) == LuaOp.Self && name.StartsWith("GetQuestUI8", StringComparison.Ordinal))
                variable = Variable.Match(name);
            else if (LuaInstruction.Op(code) != LuaOp.GetTable)
                continue;
            else if (name.StartsWith("SEQ_", StringComparison.Ordinal))
                stage = symbols.SequenceValue(name);
            else if (stage is { } own && variable.Success && tables.TryGetValue(name, out HashSet<uint>[]? rows))
            {
                if (!_stages.TryGetValue(own, out List<Roll>? rolls))
                    _stages[own] = rolls = [];
                rolls.Add(new Roll(variable.Groups[1].Value[0] - 'A', variable.Groups[2].Value is "H", rows));
            }
        }
    }

    internal bool Covers(byte stage) => _stages.ContainsKey(stage);

    internal int PicksIn(byte stage) => _stages.TryGetValue(stage, out List<Roll>? rolls) ? rolls.SelectMany(x => x.Rows).Max(x => x.Count) : 0;

    // Empty for a target that always counts.
    internal IList<IList<QuestWorkValue>?> Of(byte stage, uint target)
    {
        // Two to-dos of one stage can each have a roll of their own (3052).
        if (_stages.GetValueOrDefault(stage)?.Find(x => x.Rows.Any(y => y.Contains(target))) is not { } roll)
            return [];

        QuestWorkValue[] rolls =
        [
            .. Enumerable.Range(0, roll.Rows.Count).Where(x => roll.Rows[x].Contains(target)).Select(x => (byte)(x + 1))
                .Select(x => new QuestWorkValue(roll.High ? x : null, roll.High ? null : x, EQuestWorkMode.Exact)),
        ];
        return [.. Enumerable.Range(0, 6).Select(x => x == roll.Variable ? rolls : null)];
    }

    private static Dictionary<string, HashSet<uint>[]> Tables(LuaProto script, QuestSymbols symbols)
    {
        Dictionary<string, HashSet<uint>[]> tables = new(StringComparer.Ordinal);
        object?[] values = new object?[256];
        foreach (uint code in script.Code)
        {
            int a = LuaInstruction.A(code), b = LuaInstruction.B(code), c = LuaInstruction.C(code);
            switch (LuaInstruction.Op(code))
            {
                case LuaOp.NewTable:
                    values[a] = new List<object?>();
                    break;
                case LuaOp.GetTable:
                    values[a] = Name(script, c) is { } symbol ? symbols.Value(symbol) : null;
                    break;
                case LuaOp.SetList:
                    if (values[a] is List<object?> list && b > 0 && c == 1)
                        list.AddRange(values[(a + 1)..(a + 1 + b)]);
                    else
                        values[a] = null;
                    break;
                case LuaOp.SetTable:
                    if (Name(script, b) is { } name && name.EndsWith(TableSuffix, StringComparison.Ordinal) && !LuaInstruction.IsConstant(c) &&
                        values[c] is List<object?> { Count: > 1 and < 16 } rows && rows.TrueForAll(x => x is List<object?> row && row.TrueForAll(y => y is uint)))
                        tables[name] = [.. rows.Cast<List<object?>>().Select(x => x.Cast<uint>().ToHashSet())];
                    break;
                case LuaOp.LoadK or LuaOp.GetGlobal or LuaOp.Closure or LuaOp.Move or LuaOp.LoadBool:
                    values[a] = null;
                    break;
            }
        }

        return tables;
    }

    private static string? Name(LuaProto proto, int rk) =>
        LuaInstruction.IsConstant(rk) ? proto.ConstantString(LuaInstruction.ConstantIndex(rk)) : null;

    [GeneratedRegex("^GetQuestUI8([A-F])([HL])$", RegexOptions.CultureInvariant)]
    private static partial Regex Variable { get; }
}
