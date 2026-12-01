using System.Runtime.CompilerServices;
using Dalamud.Interface.Utility;

namespace Questionable.Utils;

internal static class ImGuiComponentsLocal
{
    internal static bool IconButton(string id, FontAwesomeIcon icon, Vector4? defaultColor = null,
                   [CallerFilePath] string file = "",
                 [CallerLineNumber] int line = 0)
    {
        return IconButton(icon, defaultColor, activeColor: null, hoveredColor: null, size: null, file, line, id);
    }
    internal static bool IconButton(FontAwesomeIcon icon,
                   [CallerFilePath] string file = "",
                 [CallerLineNumber] int line = 0)
    {
        return IconButton(icon, defaultColor: null, activeColor: null, hoveredColor: null, size: null, file, line);
    }
    internal static bool IconButton(FontAwesomeIcon icon, Vector2 size,
                   [CallerFilePath] string file = "",
                 [CallerLineNumber] int line = 0)
    {
        return IconButton(icon, defaultColor: null, activeColor: null, hoveredColor: null, size, file, line);
    }
    internal static bool IconButton(FontAwesomeIcon icon,
                                    Vector4? defaultColor,
                                    Vector4? activeColor = null,
                                    Vector4? hoveredColor = null,
                                    Vector2? size = null,
                   [CallerFilePath] string file = "",
                 [CallerLineNumber] int line = 0,
                                    string? id = null)
    {
        id ??= string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(file)}:{line}");
        ImGui.PushID(id);
        bool result = ImGuiComponents.IconButton(icon, defaultColor, activeColor, hoveredColor, size / ImGuiHelpers.GlobalScale);
        ImGui.PopID();
        return result;
    }

    internal static bool CtrlIconButtonWithText(FontAwesomeIcon icon, string text, string tooltip, Vector4? defaultColor = null,
                           [CallerFilePath] string file = "",
                         [CallerLineNumber] int line = 0)
    {
        bool clicked;
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            clicked = IconButtonWithText(icon, text, defaultColor, file: file, line: line);

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            Questionable.Windows.Common.Ui.QstWidgets.Tooltip(tooltip);
        return clicked;
    }

    internal static bool IconButtonWithText(FontAwesomeIcon icon,
                                            string text,
                                            Vector2 size,
                           [CallerFilePath] string file = "",
                         [CallerLineNumber] int line = 0)
    {
        return IconButtonWithText(icon, text, defaultColor: null, activeColor: null, hoveredColor: null, size, file, line);
    }

    internal static bool IconButtonWithText(FontAwesomeIcon icon,
                                            string text,
                                            Vector4? defaultColor = null,
                                            Vector4? activeColor = null,
                                            Vector4? hoveredColor = null,
                                            Vector2? size = null,
                           [CallerFilePath] string file = "",
                         [CallerLineNumber] int line = 0,
                                    string? id = null)
    {
        id ??= string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(file)}:{line}");
        ImGui.PushID(id);
        bool result = ImGuiComponents.IconButtonWithText(icon, text, defaultColor, activeColor, hoveredColor, size);
        ImGui.PopID();
        return result;
    }

    internal static bool DrawSearchableCombo<T>(
        string label, T[] values, string[] labels, T active, ref string searchString, ref T selected,
        bool labelAsPreview = false, int limit = 0,
                           [CallerFilePath] string file = "",
                         [CallerLineNumber] int line = 0)
    {
        if (values.Length == 0)
            return false;

        int index = Array.IndexOf(values, active);
        if (index == -1)
        {
            index = 0;
            selected = values[index];
        }

        string preview = labels[index];
        if (labelAsPreview)
            preview = label;
        else
        {
            var size = ImGui.GetWindowContentRegionMax();
            ImGui.SetNextItemWidth(size.X / 2);
        }
        using var combo = ImRaii.Combo($"{(!labelAsPreview ? label : "")}##SearchableCombo:{Path.GetFileName(file)}:{line}", preview, ImGuiComboFlags.HeightLarge);
        if (!combo)
            return false;

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        if (ImGui.IsWindowAppearing())
            ImGui.SetKeyboardFocusHere();
        ImGui.InputTextWithHint("##filter", "Search...", ref searchString, 256);

        bool picked = false;
        // A fixed-height child keeps the search box visible; SetItemDefaultFocus then scrolls the child.
        int visibleRows = Math.Clamp(labels.Length, 1, 12);
        var listSize = ImGui.GetContentRegionAvail() with { Y = ImGui.GetTextLineHeightWithSpacing() * visibleRows };
        using (var child = ImRaii.Child("##searchableComboList", listSize))
        {
            if (child)
            {
                int shown = 0;
                for (int i = 0; i < labels.Length; i++)
                {
                    if (!string.IsNullOrEmpty(searchString) &&
                        !labels[i].Contains(searchString, StringComparison.CurrentCultureIgnoreCase))
                        continue;
                    // Drawing every row of a big sheet (items) each frame stalls the game.
                    if (limit > 0 && shown++ >= limit)
                    {
                        ImGui.TextDisabled(_L("Type to narrow down the list."));
                        break;
                    }

                    if (labels[i].StartsWith("##D", StringComparison.Ordinal))
                    {
                        ImGui.TextDisabled(labels[i].Substring(3));
                        continue;
                    }
                    if (labels[i].StartsWith("##S", StringComparison.Ordinal))
                    {
                        ImGui.Separator();
                        continue;
                    }

                    bool isSelected = i == index;
                    if (ImGui.Selectable(labels[i], isSelected))
                    {
                        selected = values[i];
                        searchString = string.Empty;
                        picked = true;
                    }

                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                }
            }
        }

        return picked;
    }

    public static void HelpMarker(string helpText, string[]? bullets) => HelpMarker(helpText, FontAwesomeIcon.InfoCircle, bullets: bullets);

    public static void HelpMarker(string helpText, FontAwesomeIcon icon, Vector4? color = null, string[]? bullets = null)
    {
        using var col = ImRaii.PushColor(ImGuiCol.TextDisabled, color);

        ImGui.SameLine();

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            ImGui.TextDisabled(icon.ToIconString());
        }

        if (ImGui.IsItemHovered())
        {
            using (ImRaii.Tooltip())
            {
                using (ImRaii.TextWrapPos(ImGui.GetFontSize() * 35.0f))
                {
                    ImGui.Text(helpText);
                    if (bullets != null)
                        foreach (string point in bullets)
                            ImGui.BulletText(point);
                }
            }
        }
    }

    public static bool QuestNotice(QuestController questController, QuestStarter questStarter, Quest quest, string? label = null)
    {
        if (IconButton(FontAwesomeIcon.Play))
        {
            questController.SetNextQuest(quest);
            questStarter.Start("QuestNotice");
        }

        bool hovered = ImGui.IsItemHovered();

        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.Text(label ?? quest.Info.Name);
        return hovered | ImGui.IsItemHovered();
    }
}
