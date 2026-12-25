namespace Questionable.Windows;

[RegisterSingleton]
internal sealed class OneTimeSetupWindow : LWindow
{
    private readonly Configuration _configuration;
    private readonly ILogger<OneTimeSetupWindow> _logger;
    private readonly PluginConfigComponent _pluginConfigComponent;
    private readonly IDalamudPluginInterface _pluginInterface;

    public OneTimeSetupWindow(
        PluginConfigComponent pluginConfigComponent,
        Configuration configuration,
        IDalamudPluginInterface pluginInterface,
        ILogger<OneTimeSetupWindow> logger)
        : base(_L("Questionable Setup") + "###QuestionableOneTimeSetup",
            ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings, forceMainWindow: true)
    {
        _pluginConfigComponent = pluginConfigComponent;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _logger = logger;

        RespectCloseHotkey = false;
        ShowCloseButton = false;
        AllowPinning = false;
        AllowClickthrough = false;
        // Fitting the whole plugin list made it as tall as the screen.
        Size = new Vector2(680, 560);
        SizeCondition = ImGuiCond.Appearing;
        IsOpen = !_configuration.IsPluginSetupComplete();
    }

    public override void DrawContent()
    {
        bool allRequiredInstalled;
        float footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y * 3;
        using (ImRaii.Child("SetupPlugins", new Vector2(0, -footer)))
            _pluginConfigComponent.Draw(out allRequiredInstalled, combatPicker: true);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        if (allRequiredInstalled)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.Success))
            {
                if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Check, _L("Finish setup")))
                {
                    _configuration.MarkPluginSetupComplete();
                    _pluginInterface.SavePluginConfig(_configuration);
                    IsOpen = false;
                }
            }
        }
        else if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Download, _L("Install all required plugins")))
        {
            _pluginConfigComponent.InstallMissingPlugins();
        }

        ImGui.SameLine();

        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Times, _L("Close window & don't enable Questionable")))
        {
            _logger.LogWarning("Closing window without all required plugins installed");
            IsOpen = false;
        }
    }
}
