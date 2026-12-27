using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class ProgressBitsTests
{
    [Theory]
    [InlineData("GetQuestBitFlag8", 3, 5, 32)]
    [InlineData("GetQuestBitFlag16", 2, 4, 64)]
    [InlineData("GetQuestBitFlag16", 10, 5, 64)]
    [InlineData("GetQuestBitFlag24", 1, 3, 128)]
    public void Bit_FoundForItsTarget(string method, double bit, int variable, byte mask)
    {
        LuaProto accept = new()
        {
            Name = "IsAcceptEvent",
            Constants = ["GetQuestSequence", "SEQ_2", "ACTOR0", method, bit],
            Code =
            [
                Code(LuaOp.Self, 6, 1, Constant(0)),
                Code(LuaOp.Call, 6, 3, 2),
                Code(LuaOp.GetTable, 7, 0, Constant(1)),
                Code(LuaOp.Eq, 0, 6, 7),
                Jump(7),
                Code(LuaOp.GetTable, 7, 0, Constant(2)),
                Code(LuaOp.Eq, 0, 3, 7),
                Jump(4),
                Code(LuaOp.Self, 9, 1, Constant(3)),
                Long(LuaOp.LoadK, 12, 4),
                Code(LuaOp.Call, 9, 4, 2),
                Code(LuaOp.Return, 9, 2, 0),
                Code(LuaOp.LoadBool, 9, 1, 0),
                Code(LuaOp.Return, 9, 2, 0),
            ],
        };
        ProgressBits bits = ProgressBits.From(new LuaProto { Protos = [accept] }, new QuestSymbols(new() { ["ACTOR0"] = 1000 }));

        Assert.Equal(new ProgressBits.Tick(variable, mask), bits.Of(2, 1000));
        Assert.Null(bits.Of(2, 1001));
        Assert.Null(bits.Of(3, 1000));
    }

    [Theory]
    [InlineData("GetQuestUI8AL", false, 0, false)]
    [InlineData("GetQuestUI8BH", false, 1, true)]
    [InlineData("GetQuestUI8CL", true, 2, false)]
    public void KillCount_FoundForItsEnemy(string method, bool asDoneCheck, int variable, bool high)
    {
        LuaProto accept = new()
        {
            Name = "IsAcceptEvent",
            Constants = ["ENEMY0", method, 3d],
            Code =
            [
                Code(LuaOp.GetTable, 7, 0, Constant(0)),
                Code(LuaOp.Eq, 0, 3, 7),
                Jump(6),
                Code(LuaOp.Self, 9, 1, Constant(1)),
                Code(LuaOp.Call, 9, 2, 2),
                asDoneCheck ? Code(LuaOp.Le, 0, Constant(2), 9) : Code(LuaOp.Lt, 0, 9, Constant(2)),
                Jump(2),
                Code(LuaOp.LoadBool, 9, 1, 0),
                Code(LuaOp.Return, 9, 2, 0),
                Code(LuaOp.LoadBool, 9, 0, 0),
                Code(LuaOp.Return, 9, 2, 0),
            ],
        };
        ProgressBits bits = ProgressBits.From(new LuaProto { Protos = [accept] }, new QuestSymbols(new() { ["ENEMY0"] = 351 }));

        Assert.Equal(new ProgressBits.Count(variable, high, 3), bits.KillsOf(2, 351));
        Assert.Null(bits.KillsOf(2, 352));
    }

    private static int Constant(int index) => 256 + index;
    private static uint Code(LuaOp op, int a, int b, int c) => (uint)op | ((uint)a << 6) | ((uint)c << 14) | ((uint)b << 23);
    private static uint Long(LuaOp op, int a, int bx) => (uint)op | ((uint)a << 6) | ((uint)bx << 14);
    private static uint Jump(int lines) => Long(LuaOp.Jmp, 0, lines + 131_071);
}
