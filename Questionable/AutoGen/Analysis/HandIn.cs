using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

internal sealed record HandIn(string? Sequence, string? Npc, string Item, int Count, bool HighQuality,
    IReadOnlyList<(uint Row, byte Grade)> Materia, bool AnyMateria)
{
    internal bool NeedsMateria => AnyMateria || Materia.Count > 0;

    internal static IReadOnlyList<HandIn> Read(LuaProto script)
    {
        HandIn[] tables = [.. Tables(script)];
        return tables.Length > 0 ? tables : [.. Trades(script)];
    }

    // Older scripts have no table but call NpcTrade(mode, nil, item, count, HQ, item, count, HQ, ...) (590).
    private static IEnumerable<HandIn> Trades(LuaProto script)
    {
        LuaProto[] protos = [.. All(script)];
        Dictionary<string, (string? Sequence, string? Npc)> wanted = [];
        string? sequence = null, npc = null;
        foreach (string symbol in protos.Where(x => string.Equals(x.Name, "GetListenItems", StringComparison.Ordinal))
                     .SelectMany(x => x.Code.Select(y => Value(x, y))).OfType<string>())
        {
            if (symbol.StartsWith("SEQ_", StringComparison.Ordinal))
                (sequence, npc) = (symbol, null);
            else if (symbol.StartsWith("ACTOR", StringComparison.Ordinal))
                npc = symbol;
            else if (symbol.StartsWith("RITEM", StringComparison.Ordinal))
                wanted.TryAdd(symbol, (sequence, npc));
        }

        foreach (LuaProto proto in protos)
        {
            object?[] values = [.. proto.Code.Select(x => Value(proto, x)).Where(x => x != null)];
            for (int i = Array.IndexOf(values, "NpcTrade") + 2; i > 1 && i + 2 < values.Length && values[i] is string item && wanted.TryGetValue(item, out var place); i += 3)
                yield return new(place.Sequence, place.Npc, item, (int)Number(values[i + 1]), values[i + 2] is true, [], false);
        }
    }

    private static IEnumerable<LuaProto> All(LuaProto proto) => proto.Protos.SelectMany(All).Prepend(proto);

    // Each hand-in entry is a 14-value table: item, count, HQ, 5 materia/grade pairs, any materia.
    private static IEnumerable<HandIn> Tables(LuaProto proto)
    {
        if (string.Equals(proto.Name, "GetNpcTradeItemInfo", StringComparison.OrdinalIgnoreCase))
        {
            string? sequence = null, npc = null;
            for (int i = 0; i < proto.Code.Count; i++)
            {
                if (LuaInstruction.Op(proto.Code[i]) == LuaOp.GetTable && Value(proto, proto.Code[i]) is string symbol)
                {
                    if (symbol.StartsWith("SEQ_", StringComparison.Ordinal))
                        (sequence, npc) = (symbol, null);
                    else if (symbol.StartsWith("ACTOR", StringComparison.Ordinal))
                        npc = symbol;
                }

                if (LuaInstruction.Op(proto.Code[i]) != LuaOp.NewTable)
                    continue;

                List<object?> values = [];
                for (int j = i + 1; j < proto.Code.Count && LuaInstruction.Op(proto.Code[j]) != LuaOp.SetList; j++)
                    values.Add(Value(proto, proto.Code[j]));

                if (values.Count == 14 && values[0] is string item)
                {
                    List<(uint, byte)> materia = [];
                    for (int m = 3; m < 13; m += 2)
                        if (Number(values[m]) is > 0 and var id)
                            materia.Add((id, (byte)Number(values[m + 1])));
                    yield return new(sequence, npc, item, (int)Number(values[1]), values[2] is true, materia, Number(values[13]) > 0);
                }
            }
        }

        foreach (LuaProto child in proto.Protos)
            foreach (HandIn handIn in Tables(child))
                yield return handIn;
    }

    private static object? Value(LuaProto proto, uint instruction) => LuaInstruction.Op(instruction) switch
    {
        LuaOp.LoadK => proto.Constants[LuaInstruction.Bx(instruction)],
        LuaOp.LoadBool => LuaInstruction.B(instruction) != 0,
        LuaOp.GetTable or LuaOp.Self when LuaInstruction.IsConstant(LuaInstruction.C(instruction)) =>
            proto.ConstantString(LuaInstruction.ConstantIndex(LuaInstruction.C(instruction))),
        _ => null,
    };

    private static uint Number(object? value) => value is double d && d > 0 ? (uint)d : 0;
}
