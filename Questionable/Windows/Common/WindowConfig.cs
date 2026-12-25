namespace Questionable.Windows.Common;

public class WindowConfig
{
    public bool IsPinned { get; set; }
    public bool IsClickthrough { get; set; }
    public int? Alpha { get; set; }
    public string Page { get; set; } = string.Empty;
    public bool MenuCollapsed { get; set; }
}
