using Lumina.Excel.Sheets;

namespace Questionable.Windows.Utils;

internal sealed class ItemBlacklistSelector(IDataManager dataManager)
{
    private const int MaxResults = 50;
    private string _searchString = string.Empty;
    private string? _matchedFor;
    private int _matchedBlacklistCount;
    private List<(uint Id, string Name)> _matches = [];

    public Action<uint>? OnSelect { private get; set; }

    private void FindMatches(IReadOnlySet<uint> blacklist)
    {
        _matchedFor = _searchString;
        _matchedBlacklistCount = blacklist.Count;
        _matches = [];
        foreach (Item item in dataManager.GetExcelSheet<Item>())
        {
            if (item.RowId == 0 || blacklist.Contains(item.RowId))
                continue;

            string name = item.Name.ToString(null, CultureInfo.CurrentCulture);
            if (!name.Contains(_searchString, StringComparison.CurrentCultureIgnoreCase) &&
                !item.RowId.ToString(CultureInfo.InvariantCulture).Contains(_searchString, StringComparison.Ordinal))
                continue;

            _matches.Add((item.RowId, name));
            if (_matches.Count >= MaxResults)
                return;
        }
    }

    public void DrawSelection(IReadOnlySet<uint> blacklist)
    {
        if (OnSelect == null)
            throw new InvalidOperationException("OnSelect must be set before drawing the item selector.");

        ImGui.SetNextItemWidth(Genesis.Widgets.Available);
        if (!ImGui.BeginCombo("##ItemBlacklistSelection", _L("Add item..."), ImGuiComboFlags.HeightLarge))
            return;

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        bool addFirst = ImGui.InputTextWithHint("##filter", _L("Search by name or item ID..."), ref _searchString, 256,
            ImGuiInputTextFlags.AutoSelectAll | ImGuiInputTextFlags.EnterReturnsTrue);

        if (string.IsNullOrWhiteSpace(_searchString))
        {
            ImGui.TextDisabled(_L("Type an item name or ID to search."));
        }
        else
        {
            int shown = 0;
            if (uint.TryParse(_searchString, out uint itemId) &&
                !blacklist.Contains(itemId))
            {
                Item? itemById = dataManager.GetExcelSheet<Item>()?.GetRowOrDefault(itemId);
                if (itemById != null &&
                    (ImGui.Selectable($"{itemById.Value.Name} ({itemId})") || addFirst))
                {
                    OnSelect(itemId);
                    if (addFirst)
                    {
                        ImGui.CloseCurrentPopup();
                        addFirst = false;
                    }
                }
            }

            if (!string.Equals(_matchedFor, _searchString, StringComparison.Ordinal) || _matchedBlacklistCount != blacklist.Count)
                FindMatches(blacklist);

            foreach ((uint id, string name) in _matches)
            {
                if (ImGui.Selectable($"{name} ({id})") || addFirst)
                {
                    OnSelect(id);
                    if (addFirst)
                    {
                        ImGui.CloseCurrentPopup();
                        addFirst = false;
                    }
                }

                if (++shown >= MaxResults)
                {
                    ImGui.TextDisabled(_LF("Showing first {0} matches — refine your search.", MaxResults));
                    break;
                }
            }
        }

        ImGui.EndCombo();
        ImGui.Spacing();
    }
}
