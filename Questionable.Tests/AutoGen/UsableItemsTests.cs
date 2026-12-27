using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class UsableItemsTests
{
    private static readonly QuestSymbols Symbols = new(new() { ["EOBJECT0"] = 2000, ["EOBJECT1"] = 2001, ["ITEM0"] = 50, ["ITEM1"] = 51 });

    [Fact]
    public void Items_PairedWithStageAndTarget() =>
        Assert.Equal([new(1, 2000, 50), new(1, 2001, 51), new(4, 0, 50)],
            Read(Function("IsEventItemUsable", "SEQ_1", "EOBJECT0", "ITEM0", "EOBJECT1", "ITEM1", "SEQ_4", "ITEM0")));

    [Fact]
    public void HeldItems_OnlyWithoutUsable()
    {
        LuaProto held = Function("GetEventItems", "SEQ_1", "ITEM1");

        Assert.Equal([new(1, 0, 51)], Read(held));
        Assert.Equal([new(1, 0, 50)], Read(held, Function("IsEventItemUsable", "SEQ_1", "ITEM0")));
    }

    private static IReadOnlyList<UsableItems.Pair> Read(params LuaProto[] functions) =>
        UsableItems.Read(new LuaProto { Protos = functions }, Symbols);

    private static LuaProto Function(string name, params string[] symbols) => new()
    {
        Name = name,
        Constants = symbols,
        Code = [.. symbols.Select((_, x) => (uint)LuaOp.GetTable | ((uint)(256 + x) << 14))],
    };
}
