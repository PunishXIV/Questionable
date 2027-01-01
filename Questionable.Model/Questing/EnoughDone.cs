using System.Collections.Generic;
namespace Questionable.Model.Questing;

public sealed class EnoughDone(int needed, IReadOnlyList<(int Variable, byte Mask)> bits)
{
    public int Needed => needed;
    public IReadOnlyList<(int Variable, byte Mask)> Bits => bits;
}
