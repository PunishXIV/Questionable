namespace Questionable.Windows.Common.Ui;

internal static class QstTheme
{
    public static readonly Vector4 Accent = Rgb(255, 115, 88);
    public static readonly Vector4 AccentActive = Rgb(255, 138, 108);
    public static readonly Vector4 AccentSoft = Rgba(255, 115, 88, 0.16f);
    public static readonly Vector4 AccentFrom = Rgb(255, 149, 67);
    public static readonly Vector4 AccentTo = Rgb(255, 81, 110);
    public static readonly Vector4 Danger = Rgb(229, 72, 77);
    public static readonly Vector4 Amber = Rgb(245, 197, 66);
    public static readonly Vector4 Success = Rgb(61, 214, 140);
    public static readonly Vector4 Info = Rgb(111, 174, 230);
    public static readonly Vector4 Special = Rgb(181, 144, 232);
    public static readonly Vector4 SpecialButton = Rgb(112, 72, 180);
    public static readonly Vector4 SuccessButton = Rgb(44, 122, 70);

    public static readonly Vector4 Text = Rgb(237, 237, 237);
    public static readonly Vector4 TextMuted = Rgb(163, 163, 163);
    public static readonly Vector4 InputBg = Rgb(15, 15, 15);
    public static readonly Vector4 Edge = Rgb(43, 43, 43);
    public static readonly Vector4 EdgeStrong = Rgb(64, 64, 64);
    public static readonly Vector4 CardBg = Rgb(28, 28, 28);
    public static readonly Vector4 CardHovered = Rgb(36, 36, 36);
    public static readonly Vector4 CardActive = Rgb(44, 44, 44);

    public static readonly Vector4 TextFaint = Rgb(107, 107, 107);

    public static readonly Vector4 PanelBg = Rgba(21, 21, 21, 0.96f);
    public static readonly Vector4 PanelDark = Rgb(15, 15, 15);
    public static readonly Vector4 Raised = Rgb(46, 46, 46);
    public static readonly Vector4 RaisedHovered = Rgb(56, 56, 56);
    public static readonly Vector4 RaisedActive = Rgb(66, 66, 66);

    public static Vector4 WithAlpha(Vector4 color, float alpha) => color with { W = alpha };

    public static uint ToU32(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    public static WindowStyleScope PushWindowStyle() => new();

    internal sealed class WindowStyleScope : IDisposable
    {
        private readonly ImRaii.ColorDisposable _colors;
        private readonly ImRaii.StyleDisposable _styles;

        internal WindowStyleScope()
        {
            _colors = ImRaii.PushColor(ImGuiCol.WindowBg, PanelBg)
                .Push(ImGuiCol.PopupBg, CardBg)
                .Push(ImGuiCol.Border, EdgeStrong)
                .Push(ImGuiCol.Separator, Edge)
                .Push(ImGuiCol.SeparatorHovered, EdgeStrong)
                .Push(ImGuiCol.SeparatorActive, Accent)
                .Push(ImGuiCol.FrameBg, InputBg)
                .Push(ImGuiCol.FrameBgHovered, Rgb(23, 23, 23))
                .Push(ImGuiCol.FrameBgActive, Rgb(31, 31, 31))
                .Push(ImGuiCol.TitleBg, PanelDark)
                .Push(ImGuiCol.TitleBgActive, PanelDark)
                .Push(ImGuiCol.TitleBgCollapsed, PanelDark)
                .Push(ImGuiCol.Button, Raised)
                .Push(ImGuiCol.ButtonHovered, RaisedHovered)
                .Push(ImGuiCol.ButtonActive, RaisedActive)
                .Push(ImGuiCol.Header, AccentSoft)
                .Push(ImGuiCol.HeaderHovered, CardHovered)
                .Push(ImGuiCol.HeaderActive, CardActive)
                .Push(ImGuiCol.Tab, Vector4.Zero)
                .Push(ImGuiCol.TabHovered, CardHovered)
                .Push(ImGuiCol.TabActive, AccentSoft)
                .Push(ImGuiCol.TabUnfocused, Vector4.Zero)
                .Push(ImGuiCol.TabUnfocusedActive, AccentSoft)
                .Push(ImGuiCol.CheckMark, Accent)
                .Push(ImGuiCol.SliderGrab, Accent)
                .Push(ImGuiCol.SliderGrabActive, AccentActive)
                .Push(ImGuiCol.ScrollbarBg, Vector4.Zero)
                .Push(ImGuiCol.ScrollbarGrab, EdgeStrong)
                .Push(ImGuiCol.ScrollbarGrabHovered, TextFaint)
                .Push(ImGuiCol.ScrollbarGrabActive, TextMuted)
                .Push(ImGuiCol.TextSelectedBg, WithAlpha(Accent, 0.35f))
                .Push(ImGuiCol.Text, Text)
                .Push(ImGuiCol.TextDisabled, TextFaint);

            _styles = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 8f)
                .Push(ImGuiStyleVar.ChildRounding, 8f)
                .Push(ImGuiStyleVar.FrameRounding, 4f)
                .Push(ImGuiStyleVar.PopupRounding, 8f)
                .Push(ImGuiStyleVar.GrabRounding, 4f)
                .Push(ImGuiStyleVar.TabRounding, 4f)
                .Push(ImGuiStyleVar.ScrollbarRounding, 12f)
                .Push(ImGuiStyleVar.FrameBorderSize, 1f)
                .Push(ImGuiStyleVar.ScrollbarSize, 10f)
                .Push(ImGuiStyleVar.WindowBorderSize, 1f)
                .Push(ImGuiStyleVar.WindowPadding, new Vector2(10, 9))
                .Push(ImGuiStyleVar.FramePadding, new Vector2(6, 4))
                .Push(ImGuiStyleVar.ItemSpacing, new Vector2(7, 5))
                .Push(ImGuiStyleVar.ItemInnerSpacing, new Vector2(6, 4))
                .Push(ImGuiStyleVar.CellPadding, new Vector2(4, 4));
        }

        public void Dispose()
        {
            _styles.Dispose();
            _colors.Dispose();
        }
    }

    private static Vector4 Rgb(byte red, byte green, byte blue)
    {
        return new Vector4(red / 255f, green / 255f, blue / 255f, 1f);
    }

    private static Vector4 Rgba(byte red, byte green, byte blue, float alpha)
    {
        return new Vector4(red / 255f, green / 255f, blue / 255f, alpha);
    }
}
