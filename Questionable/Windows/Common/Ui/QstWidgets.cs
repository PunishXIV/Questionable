using System.Runtime.CompilerServices;
using Dalamud.Interface.Textures.TextureWraps;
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

    public static bool SectionHeader(string label, string id, int? count = null, bool defaultOpen = true)
    {
        ImGuiTreeNodeFlags flags = defaultOpen ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;

        using ImRaii.ColorDisposable headerColor =
            ImRaii.PushColor(ImGuiCol.Header, QstTheme.WithAlpha(QstTheme.Text, 0f));
        using ImRaii.ColorDisposable hoverColor =
            ImRaii.PushColor(ImGuiCol.HeaderHovered, QstTheme.WithAlpha(QstTheme.Text, 0.06f));
        using ImRaii.ColorDisposable activeColor =
            ImRaii.PushColor(ImGuiCol.HeaderActive, QstTheme.WithAlpha(QstTheme.Text, 0.09f));
        using ImRaii.ColorDisposable textColor = ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted);

        string headerLabel = label.ToUpper(CultureInfo.CurrentUICulture);
        bool open = ImGui.CollapsingHeader($"{headerLabel}###{id}", flags);

        if (count != null)
        {
            string countText = count.Value.ToString(CultureInfo.CurrentCulture);
            Vector2 textSize = ImGui.CalcTextSize(countText);
            Vector2 min = ImGui.GetItemRectMin();
            Vector2 max = ImGui.GetItemRectMax();
            float labelEnd = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X * 3
                             + ImGui.CalcTextSize(headerLabel).X;
            Vector2 pos = new(
                min.X + labelEnd + ImGui.GetStyle().ItemInnerSpacing.X * 2,
                min.Y + (max.Y - min.Y - textSize.Y) / 2f);
            ImGui.GetWindowDrawList().AddText(pos, QstTheme.ToU32(QstTheme.TextMuted), countText);
        }

        return open;
    }

    public static void TitleBarPill(string text, Vector4 color, string windowTitle, bool alignCenter = true)
    {
        float frameHeight = ImGui.GetFrameHeight();
        Vector2 windowPos = ImGui.GetWindowPos();
        float windowWidth = ImGui.GetWindowWidth();
        float scale = ImGuiHelpers.GlobalScale;

        Vector2 textSize = ImGui.CalcTextSize(text);
        float dotRadius = 3f * scale;
        Vector2 padding = new(7f * scale, 1.5f * scale);
        float height = Math.Min(textSize.Y + padding.Y * 2f, frameHeight - 4f * scale);
        float width = padding.X * 2f + dotRadius * 2f + 4f * scale + textSize.X;

        string visibleTitle = windowTitle.Split("###")[0];
        float titleStart = ImGui.GetFontSize() + ImGui.GetStyle().FramePadding.X;
        Vector2 topLeft = new(
            windowPos.X + titleStart + (alignCenter ? ImGui.CalcTextSize(visibleTitle).X - 3f * scale : 0f),
            windowPos.Y + (frameHeight - height) / 2f);

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(windowPos, windowPos + new Vector2(windowWidth, frameHeight), intersectWithCurrentClipRect: false);
        drawList.AddRectFilled(topLeft, topLeft + new Vector2(width, height),
            QstTheme.ToU32(QstTheme.WithAlpha(color, 0.15f)), height / 2f);
        drawList.AddCircleFilled(new Vector2(topLeft.X + padding.X + dotRadius, topLeft.Y + height / 2f),
            dotRadius, QstTheme.ToU32(color));
        drawList.AddText(new Vector2(topLeft.X + padding.X + dotRadius * 2f + 4f * scale,
            topLeft.Y + (height - textSize.Y) / 2f), QstTheme.ToU32(color), text);
        drawList.PopClipRect();
    }

    public static void ThinProgressBar(float fraction, Vector4 color, float height = 4f)
    {
        float barHeight = height * ImGuiHelpers.GlobalScale;
        float width = ImGui.GetContentRegionAvail().X;
        float rounding = barHeight / 2f;

        Vector2 pos = ImGui.GetCursorScreenPos();
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pos, pos + new Vector2(width, barHeight),
            QstTheme.ToU32(QstTheme.WithAlpha(color, 0.2f)), rounding);

        float clamped = Math.Clamp(fraction, 0f, 1f);
        if (clamped > 0f)
            drawList.AddRectFilled(pos, pos + new Vector2(width * clamped, barHeight),
                QstTheme.ToU32(color), rounding);

        ImGui.Dummy(new Vector2(0, barHeight));
    }

    public static bool Chip(string text, Vector4 color)
    {
        float scale = ImGuiHelpers.GlobalScale;
        Vector2 textSize = ImGui.CalcTextSize(text);
        Vector2 padding = new(6f * scale, 1f * scale);
        Vector2 size = textSize + padding * 2;

        Vector2 pos = ImGui.GetCursorScreenPos();
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(pos, pos + size, QstTheme.ToU32(QstTheme.WithAlpha(color, 0.13f)), size.Y / 2f);
        drawList.AddText(pos + padding, QstTheme.ToU32(color), text);
        ImGui.Dummy(size);
        return ImGui.IsItemHovered();
    }

    public static bool RailButton(FontAwesomeIcon icon, string label, string? tooltip = null, Vector4? tint = null,
        bool enabled = true, string? countBadge = null, Vector4? badgeColor = null, bool showLabel = false,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
    {
        float size = ImGui.GetFrameHeight();
        bool clicked;
        using (ImRaii.Disabled(!enabled))
        {
            if (showLabel)
                clicked = ImGuiComponentsLocal.IconButtonWithText(icon, label, tint, activeColor: null, hoveredColor: null,
                    file: file, line: line);
            else
                clicked = ImGuiComponentsLocal.IconButton(icon, tint, activeColor: null, hoveredColor: null,
                    new Vector2(size, size), file, line);
        }

        if (!showLabel && countBadge != null)
        {
            Vector2 max = ImGui.GetItemRectMax();
            Vector2 badgeSize = ImGui.CalcTextSize(countBadge);
            Vector2 pos = new(max.X - badgeSize.X - 1f, max.Y - badgeSize.Y + 2f);
            ImGui.GetWindowDrawList().AddText(pos, QstTheme.ToU32(badgeColor ?? QstTheme.TextMuted), countBadge);
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            if (showLabel && tooltip?.Length != 0)
                Tooltip(tooltip ?? string.Empty);
            else
            {
                if (tooltip?.Length != 0)
                    tooltip = $"\n{tooltip}";
                Tooltip($"{label}{tooltip}");
            }
        }

        return clicked && enabled;
    }

    public static SegmentGroupScope SegmentGroup(bool armed) => new(armed);

    public static CardScope Card(Vector4? borderColor = null) => new(borderColor);

    internal static Action<string>? CardStarted;
    internal static IReadOnlySet<string>? MarkedCards;
    internal static bool ScrollToMark;

    public static CardScope TitledCard(string title)
    {
        CardStarted?.Invoke(title);
        bool marked = MarkedCards?.Contains(title) == true;
        ImGui.Spacing();
        if (marked && ScrollToMark)
        {
            ImGui.SetScrollHereY(0f);
            ScrollToMark = false;
        }

        ImGui.TextColored(marked ? QstTheme.Accent : QstTheme.TextMuted, title.ToUpper(CultureInfo.CurrentUICulture));
        return new(marked ? QstTheme.Accent : null);
    }

    internal sealed record MenuPage(string Group, string Id, string Label, FontAwesomeIcon Icon);

    internal sealed class MenuSearch
    {
        public string Text = string.Empty;
        public IReadOnlyDictionary<string, int>? Hits;
        public bool Focus;
    }

    public static PageScope SideMenu(string id, IReadOnlyList<MenuPage> pages, ref string selected, ref bool collapsed,
        IDalamudTextureWrap? logo, MenuSearch? search = null)
    {
        float scale = ImGuiHelpers.GlobalScale;
        string current = selected;
        if (!pages.Any(x => x.Id == current))
            selected = pages[0].Id;

        bool narrow = ImGui.GetContentRegionAvail().X < 560f * scale;
        bool iconsOnly = collapsed || narrow;
        float rowHeight = 36f * scale;
        float width = (iconsOnly ? 60f : 200f) * scale;
        DrawMenuPanel(width);

        using (ImRaii.ChildDisposable menu = ImRaii.Child($"{id}Menu", new Vector2(width, 0), border: false))
        {
            if (menu)
            {
                MenuTitle(logo, iconsOnly, rowHeight);
                if (search != null && iconsOnly)
                {
                    if (MenuRow("SearchMenu", FontAwesomeIcon.Search,
                            narrow ? _L("Widen the window to search settings") : _L("Search settings"), false, true, rowHeight) && !narrow)
                    {
                        collapsed = false;
                        search.Focus = true;
                    }
                }
                else if (search != null)
                {
                    ImGui.SetNextItemWidth(-1);
                    if (search.Focus)
                    {
                        ImGui.SetKeyboardFocusHere();
                        search.Focus = false;
                    }

                    ImGui.InputTextWithHint($"##{id}Search", _L("Search settings"), ref search.Text, 100);
                }

                IReadOnlyDictionary<string, int>? hits = iconsOnly ? null : search?.Hits;
                float listHeight = ImGui.GetContentRegionAvail().Y - (narrow ? 0 : rowHeight + ImGui.GetStyle().ItemSpacing.Y);
                using (ImRaii.ChildDisposable list = ImRaii.Child($"{id}MenuList", new Vector2(0, listHeight), border: false))
                {
                    if (list)
                    {
                        if (hits is { Count: 0 })
                            ImGui.TextColored(QstTheme.TextFaint, _L("No settings found"));

                        string? group = null;
                        foreach (MenuPage page in pages)
                        {
                            if (hits != null && !hits.ContainsKey(page.Id))
                                continue;

                            if (page.Group != group)
                            {
                                group = page.Group;
                                ImGui.Spacing();
                                if (iconsOnly)
                                    ImGui.Separator();
                                else
                                {
                                    ImGui.SetWindowFontScale(0.85f);
                                    ImGui.TextColored(QstTheme.TextFaint, group.ToUpper(CultureInfo.CurrentUICulture));
                                    ImGui.SetWindowFontScale(1f);
                                }
                            }

                            string? badge = hits?[page.Id].ToString(CultureInfo.CurrentCulture);
                            if (MenuRow(page.Id, page.Icon, page.Label, page.Id == selected, iconsOnly, rowHeight, badge))
                                selected = page.Id;
                            ImGui.Dummy(new Vector2(0, 2f * scale));
                        }
                    }
                }

                if (!narrow && MenuRow("CollapseMenu", collapsed ? FontAwesomeIcon.AngleDoubleRight : FontAwesomeIcon.AngleDoubleLeft,
                        collapsed ? _L("Expand menu") : _L("Collapse menu"), false, iconsOnly, rowHeight))
                    collapsed = !collapsed;
            }
        }

        ImGui.SameLine();
        string open = selected;
        return new PageScope(id, pages.First(x => x.Id == open).Label);
    }

    // The window's own clip rect stops at its padding, so the panel needs a wider one to reach the edges.
    private static void DrawMenuPanel(float width)
    {
        ImGuiStylePtr style = ImGui.GetStyle();
        Vector2 window = ImGui.GetWindowPos();
        float left = window.X + style.WindowBorderSize;
        float top = window.Y + ImGui.GetCursorStartPos().Y - style.WindowPadding.Y;
        float right = ImGui.GetCursorScreenPos().X + width + style.ItemSpacing.X / 2f;
        float bottom = window.Y + ImGui.GetWindowSize().Y - style.WindowBorderSize;

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        drawList.PushClipRect(new Vector2(left, top), new Vector2(right + 1, bottom), false);
        drawList.AddRectFilled(new Vector2(left, top), new Vector2(right, bottom), QstTheme.ToU32(QstTheme.PanelDark),
            style.WindowRounding, ImDrawFlags.RoundCornersBottomLeft);
        drawList.AddLine(new Vector2(right, top), new Vector2(right, bottom), QstTheme.ToU32(QstTheme.Edge));
        drawList.PopClipRect();
    }

    private static void MenuTitle(IDalamudTextureWrap? logo, bool iconsOnly, float height)
    {
        float scale = ImGuiHelpers.GlobalScale;
        Vector2 pos = ImGui.GetCursorScreenPos();
        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        float size = 36f * scale;
        height = MathF.Max(height, size);
        float x = iconsOnly ? pos.X + (ImGui.GetContentRegionAvail().X - size) / 2f : pos.X;
        if (logo != null)
            drawList.AddImage(logo.Handle, new Vector2(x, pos.Y + (height - size) / 2f), new Vector2(x + size, pos.Y + (height + size) / 2f));
        else
        {
            using (ImRaii.PushFont(UiBuilder.IconFont))
            {
                string icon = FontAwesomeIcon.QuestionCircle.ToIconString();
                Vector2 iconSize = ImGui.CalcTextSize(icon);
                drawList.AddText(new Vector2(x + (size - iconSize.X) / 2f, pos.Y + (height - iconSize.Y) / 2f),
                    QstTheme.ToU32(QstTheme.Accent), icon);
            }
        }

        if (!iconsOnly)
        {
            const string name = "Questionable";
            Vector2 textSize = ImGui.CalcTextSize(name);
            drawList.AddText(new Vector2(x + size + 8f * scale, pos.Y + (height - textSize.Y) / 2f), QstTheme.ToU32(QstTheme.Text), name);
        }

        ImGui.Dummy(new Vector2(ImGui.GetContentRegionAvail().X, height));
    }

    private static bool MenuRow(string id, FontAwesomeIcon icon, string label, bool active, bool iconsOnly, float height,
        string? badge = null)
    {
        float scale = ImGuiHelpers.GlobalScale;
        Vector2 pos = ImGui.GetCursorScreenPos();
        Vector2 size = new(ImGui.GetContentRegionAvail().X, height);
        bool clicked = ImGui.InvisibleButton(id, size);
        bool hovered = ImGui.IsItemHovered();

        ImDrawListPtr drawList = ImGui.GetWindowDrawList();
        if (active || hovered)
            drawList.AddRectFilled(pos, pos + size, QstTheme.ToU32(active ? QstTheme.AccentSoft : QstTheme.CardHovered), 8f * scale);
        if (active)
        {
            float barTop = pos.Y + height / 4f;
            drawList.AddRectFilledMultiColor(new Vector2(pos.X, barTop), new Vector2(pos.X + 3f * scale, barTop + height / 2f),
                QstTheme.ToU32(QstTheme.AccentFrom), QstTheme.ToU32(QstTheme.AccentFrom),
                QstTheme.ToU32(QstTheme.AccentTo), QstTheme.ToU32(QstTheme.AccentTo));
        }

        string glyph = icon.ToIconString();
        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            Vector2 iconSize = ImGui.CalcTextSize(glyph);
            drawList.AddText(pos + (new Vector2(height) - iconSize) / 2f,
                QstTheme.ToU32(active ? QstTheme.Accent : hovered ? QstTheme.Text : QstTheme.TextMuted), glyph);
        }

        if (iconsOnly)
        {
            if (hovered)
                Tooltip(label);
        }
        else
        {
            Vector2 textSize = ImGui.CalcTextSize(label);
            drawList.AddText(new Vector2(pos.X + height + 2f * scale, pos.Y + (height - textSize.Y) / 2f),
                QstTheme.ToU32(active || hovered ? QstTheme.Text : QstTheme.TextMuted), label);
            if (badge != null)
            {
                Vector2 badgeSize = ImGui.CalcTextSize(badge);
                drawList.AddText(new Vector2(pos.X + size.X - badgeSize.X - 10f * scale, pos.Y + (height - badgeSize.Y) / 2f),
                    QstTheme.ToU32(QstTheme.TextFaint), badge);
            }
        }

        return clicked;
    }

    internal ref struct PageScope : IDisposable
    {
        private static readonly string Version = $"v{typeof(QstWidgets).Assembly.GetName().Version!.ToString(4)}";
        private readonly bool _visible;

        internal PageScope(string id, string title)
        {
            ImGui.BeginGroup();
            float top = ImGui.GetCursorPosY();
            float barHeight = 52f * ImGuiHelpers.GlobalScale;
            ImGui.SetCursorPosY(top + (barHeight - ImGui.GetTextLineHeight()) / 2f);
            ImGui.TextUnformatted(title);
            ImGui.SameLine();
            ImGui.SetCursorPosX(ImGui.GetContentRegionMax().X - ImGui.CalcTextSize(Version).X);
            ImGui.TextColored(QstTheme.TextFaint, Version);
            ImGui.SetCursorPosY(top + barHeight);
            ImGui.Separator();
            _visible = ImGui.BeginChild($"{id}Page", Vector2.Zero, false);
        }

        public static implicit operator bool(PageScope scope) => scope._visible;

        public void Dispose()
        {
            ImGui.EndChild();
            ImGui.EndGroup();
        }
    }

    internal sealed class CardScope : IDisposable
    {
        private readonly Vector2 _topLeft;
        private readonly float _width;
        private readonly float _padding;
        private readonly Vector4 _borderColor;

        internal CardScope(Vector4? borderColor)
        {
            _padding = 7f * ImGuiHelpers.GlobalScale;
            _topLeft = ImGui.GetCursorScreenPos();
            _width = ImGui.GetContentRegionAvail().X;
            _borderColor = borderColor ?? QstTheme.Edge;

            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);
            ImGui.SetCursorScreenPos(_topLeft + new Vector2(_padding, _padding));
            ImGui.BeginGroup();
        }

        public void Dispose()
        {
            ImGui.EndGroup();
            Vector2 contentMax = ImGui.GetItemRectMax();
            Vector2 bottomRight = new(_topLeft.X + _width, contentMax.Y + _padding);

            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSetCurrent(0);
            float rounding = 6f * ImGuiHelpers.GlobalScale;
            drawList.AddRectFilled(_topLeft, bottomRight, QstTheme.ToU32(QstTheme.CardBg), rounding);
            drawList.AddRect(_topLeft, bottomRight, QstTheme.ToU32(_borderColor), rounding);
            drawList.ChannelsMerge();

            ImGui.SetCursorScreenPos(new Vector2(_topLeft.X, bottomRight.Y));
            ImGui.Dummy(new Vector2(0, 0));
        }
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
        private readonly bool _armed;

        internal SegmentGroupScope(bool armed)
        {
            _armed = armed;
            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSplit(2);
            drawList.ChannelsSetCurrent(1);

            _spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing,
                new Vector2(1f * ImGuiHelpers.GlobalScale, ImGui.GetStyle().ItemSpacing.Y));
            if (armed)
                _armedTint = ImRaii.PushColor(ImGuiCol.Button, QstTheme.WithAlpha(QstTheme.Accent, 0.15f));
            ImGui.BeginGroup();
        }

        public void Dispose()
        {
            ImGui.EndGroup();
            _armedTint?.Dispose();
            _spacing.Dispose();

            float inset = 2f * ImGuiHelpers.GlobalScale;
            Vector2 min = ImGui.GetItemRectMin() - new Vector2(inset, inset);
            Vector2 max = ImGui.GetItemRectMax() + new Vector2(inset, inset);

            ImDrawListPtr drawList = ImGui.GetWindowDrawList();
            drawList.ChannelsSetCurrent(0);
            float rounding = 6f * ImGuiHelpers.GlobalScale;
            drawList.AddRectFilled(min, max, QstTheme.ToU32(QstTheme.InputBg), rounding);
            drawList.AddRect(min, max,
                QstTheme.ToU32(_armed ? QstTheme.WithAlpha(QstTheme.Accent, 0.55f) : QstTheme.Edge), rounding);
            drawList.ChannelsMerge();
        }
    }
}
