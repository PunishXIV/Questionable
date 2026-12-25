using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

internal static class CollectGoal
{
    // GetTodoArgs counts an item with GetNumOfItems(ITEM, ...) and returns the target as the next constant (4040: 15).
    internal static IEnumerable<(string Item, uint Count)> Read(LuaProto script)
    {
        foreach (LuaProto proto in Functions(script).Where(x =>
                     string.Equals(x.Name, "GetTodoArgs", StringComparison.OrdinalIgnoreCase)))
        {
            for (int i = 0; i < proto.Code.Count; i++)
            {
                if (LuaInstruction.Op(proto.Code[i]) != LuaOp.Self || Key(proto, proto.Code[i]) is not "GetNumOfItems")
                    continue;

                string? item = null;
                int j = i + 1;
                for (; j < proto.Code.Count && LuaInstruction.Op(proto.Code[j]) != LuaOp.Call; j++)
                    item ??= Key(proto, proto.Code[j]) is { } symbol && symbol.Contains("ITEM", StringComparison.Ordinal) ? symbol : null;

                for (j++; item != null && j < proto.Code.Count; j++)
                {
                    LuaOp op = LuaInstruction.Op(proto.Code[j]);
                    if (op == LuaOp.LoadK && proto.Constants[LuaInstruction.Bx(proto.Code[j])] is double count && count >= 1)
                    {
                        yield return (item, (uint)count);
                        break;
                    }

                    if (op is LuaOp.Return or LuaOp.Self)
                        break;
                }
            }
        }
    }

    private static string? Key(LuaProto proto, uint instruction) =>
        LuaInstruction.Op(instruction) is LuaOp.GetTable or LuaOp.Self && LuaInstruction.IsConstant(LuaInstruction.C(instruction))
            ? proto.ConstantString(LuaInstruction.ConstantIndex(LuaInstruction.C(instruction)))
            : null;

    private static IEnumerable<LuaProto> Functions(LuaProto proto) =>
        proto.Protos.SelectMany(x => Functions(x).Prepend(x));
}
