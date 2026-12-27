using System.Collections.Generic;
namespace Questionable.Model.Questing;

public class DutyOptions
{
    public bool Enabled { get; set; }
    public uint ContentFinderConditionId { get; set; }
    public bool LowPriority { get; set; }
    public bool? CanUnsync { get; set; }
    public IList<string> Notes { get; set; } = [];
}
