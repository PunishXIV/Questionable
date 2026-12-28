using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class RandomTargetsTests
{
    [Fact]
    public void Rolls_ReadPerStage()
    {
        RandomTargets random = RandomTargets.From(Script("GetQuestUI8BL", "GetQuestUI8CH"), Symbols);

        Assert.Equal([(1, null, (byte?)1), (1, null, (byte?)2)], Values(random.Of(1, 1000)));
        Assert.Equal([(1, null, (byte?)2)], Values(random.Of(1, 1001)));
        Assert.Equal([(2, (byte?)2, null)], Values(random.Of(255, 1001)));
        Assert.Equal(6, random.Of(1, 1000).Count);
        Assert.True(random.Covers(1));
        Assert.False(random.Covers(2));
        Assert.Equal((2, 0), (random.PicksIn(1), random.PicksIn(2)));
    }

    [Fact]
    public void OtherTargetOrStage_NoCondition()
    {
        RandomTargets random = RandomTargets.From(Script("GetQuestUI8BL", "GetQuestUI8CH"), Symbols);

        Assert.Empty(random.Of(1, 1002));
        Assert.Empty(random.Of(2, 1000));
    }

    [Fact]
    public void UnreadableScript_NoCondition()
    {
        Assert.Empty(RandomTargets.From(Script("GetQuestUI16A", "GetQuestUI8CH"), Symbols).Of(1, 1000));
        Assert.Empty(RandomTargets.From(Script("GetQuestUI8BL", "GetQuestUI8CH"), new(new() { ["ACTOR0"] = 1000 })).Of(1, 1000));
    }

    private static readonly QuestSymbols Symbols = new(new() { ["ACTOR0"] = 1000, ["ACTOR1"] = 1001 });

    // Roll 1 is ACTOR0, roll 2 is ACTOR0 and ACTOR1.
    private static LuaProto Script(string first, string second) => new() { Protos = [Class(first, second)] };

    private static LuaProto Class(string first, string second) => new()
    {
        Constants = ["ACTOR0", "ACTOR1", "TODO1_RANDOM_SELECT_TABLE"],
        Code =
        [
            Code(LuaOp.NewTable, 1, 2, 0),
            Code(LuaOp.NewTable, 2, 1, 0),
            Code(LuaOp.GetTable, 3, 0, Constant(0)),
            Code(LuaOp.SetList, 2, 1, 1),
            Code(LuaOp.NewTable, 3, 2, 0),
            Code(LuaOp.GetTable, 4, 0, Constant(0)),
            Code(LuaOp.GetTable, 5, 0, Constant(1)),
            Code(LuaOp.SetList, 3, 2, 1),
            Code(LuaOp.SetList, 1, 2, 1),
            Code(LuaOp.SetTable, 0, Constant(2), 1),
        ],
        Protos =
        [
            new()
            {
                Name = "isInRandomSelectTable",
                Constants = ["SEQ_1", first, "TODO1_RANDOM_SELECT_TABLE", "SEQ_FINISH", second],
                Code =
                [
                    Code(LuaOp.GetTable, 6, 0, Constant(0)),
                    Code(LuaOp.Self, 6, 1, Constant(1)),
                    Code(LuaOp.GetTable, 11, 0, Constant(2)),
                    Code(LuaOp.GetTable, 11, 11, 6),
                    Code(LuaOp.GetTable, 6, 0, Constant(3)),
                    Code(LuaOp.Self, 6, 1, Constant(4)),
                    Code(LuaOp.GetTable, 11, 0, Constant(2)),
                ],
            },
        ],
    };

    private static IEnumerable<(int Variable, byte? High, byte? Low)> Values(IList<IList<QuestWorkValue>?> rolls) =>
        rolls.SelectMany((x, i) => (x ?? []).Select(y => (i, y.High, y.Low)));

    private static int Constant(int index) => 256 + index;
    private static uint Code(LuaOp op, int a, int b, int c) => (uint)op | ((uint)a << 6) | ((uint)c << 14) | ((uint)b << 23);
}
