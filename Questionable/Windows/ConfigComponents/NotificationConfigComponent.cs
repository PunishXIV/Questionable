using Dalamud.Utility;
namespace Questionable.Windows.ConfigComponents;

[RegisterSingleton]
internal sealed class NotificationConfigComponent
(
    IDalamudPluginInterface pluginInterface,
    Configuration configuration,
    NotificationMasterIpc notificationMasterIpc) : ConfigComponent(pluginInterface, configuration)
{

    public void Draw()
    {
        using (QstWidgets.TitledCard(_L("Alerts")))
            DrawAlerts();
        using (QstWidgets.TitledCard("NotificationMaster"))
            DrawNotificationMaster();
    }

    private void DrawAlerts()
    {
        bool enabled = DrawSwitch(_L("Use alerts"),
            () => Configuration.Notifications.Enabled,
            value => Configuration.Notifications.Enabled = value);

        using var disabled = ImRaii.Disabled(!enabled);
        using var indent = ImRaii.PushIndent();
        ImGui.TextUnformatted(_L("Alert me when"));
        using (ImRaii.PushIndent())
        {
            ImGui.TextDisabled(_L("Questionable needs you for a step (always)"));
            DrawSwitch(_L("A stop condition is reached"),
                () => Configuration.Notifications.NotifyOnStopCondition, x => Configuration.Notifications.NotifyOnStopCondition = x);
            DrawSwitch(_L("Questionable can't continue"),
                () => Configuration.Notifications.NotifyOnCriticalFailure, x => Configuration.Notifications.NotifyOnCriticalFailure = x);
            DrawSwitch(_L("You or another plugin stops it"),
                () => Configuration.Notifications.NotifyOnRequestedStop, x => Configuration.Notifications.NotifyOnRequestedStop = x,
                _L("/qst stop, or a plugin such as Automaton or a Something Need Doing (SND) script. The Stop button never alerts."));
        }

        XivChatType[] chatTypes = Enum.GetValues<XivChatType>()
            .Where(x => x != XivChatType.StandardEmote)
            .ToArray();
        string[] chatTypeNames = chatTypes
            .Select(t => t.GetAttribute<XivChatTypeInfoAttribute>()?.FancyName ?? t.ToString())
            .ToArray();
        DrawComboOption(_L("Chat channel"), chatTypes, chatTypeNames,
            () => Configuration.Notifications.ChatType,
            v => Configuration.Notifications.ChatType = v,
            _L("Only for steps that need you. Stop and problem messages always show in Questionable's own chat line."));
    }

    private void DrawNotificationMaster()
    {
        if (!notificationMasterIpc.Enabled)
            ImGui.TextColored(QstTheme.TextMuted, _L("Requires the plugin 'NotificationMaster' to be installed."));

        using var disabled = ImRaii.Disabled(!Configuration.Notifications.Enabled || !notificationMasterIpc.Enabled);
        string[] sounds = ["", .. GetSounds()];
        string[] soundNames = [_L("None"), .. sounds.Skip(1).Select(Path.GetFileNameWithoutExtension).Cast<string>()];
        DrawComboOption(_L("Sound"), sounds, soundNames,
            () => Configuration.Notifications.Sound,
            v => Configuration.Notifications.Sound = v);

        DrawSwitch(_L("Only when the game is not focused"),
            () => Configuration.Notifications.OnlyWhenUnfocused,
            value => Configuration.Notifications.OnlyWhenUnfocused = value);
        DrawSwitch(_L("Show tray notification"),
            () => Configuration.Notifications.ShowTrayMessage,
            value => Configuration.Notifications.ShowTrayMessage = value);
        DrawSwitch(_L("Flash taskbar icon"),
            () => Configuration.Notifications.FlashTaskbar,
            value => Configuration.Notifications.FlashTaskbar = value);

        if (ImGuiComponentsLocal.IconButtonWithText(Dalamud.Interface.FontAwesomeIcon.Bell, _L("Test")))
            notificationMasterIpc.Notify(_L("Test message"));
        ImGui.SameLine();
        using (ImRaii.Disabled(string.IsNullOrEmpty(Configuration.Notifications.Sound)))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(Dalamud.Interface.FontAwesomeIcon.Play, _L("Sound")))
                notificationMasterIpc.PlaySound(Configuration.Notifications.Sound);
        }
    }

    private string[]? _sounds;

    private string[] GetSounds()
    {
        try
        {
            return _sounds ??= Directory.GetFiles(NotificationMasterIpc.SoundFolder, "*.wav")
                .Select(Path.GetFileName).Cast<string>().Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (IOException)
        {
            return _sounds = [];
        }
        catch (UnauthorizedAccessException)
        {
            return _sounds = [];
        }
    }
}
