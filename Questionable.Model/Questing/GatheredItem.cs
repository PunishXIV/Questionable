namespace Questionable.Model.Questing;

public sealed class GatheredItem
{
    public uint ItemId { get; set; }
    // Left out in a path means 0.
    public uint AlternativeItemId { get; set; }
    public int ItemCount { get; set; }
    // Left out in a path means 0.
    public ushort Collectability { get; set; }
}

