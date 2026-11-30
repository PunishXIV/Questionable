using FFXIVClientStructs.FFXIV.Client.Game.Object;
using PunishLib.ImGuiMethods;
using Questionable.AutoGen.Plugin;
namespace Questionable.Windows.ConfigComponents;

[RegisterSingleton]
internal sealed class DebugConfigComponent
(
    IDalamudPluginInterface pluginInterface,
    Configuration configuration,
    DraftQuestPathService draftQuestPathService) : ConfigComponent(pluginInterface, configuration)
{
    public void Draw()
    {
        DrawGameplay();
        DrawPathWriting();
        DrawTesting();
        DrawReadouts();

        if (QstWidgets.SectionHeader(_L("About"), "AboutQuestionable", defaultOpen: false))
            AboutTab.Draw("Questionable");
    }

    private void DrawGameplay()
    {
        using QstWidgets.CardScope card = QstWidgets.TitledCard(_L("Gameplay"));
        DrawCheckbox(_L("Never fly: MappingTheRealm stays on the ground and flying steps are skipped as locked"),
            () => Configuration.Advanced.NeverFly,
            value => Configuration.Advanced.NeverFly = value);

        bool highlightNpc = DrawCheckbox(_L("Highlight NPCs related to the current quest sequence"),
            () => Configuration.Advanced.HighlightSelectedNpc,
            value => Configuration.Advanced.HighlightSelectedNpc = value);

        using (ImRaii.Disabled(!highlightNpc))
        {
            using (ImRaii.PushIndent())
            {
                ImGui.SetNextItemWidth(150f);
                DrawComboOption(_L("Highlight color"),
                    Enum.GetValues<ObjectHighlightColor>(),
                    Enum.GetNames<ObjectHighlightColor>(),
                    () => Configuration.Advanced.HighlightColor,
                    v => Configuration.Advanced.HighlightColor = v);
            }
        }
    }

    private void DrawPathWriting()
    {
        using QstWidgets.CardScope card = QstWidgets.TitledCard(_L("Path writing"));
        string displayName = Configuration.General.DisplayName;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X / 2);
        if (ImGui.InputText(_L("Author name for quest paths") + "###Display name", ref displayName, 20))
            Configuration.General.DisplayName = displayName;

        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            if (string.IsNullOrWhiteSpace(Configuration.General.DisplayName))
                Configuration.General.DisplayName = _L("Anonymous");
            Save();
        }

        if (ImGui.IsItemHovered())
        {
            using (ImRaii.Tooltip())
            {
                ImGui.Text(_L("Your name as the author of quest paths you create or generate here."));
                ImGui.Text(_L("Defaults to \"Anonymous\" if left blank."));
            }
        }

        DrawCheckbox(_L("Open editor when starting quest"),
            () => Configuration.Advanced.OpenEditor,
            value => Configuration.Advanced.OpenEditor = value,
            _L("On starting a quest, Questionable will open the path for it in your default text editor."));

        bool allowPathGeneration = DrawCheckbox(_L("Allow quest path generation (experimental)"),
            () => Configuration.Advanced.AllowPathGeneration,
            value => Configuration.Advanced.AllowPathGeneration = value);

        if (allowPathGeneration)
        {
            using (ImRaii.PushIndent())
            {
                ImGui.TextColored(QstTheme.Accent,
                    _L("Unreviewed drafts: expect wrong steps; stay at the keyboard."));
                ImGui.TextUnformatted(
                    _L("Right-click a quest without a path in the Journal Progress window to generate a draft."));

                if (!draftQuestPathService.UserDirectoryIsLoaded)
                {
                    ImGui.TextColored(QstTheme.Danger,
                        _L("Generated paths only load in debug mode or on a dev install; without one of those, this option does nothing."));
                }
            }
        }

        if (!Configuration.Advanced.Debug)
            return;

        ImGui.Separator();
        string adminToken = Configuration.Reports.AdminToken;
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X / 2);
        if (ImGui.InputText(_L("Report admin token"), ref adminToken, 128, ImGuiInputTextFlags.Password))
        {
            Configuration.Reports.AdminToken = adminToken.Trim();
            Save();
        }

        ImGuiComponents.HelpMarker(_L("Lets you read problem reports from a quest's right-click menu (Community reports). Each admin has their own token."));

        DrawCheckbox(_L("Report project-folder paths too (testing)"),
            () => Configuration.Reports.ReportProjectPaths,
            value => Configuration.Reports.ReportProjectPaths = value);
    }

    private void DrawTesting()
    {
        using QstWidgets.CardScope card = QstWidgets.TitledCard(_L("Testing"));
        using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.Danger))
            ImGui.TextWrapped(_L("Enabling any option here may cause unexpected behavior. Use at your own risk."));

        if (Configuration.Advanced.Debug)
        {
            DrawCheckbox(_L("Stop MSQ"),
                () => Configuration.Advanced.StopMSQ,
                value => Configuration.Advanced.StopMSQ = value);
        }

        bool preventQuestCompletion = DrawCheckbox(_L("Prevent quest completion"),
            () => Configuration.Advanced.PreventQuestCompletion,
            value => Configuration.Advanced.PreventQuestCompletion = value,
            _L("When enabled, Questionable will not attempt to turn-in and complete quests. This will do everything automatically except the final turn-in step."));

        using (ImRaii.PushIndent())
        {
            bool abandonBeforeComplete;
            using (ImRaii.Disabled(!preventQuestCompletion))
            {
                abandonBeforeComplete = DrawCheckbox(_L("Abandon quest before completion"),
                    () => Configuration.Advanced.AbandonQuestBeforeCompletion,
                    value => Configuration.Advanced.AbandonQuestBeforeCompletion = value);
            }

            ImGuiComponents.HelpMarker(_L("When enabled, Questionable abandons the quest instead of turning it in. " +
                "This setting is reset to Off when the plugin is loaded to avoid confusion with quests not being completed."));

            using (ImRaii.PushIndent())
            {
                using (ImRaii.Disabled(!preventQuestCompletion || !abandonBeforeComplete))
                {
                    DrawCheckbox(_L("Remove from Priority Quests when abandoned"),
                        () => Configuration.Advanced.RemoveFromPriorityWhenAbandoned,
                        value => Configuration.Advanced.RemoveFromPriorityWhenAbandoned = value);
                }

                ImGuiComponents.HelpMarker(_L("When enabled, Questionable also removes an abandoned quest from Priority Quests. " +
                    "This setting is reset to Off when the plugin is loaded to avoid confusion with quests not being completed."));
            }
        }
    }

    private void DrawReadouts()
    {
        using QstWidgets.CardScope card = QstWidgets.TitledCard(_L("Debug readouts"));
        bool debugOverlay = DrawCheckbox(_L("Enable debug overlay"),
            () => Configuration.Advanced.DebugOverlay,
            value => Configuration.Advanced.DebugOverlay = value);

        using (ImRaii.Disabled(!debugOverlay))
        {
            using (ImRaii.PushIndent())
            {
                DrawCheckbox(_L("Show saved position"),
                    () => Configuration.Advanced.ShowSavedPos,
                    value => Configuration.Advanced.ShowSavedPos = value);
                DrawCheckbox(_L("Show flag position"),
                    () => Configuration.Advanced.ShowFlagPos,
                    value => Configuration.Advanced.ShowFlagPos = value);
                DrawCheckbox(_L("Enable combat data overlay"),
                    () => Configuration.Advanced.CombatDataOverlay,
                    value => Configuration.Advanced.CombatDataOverlay = value);
            }
        }

        bool showStatusInfo = DrawCheckbox(_L("Draw additional status information"),
            () => Configuration.Advanced.AdditionalStatusInformation,
            value => Configuration.Advanced.AdditionalStatusInformation = value);

        using (ImRaii.Disabled(!showStatusInfo))
        {
            using (ImRaii.PushIndent())
            {
                DrawCheckbox(_L("Show Tracked Quests"),
                    () => Configuration.Advanced.ShowTracked,
                    value => Configuration.Advanced.ShowTracked = value);
                DrawCheckbox(_L("Show Accepted/Complete Daily Quests"),
                    () => Configuration.Advanced.ShowDailies,
                    value => Configuration.Advanced.ShowDailies = value);
                DrawCheckbox(_L("Show Director info"),
                    () => Configuration.Advanced.ShowDirector,
                    value => Configuration.Advanced.ShowDirector = value);
                DrawCheckbox(_L("Show Action Manager"),
                    () => Configuration.Advanced.ShowActionManager,
                    value => Configuration.Advanced.ShowActionManager = value);
                DrawCheckbox(_L("Show NG+ Chapter"),
                    () => Configuration.Advanced.ShowNewGamePlus,
                    value => Configuration.Advanced.ShowNewGamePlus = value);
                DrawCheckbox(_L("Show Hovered Item"),
                    () => Configuration.Advanced.ShowHoveredItem,
                    value => Configuration.Advanced.ShowHoveredItem = value);
            }
        }
    }
}
