using Genesis;

namespace Questionable.Windows.Common.Ui;

internal static class QstTheme
{
    public static readonly Vector4 Accent = Puni.Accent.Main;
    public static readonly Vector4 AccentSoft = Puni.AccentSoft;
    public static readonly Vector4 AccentFrom = Puni.AccentFrom;
    public static readonly Vector4 AccentTo = Puni.AccentTo;
    public static readonly Vector4 Danger = Rgb(229, 72, 77);
    public static readonly Vector4 Amber = Rgb(245, 197, 66);
    public static readonly Vector4 Success = Rgb(61, 214, 140);
    public static readonly Vector4 Info = Rgb(111, 174, 230);
    public static readonly Vector4 Special = Rgb(181, 144, 232);
    public static readonly Vector4 SpecialButton = Rgb(112, 72, 180);
    public static readonly Vector4 SuccessButton = Rgb(44, 122, 70);

    public static readonly Vector4 Text = Puni.Text;
    public static readonly Vector4 TextMuted = Puni.Muted;
    public static readonly Vector4 InputBg = Puni.Dark;
    public static readonly Vector4 Edge = Puni.Edge;
    public static readonly Vector4 CardBg = Puni.Panel;
    public static readonly Vector4 CardHovered = Puni.PanelHover;

    public static readonly Vector4 TextFaint = Puni.Faint;

    public static readonly Vector4 PanelDark = Puni.Dark;

    public static Vector4 WithAlpha(Vector4 color, float alpha) => color with { W = alpha };

    public static uint ToU32(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    public static WindowStyleScope PushWindowStyle() => new();

    internal sealed class WindowStyleScope : IDisposable
    {
        private readonly ImRaii.StyleDisposable _styles;

        internal WindowStyleScope()
        {
            Theme.Push();
            _styles = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8f)
                .Push(ImGuiStyleVar.ScrollbarSize, 10f)
                .Push(ImGuiStyleVar.WindowBorderSize, 1f)
                .Push(ImGuiStyleVar.WindowPadding, new Vector2(10, 9))
                .Push(ImGuiStyleVar.ItemInnerSpacing, new Vector2(6, 4))
                .Push(ImGuiStyleVar.CellPadding, new Vector2(4, 4));
        }

        public void Dispose()
        {
            _styles.Dispose();
            Theme.Pop();
        }
    }

    private static Vector4 Rgb(byte red, byte green, byte blue)
    {
        return new Vector4(red / 255f, green / 255f, blue / 255f, 1f);
    }
}
