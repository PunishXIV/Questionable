using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

internal static class UsableItems
{
    internal readonly record struct Pair(byte Stage, uint Target, uint ItemId);

    internal readonly record struct Choice(byte Stage, uint Target, string Name);

    // Some scripts only list the items the player holds (403).
    internal static IReadOnlyList<Pair> Read(LuaProto script, QuestSymbols symbols)
    {
        Pair[] usable = [.. Items(script, "IsEventItemUsable", symbols)];
        return usable.Length > 0 ? usable : [.. Items(script, "GetEventItems", symbols)];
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

    internal static IEnumerable<Choice> Choices(LuaProto proto, string name, QuestSymbols symbols) =>
        string.Equals(proto.Name, name, StringComparison.Ordinal) ? Choices(proto, symbols) : proto.Protos.SelectMany(x => Choices(x, name, symbols));

    private static IEnumerable<Pair> Items(LuaProto script, string name, QuestSymbols symbols) =>
        Choices(script, name, symbols).Where(x => QuestSymbols.IsItemSymbol(x.Name) && symbols.Value(x.Name) is > 0)
            .Select(x => new Pair(x.Stage, x.Target, symbols.Value(x.Name)!.Value));

    private static IEnumerable<Choice> Choices(LuaProto function, QuestSymbols symbols)
    {
        byte? stage = null;
        uint target = 0;
        foreach (string name in LuaSymbolWalk.Deep(function))
        {
            if (symbols.SequenceValue(name) is { } next)
                (stage, target) = (next, 0);
            else if (symbols.DataId(name) is { } id)
                target = id;
            else if (stage is { } here)
                yield return new(here, target, name);
        }
    }
}
