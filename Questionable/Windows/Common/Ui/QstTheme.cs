using Genesis;

namespace Questionable.Windows.Common.Ui;

internal static class QstTheme
{
    public static Vector4 Accent => Theme.Colors.Accent.Main;
    public static Vector4 AccentSoft => WithAlpha(Accent, Puni.AccentSoft.W);
    public static Vector4 AccentFrom => Theme.UseDalamudTheme ? Accent : Puni.AccentFrom;
    public static Vector4 AccentTo => Theme.UseDalamudTheme ? Accent : Puni.AccentTo;
    public static readonly Vector4 Danger = Rgb(229, 72, 77);
    public static readonly Vector4 Amber = Rgb(245, 197, 66);
    public static readonly Vector4 Success = Rgb(61, 214, 140);
    public static readonly Vector4 Info = Rgb(111, 174, 230);
    public static readonly Vector4 Special = Rgb(181, 144, 232);
    public static readonly Vector4 SpecialButton = Rgb(112, 72, 180);
    public static readonly Vector4 SuccessButton = Rgb(44, 122, 70);

    public static Vector4 Text => Theme.Colors.Text;
    public static Vector4 TextMuted => Theme.Colors.Muted;
    public static Vector4 InputBg => Theme.Colors.Track;
    public static Vector4 Edge => Theme.Colors.PanelBorder;
    public static Vector4 CardBg => Theme.Colors.Panel;
    public static Vector4 CardHovered => Theme.UseDalamudTheme ? WithAlpha(Text, 0.1f) : Puni.PanelHover;

    public static Vector4 TextFaint => Theme.UseDalamudTheme ? TextMuted : Puni.Faint;

    public static Vector4 PanelDark => Theme.Colors.Track;

    public static Vector4 WithAlpha(Vector4 color, float alpha) => color with { W = alpha };

    public static uint ToU32(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);

    public static WindowStyleScope PushWindowStyle() => new();

    internal sealed class WindowStyleScope : IDisposable
    {
        private readonly ImRaii.StyleDisposable _styles;

        internal WindowStyleScope()
        {
            Theme.Push();
            bool ownTheme = !Theme.UseDalamudTheme;
            _styles = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8f, ownTheme)
                .Push(ImGuiStyleVar.ScrollbarSize, 10f, ownTheme)
                .Push(ImGuiStyleVar.WindowBorderSize, 1f, ownTheme)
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
