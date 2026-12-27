using System.Runtime.CompilerServices;
using Dalamud.Interface.Utility;

namespace Questionable.Windows.Common.Ui;

internal static class QstWidgets
{
    public static void Tooltip(string text)
    {
        using var tooltip = ImRaii.Tooltip();
        using var wrap = ImRaii.TextWrapPos(ImGui.GetFontSize() * 35);
        ImGui.TextUnformatted(text);
    }

    public static bool SectionHeader(string label, string id, int? count = null, bool defaultOpen = true) =>
        Genesis.Widgets.FoldSection($"{label}{(count is { } number ? string.Create(CultureInfo.CurrentCulture, $" ({number})") : "")}###{id}", defaultOpen);

    public static bool SavedSection(string label, string id, int? count = null, bool defaultOpen = true)
    {
        Configuration configuration = Configuration.Instance();
        bool wasOpen = configuration.OpenSections.GetValueOrDefault(id, defaultOpen);
        bool open = SectionHeader(label, id, count, wasOpen);
        if (open != wasOpen)
        {
            configuration.OpenSections[id] = open;
            configuration.Save();
        }

        return open;
    }

    public static void TitleBarPill(string text, Vector4 color, string windowTitle, bool alignCenter = true)
    {
        float frameHeight = ImGui.GetFrameHeight();
        Vector2 windowPos = ImGui.GetWindowPos();
        float windowWidth = ImGui.GetWindowWidth();
        float scale = ImGuiHelpers.GlobalScale;

        float textHeight = ImGui.GetTextLineHeight();
        float block = MathF.Round(7f * scale);
        string visibleTitle = windowTitle.Split("###")[0];
        float titleStart = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X;
        Vector2 topLeft = new(
            windowPos.X + titleStart + (alignCenter ? ImGui.CalcTextSize(visibleTitle).X + 6f * scale : 0f),
            MathF.Round(windowPos.Y + (frameHeight - block) / 2f));

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(windowPos, windowPos + new Vector2(windowWidth, frameHeight), intersectWithCurrentClipRect: false);
        drawList.AddRectFilled(topLeft, topLeft + new Vector2(block), QstTheme.ToU32(color));
        drawList.AddText(new Vector2(topLeft.X + block + 6f * scale, windowPos.Y + (frameHeight - textHeight) / 2f), QstTheme.ToU32(color), text);
        drawList.PopClipRect();
    }

    public static void ThinProgressBar(float fraction, Vector4 color) => Genesis.Widgets.Bar(fraction, Genesis.Widgets.Available, color);

    public static bool TickBox(string id, ref bool value)
    {
        using ImRaii.IdDisposable pushed = ImRaii.PushId(id);
        return Genesis.Widgets.Check("", ref value);
    }

    private static float ListRowPadding => Genesis.Theme.UseDalamudTheme ? 0f : 5f * ImGuiHelpers.GlobalScale;

    public static float ListRowGap => Genesis.Theme.UseDalamudTheme ? ImGui.GetStyle().ItemSpacing.Y : 2f * ImGuiHelpers.GlobalScale;

    public static float ListHeight(int rows) => (ImGui.GetTextLineHeight() + ListRowPadding * 2f + ListRowGap) * rows;

    public static bool ListRow(string id, string left, string middle, string right, float leftWidth, bool current = false, string? tooltip = null)
    {
        float scale = ImGuiHelpers.GlobalScale;
        float line = ImGui.GetTextLineHeight();
        float padding = 8f * scale;
        float width = Genesis.Widgets.Available;
        Vector2 pos = ImGui.GetCursorScreenPos();
        bool clicked = Genesis.Widgets.ListRow(id, line + ListRowPadding * 2f, current);
        bool hovered = ImGui.IsItemHovered();
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        float top = pos.Y + ListRowPadding;
        float rightWidth = ImGui.CalcTextSize(right).X;
        float room = width - leftWidth - rightWidth - padding * 3f;
        Vector4 text = current ? QstTheme.Accent : QstTheme.Text;
        drawList.AddText(new Vector2(pos.X + padding, top), QstTheme.ToU32(current ? text : QstTheme.TextMuted), left);
        drawList.AddText(new Vector2(pos.X + padding + leftWidth, top), QstTheme.ToU32(text), FitText(middle, room, x => ImGui.CalcTextSize(x).X));
        drawList.AddText(new Vector2(pos.X + width - padding - rightWidth, top), QstTheme.ToU32(QstTheme.TextMuted), right);
        if (hovered && (tooltip != null || ImGui.CalcTextSize(middle).X > room))
            Tooltip(tooltip ?? middle);
        return clicked;
    }

    internal static string FitText(string text, float width, Func<string, float> measure)
    {
        if (measure(text) <= width)
            return text;

        int length = text.Length;
        while (length > 0 && measure(text[..length].TrimEnd() + "...") > width)
            length--;
        return length == 0 ? string.Empty : text[..length].TrimEnd() + "...";
    }

    public static bool Chip(string text, Vector4 color)
    {
        Genesis.Widgets.Chip(text, color);
        return ImGui.IsItemHovered();
    }

    public static void SameLineIfFits(float width)
    {
        float right = ImGui.GetCursorScreenPos().X + Genesis.Widgets.Available;
        if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + width <= right)
            ImGui.SameLine();
    }

    public static bool RailButton(FontAwesomeIcon icon, string label, string? tooltip = null, Vector4? tint = null,
        bool enabled = true, string? countBadge = null, Vector4? badgeColor = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        float size = ImGui.GetFrameHeight();
        bool clicked;
        using (ImRaii.Disabled(!enabled))
        {
            clicked = ImGuiComponentsLocal.IconButton(icon, tint, activeColor: null, hoveredColor: null,
                new Vector2(size, size), file, line);
        }

        if (countBadge != null)
        {
            Vector2 max = ImGui.GetItemRectMax();
            Vector2 badgeSize = ImGui.CalcTextSize(countBadge);
            Vector2 pos = new(max.X - badgeSize.X - 1f, max.Y - badgeSize.Y + 2f);
            ImGui.GetWindowDrawList().AddText(pos, QstTheme.ToU32(badgeColor ?? QstTheme.TextMuted), countBadge);
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (tooltip?.Length != 0)
                tooltip = $"\n{tooltip}";
            Tooltip($"{label}{tooltip}");
        }

        return clicked && enabled;
    }

    public static SegmentGroupScope SegmentGroup(bool armed, int count) => new(armed, count);

    public static float SegmentWidth(int count) =>
        count * ImGui.GetFrameHeight() + (count + 3) * ImGuiHelpers.GlobalScale;

    public static Genesis.Widgets.CardScope Card(bool highlighted = false) => Genesis.Widgets.Card(null, highlighted);

    internal static Action<string>? CardStarted;
    internal static IReadOnlySet<string>? MarkedCards;
    internal static bool ScrollToMark;

    // Only a section the settings search found gets a card around it.
    public static IDisposable Section(string title)
    {
        CardStarted?.Invoke(title);
        if (MarkedCards?.Contains(title) != true)
            return new SectionScope(title);

        if (ScrollToMark)
        {
            ImGui.SetScrollHereY(0f);
            ScrollToMark = false;
        }

        return Genesis.Widgets.Card(title, highlighted: true);
    }

    private sealed class SectionScope : IDisposable
    {
        internal SectionScope(string title)
        {
            Genesis.Widgets.Section(title);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Genesis.Widgets.Available);
        }

        public void Dispose() => ImGui.PopTextWrapPos();
    }

    private static readonly string Version = $"v{typeof(QstWidgets).Assembly.GetName().Version!.ToString(4)}";

    public static Genesis.MenuTexts MenuTexts => new("Questionable", _L("Search settings"), _L("No settings found"),
        _L("Collapse menu"), _L("Expand menu"), _L("Widen the window to search settings"));

    public static Genesis.SideMenu.PageScope MenuPage(Genesis.SideMenu menu, string title, Action? themeChanged = null)
    {
        if (themeChanged != null)
        {
            Vector2 start = ImGui.GetCursorPos();
            float left = start.X + ImGui.GetContentRegionAvail().X - ImGui.CalcTextSize(Version).X -
                         Genesis.Widgets.ThemeDotsWidth - ImGui.GetStyle().ItemSpacing.X;
            float dotsHeight = ImGui.GetFrameHeight() - 10f * ImGuiHelpers.GlobalScale;
            ImGui.SetCursorPos(new Vector2(left, start.Y + (ImGui.GetTextLineHeight() - dotsHeight) / 2f));
            if (Genesis.Widgets.ThemeDots(choice => choice == Genesis.ThemeChoice.Dalamud
                    ? _L("Dalamud theme: the colors you set in Dalamud")
                    : _LF("{0} theme", choice)))
                themeChanged();
            ImGui.SetCursorPos(start);
        }

        return menu.Page(title, Version);
    }

    public static bool SegmentToggle(FontAwesomeIcon icon, bool active, string tooltipOn, string tooltipOff,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        float size = ImGui.GetFrameHeight();
        Vector4? tint = active ? QstTheme.Accent : null;
        bool clicked = ImGuiComponentsLocal.IconButton(icon, tint, activeColor: null, hoveredColor: null,
            new Vector2(size, size), file, line);

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Tooltip(active ? tooltipOn : tooltipOff);

        return clicked;
    }

    internal sealed class SegmentGroupScope : IDisposable
    {
        private readonly ImRaii.StyleDisposable _spacing;
        private readonly ImRaii.ColorDisposable? _armedTint;

        internal SegmentGroupScope(bool armed, int count)
        {
            float scale = ImGuiHelpers.GlobalScale;
            Vector2 inset = new(2f * scale);
            Vector2 min = ImGui.GetCursorScreenPos() - inset with { X = 0f };
            Vector2 max = min + new Vector2(SegmentWidth(count), ImGui.GetFrameHeight() + inset.Y * 2f);
            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.AddRectFilled(min, max, QstTheme.ToU32(QstTheme.InputBg), 2f * scale);
            drawList.AddRect(min, max,
                QstTheme.ToU32(armed ? QstTheme.WithAlpha(QstTheme.Accent, 0.55f) : QstTheme.Edge), 2f * scale);

            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + inset.X);
            _spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(1f * scale, ImGui.GetStyle().ItemSpacing.Y));
            if (armed)
                _armedTint = ImRaii.PushColor(ImGuiCol.Button, QstTheme.WithAlpha(QstTheme.Accent, 0.15f));
            ImGui.BeginGroup();
        }

        public void Dispose()
        {
            ImGui.EndGroup();
            _armedTint?.Dispose();
            _spacing.Dispose();
        }
    }
}
