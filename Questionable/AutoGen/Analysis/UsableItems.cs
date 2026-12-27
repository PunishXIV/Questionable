using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

internal static class UsableItems
{
    internal readonly record struct Pair(byte Stage, uint Target, uint ItemId);

    // Some scripts only list the items the player holds (403).
    internal static IReadOnlyList<Pair> Read(LuaProto script, QuestSymbols symbols)
    {
        Pair[] usable = [.. Named(script, "IsEventItemUsable", symbols)];
        return usable.Length > 0 ? usable : [.. Named(script, "GetEventItems", symbols)];
    }

    internal static IReadOnlyList<Pair> Worn(LuaProto script, QuestSymbols symbols)
    {
        List<Pair> worn = [];
        byte stage = 0;
        bool listed = false;
        foreach (string name in ProgressBits.Find(script, "IsQualified") is { } function ? LuaSymbolWalk.Deep(function) : [])
        {
            if (listed && name.StartsWith("RITEM", StringComparison.Ordinal) && symbols.Value(name) is { } item and > 0)
            {
                worn.Add(new(stage, 0, item));
                continue;
            }

            listed = string.Equals(name, "IsItemsEquipped", StringComparison.Ordinal);
            stage = symbols.SequenceValue(name) ?? stage;
        }

        return [.. worn.Distinct()];
    }

    private static IEnumerable<Pair> Named(LuaProto proto, string name, QuestSymbols symbols) =>
        string.Equals(proto.Name, name, StringComparison.Ordinal) ? Pairs(proto, symbols) : proto.Protos.SelectMany(x => Named(x, name, symbols));

    private static IEnumerable<Pair> Pairs(LuaProto function, QuestSymbols symbols)
    {
        byte? stage = null;
        uint target = 0;
        foreach (string name in LuaSymbolWalk.Deep(function))
        {
            if (symbols.SequenceValue(name) is { } next)
                (stage, target) = (next, 0);
            else if (symbols.DataId(name) is { } id)
                target = id;
            else if (stage is { } here && QuestSymbols.IsItemSymbol(name) && symbols.Value(name) is { } item and > 0)
                yield return new(here, target, item);
        }
    }
}
