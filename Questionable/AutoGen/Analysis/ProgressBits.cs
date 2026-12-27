using Questionable.AutoGen.Lua;

namespace Questionable.AutoGen.Analysis;

// Targets that count set a progress bit of their own; companions and lifts never do (4360, 4395).
internal sealed class ProgressBits(LuaProto? accept, LuaProto? announce, QuestSymbols symbols)
{
    private const int MaxSteps = 20_000;
    private const int JumpOffset = 131_071;

    private static readonly object Quest = new(), Unknown = new();

    private readonly HashSet<Count> _counts = [];
    private int _steps;

    private sealed record Method(string Name);
    private sealed record Counter(int Variable, bool High);

    // Mask is 0 for a target without a bit.
    internal readonly record struct Tick(int Variable, byte Mask);

    internal readonly record struct Count(int Variable, bool High, byte Needed);

    internal static ProgressBits From(LuaProto script, QuestSymbols symbols) => new(Find(script, "IsAcceptEvent"), Find(script, "IsAnnounce"), symbols);

    // Some targets only have their bit in the icon function. Null: the script can't be read.
    internal Tick? Of(byte stage, uint target) =>
        Read(accept, stage, target) is { Mask: > 0 } own ? own : Read(announce, stage, target);

    internal Count? KillsOf(byte stage, uint enemy)
    {
        _counts.Clear();
        Read(accept, stage, enemy);
        return _counts.Count == 1 ? _counts.Single() : null;
    }

    internal static LuaProto? Find(LuaProto proto, string name) =>
        string.Equals(proto.Name, name, StringComparison.Ordinal) ? proto : proto.Protos.Select(x => Find(x, name)).FirstOrDefault(x => x != null);

    private Tick? Read(LuaProto? function, byte stage, uint target)
    {
        if (function == null)
            return null;

        object?[] values = new object?[256];
        Array.Fill(values, Unknown);
        values[0] = Quest;
        values[3] = (double)target;
        _steps = 0;
        return Run(function, values, 0, stage);
    }

    private Tick? Run(LuaProto function, object?[] values, int line, byte stage)
    {
        while (line >= 0 && line < function.Code.Count && ++_steps < MaxSteps)
        {
            uint code = function.Code[line++];
            int a = LuaInstruction.A(code), b = LuaInstruction.B(code), c = LuaInstruction.C(code);
            bool? holds;
            bool expected = a != 0;
            switch (LuaInstruction.Op(code))
            {
                case LuaOp.Move:
                    values[a] = values[b];
                    continue;
                case LuaOp.LoadK:
                    values[a] = function.Constants[LuaInstruction.Bx(code)];
                    continue;
                case LuaOp.LoadBool:
                    values[a] = b != 0;
                    line += c != 0 ? 1 : 0;
                    continue;
                case LuaOp.GetTable:
                    values[a] = values[b] == Quest && Get(c) is string name && (symbols.SequenceValue(name) ?? symbols.Value(name)) is { } value
                        ? (double)value : Unknown;
                    continue;
                case LuaOp.Self:
                    values[a] = Get(c) is string method ? new Method(method) : Unknown;
                    continue;
                case LuaOp.Call:
                    if (values[a] is Method { Name: var called } && called.StartsWith("GetQuestBitFlag", StringComparison.Ordinal))
                        return values[a + 3] is double bit and >= 1 && int.TryParse(called["GetQuestBitFlag".Length..], CultureInfo.InvariantCulture, out int width) && bit <= width
                            ? new Tick(6 - (width / 8) + (((int)bit - 1) / 8), (byte)(128 >> (((int)bit - 1) % 8))) : null;
                    values[a] = values[a] switch
                    {
                        Method { Name: "GetQuestSequence" } => (double)stage,
                        Method { Name: [.. "GetQuestUI8", >= 'A' and <= 'F' and var variable, ('H' or 'L') and var half] } => new Counter(variable - 'A', half == 'H'),
                        _ => Unknown,
                    };
                    continue;
                case LuaOp.Add or LuaOp.Sub or LuaOp.Mul:
                    values[a] = Unknown;
                    continue;
                case LuaOp.Jmp:
                    line += LuaInstruction.Bx(code) - JumpOffset;
                    continue;
                case LuaOp.Return:
                    return default(Tick);
                case LuaOp.Eq:
                    holds = Get(b) == Unknown || Get(c) == Unknown || Get(b) is Counter || Get(c) is Counter ? null : Equals(Get(b), Get(c));
                    break;
                case LuaOp.Lt:
                    holds = Get(b) is double less && Get(c) is double more ? less < more : null;
                    Counted(Get(b), Get(c));
                    break;
                case LuaOp.Le:
                    holds = Get(b) is double low && Get(c) is double high ? low <= high : null;
                    Counted(Get(c), Get(b));
                    break;
                case LuaOp.Test:
                    holds = values[a] == Unknown ? null : values[a] is not (null or false);
                    expected = c != 0;
                    break;
                default:
                    return null;
            }

            if (holds != null)
                line += holds != expected ? 1 : 0;
            else if (Run(function, [.. values], line + 1, stage) is not { Mask: 0 } and var skipped)
                return skipped;
        }

        return null;

        void Counted(object? counter, object? needed)
        {
            if (counter is Counter { } read && needed is double and >= 1 and <= 15 and var count)
                _counts.Add(new(read.Variable, read.High, (byte)count));
        }

        object? Get(int rk) => LuaInstruction.IsConstant(rk) ? function.Constants[LuaInstruction.ConstantIndex(rk)] : values[rk];
    }
}
