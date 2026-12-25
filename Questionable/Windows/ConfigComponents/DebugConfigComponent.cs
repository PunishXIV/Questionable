using FFXIVClientStructs.FFXIV.Client.Game.Object;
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
    }

    private void DrawGameplay()
    {
        using IDisposable section = QstWidgets.Section(_L("Gameplay"));
        DrawCheck(_L("Never fly: MappingTheRealm stays on the ground and flying steps are skipped as locked"),
            () => Configuration.Advanced.NeverFly,
            value => Configuration.Advanced.NeverFly = value);

        bool highlightNpc = DrawCheck(_L("Highlight NPCs related to the current quest sequence"),
            () => Configuration.Advanced.HighlightSelectedNpc,
            value => Configuration.Advanced.HighlightSelectedNpc = value);

        using (ImRaii.Disabled(!highlightNpc))
        {
            using (ImRaii.PushIndent())
            {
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
        using IDisposable section = QstWidgets.Section(_L("Path writing"));
        Vector2 size = ControlSize;
        Genesis.Widgets.SettingRow(_L("Author name for quest paths"), size, () =>
        {
            string displayName = Configuration.General.DisplayName;
            ImGui.SetNextItemWidth(size.X);
            if (ImGui.InputText("###Display name", ref displayName, 20))
                Configuration.General.DisplayName = displayName;

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                if (string.IsNullOrWhiteSpace(Configuration.General.DisplayName))
                    Configuration.General.DisplayName = _L("Anonymous");
                Save();
            }
        }, _L("Your name as the author of quest paths you create or generate here.") + "\n" +
           _L("Defaults to \"Anonymous\" if left blank."));

        DrawCheck(_L("Open editor when starting quest"),
            () => Configuration.Advanced.OpenEditor,
            value => Configuration.Advanced.OpenEditor = value,
            _L("On starting a quest, Questionable will open the path for it in your default text editor."));

        bool allowPathGeneration = DrawCheck(_L("Allow quest path generation (experimental)"),
            () => Configuration.Advanced.AllowPathGeneration,
            value => Configuration.Advanced.AllowPathGeneration = value);

        if (allowPathGeneration)
        {
            using (ImRaii.PushIndent())
            {
                ImGui.TextColored(QstTheme.Amber,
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

        Genesis.Widgets.SettingRow(_L("Report admin token"), size, () =>
        {
            string adminToken = Configuration.Reports.AdminToken;
            ImGui.SetNextItemWidth(size.X);
            if (ImGui.InputText("##AdminToken", ref adminToken, 128, ImGuiInputTextFlags.Password))
            {
                Configuration.Reports.AdminToken = adminToken.Trim();
                Save();
            }
        }, _L("Lets you read problem reports from a quest's right-click menu (Community reports). Each admin has their own token."));

        DrawCheck(_L("Report project-folder paths too (testing)"),
            () => Configuration.Reports.ReportProjectPaths,
            value => Configuration.Reports.ReportProjectPaths = value);
    }

    private void DrawTesting()
    {
        using IDisposable section = QstWidgets.Section(_L("Testing"));
        using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.Danger))
            ImGui.TextWrapped(_L("Enabling any option here may cause unexpected behavior. Use at your own risk."));

        if (Configuration.Advanced.Debug)
        {
            DrawCheck(_L("Stop MSQ"),
                () => Configuration.Advanced.StopMSQ,
                value => Configuration.Advanced.StopMSQ = value);
        }

        bool preventQuestCompletion = DrawCheck(_L("Prevent quest completion"),
            () => Configuration.Advanced.PreventQuestCompletion,
            value => Configuration.Advanced.PreventQuestCompletion = value,
            _L("When enabled, Questionable will not attempt to turn-in and complete quests. This will do everything automatically except the final turn-in step."));

        using (ImRaii.PushIndent())
        {
            bool abandonBeforeComplete;
            using (ImRaii.Disabled(!preventQuestCompletion))
            {
                abandonBeforeComplete = DrawCheck(_L("Abandon quest before completion"),
                    () => Configuration.Advanced.AbandonQuestBeforeCompletion,
                    value => Configuration.Advanced.AbandonQuestBeforeCompletion = value,
                    _L("When enabled, Questionable abandons the quest instead of turning it in. " +
                       "This setting is reset to Off when the plugin is loaded to avoid confusion with quests not being completed."));
            }

            using (ImRaii.PushIndent())
            {
                using (ImRaii.Disabled(!preventQuestCompletion || !abandonBeforeComplete))
                {
                    DrawCheck(_L("Remove from Priority Quests when abandoned"),
                        () => Configuration.Advanced.RemoveFromPriorityWhenAbandoned,
                        value => Configuration.Advanced.RemoveFromPriorityWhenAbandoned = value,
                        _L("When enabled, Questionable also removes an abandoned quest from Priority Quests. " +
                           "This setting is reset to Off when the plugin is loaded to avoid confusion with quests not being completed."));
                }
            }
        }
    }

    private void DrawReadouts()
    {
        using IDisposable section = QstWidgets.Section(_L("Debug readouts"));
        bool debugOverlay = DrawCheck(_L("Enable debug overlay"),
            () => Configuration.Advanced.DebugOverlay,
            value => Configuration.Advanced.DebugOverlay = value);

        using (ImRaii.Disabled(!debugOverlay))
        {
            using (ImRaii.PushIndent())
            {
                DrawCheck(_L("Show saved position"),
                    () => Configuration.Advanced.ShowSavedPos,
                    value => Configuration.Advanced.ShowSavedPos = value);
                DrawCheck(_L("Show flag position"),
                    () => Configuration.Advanced.ShowFlagPos,
                    value => Configuration.Advanced.ShowFlagPos = value);
                DrawCheck(_L("Enable combat data overlay"),
                    () => Configuration.Advanced.CombatDataOverlay,
                    value => Configuration.Advanced.CombatDataOverlay = value);
            }
        }

        DrawCheck(_L("Compare quest icons with the paths"),
            () => Configuration.Advanced.LogQuestMarkers,
            value => Configuration.Advanced.LogQuestMarkers = value,
            _L("At every step, writes down which targets show a quest icon, next to the target the path names. Quests run as usual. The file is marker-log.tsv in Questionable's config folder."));

        bool showStatusInfo = DrawCheck(_L("Draw additional status information"),
            () => Configuration.Advanced.AdditionalStatusInformation,
            value => Configuration.Advanced.AdditionalStatusInformation = value);

        using (ImRaii.Disabled(!showStatusInfo))
        {
            using (ImRaii.PushIndent())
            {
                DrawCheck(_L("Show Tracked Quests"),
                    () => Configuration.Advanced.ShowTracked,
                    value => Configuration.Advanced.ShowTracked = value);
                DrawCheck(_L("Show Accepted/Complete Daily Quests"),
                    () => Configuration.Advanced.ShowDailies,
                    value => Configuration.Advanced.ShowDailies = value);
                DrawCheck(_L("Show Director info"),
                    () => Configuration.Advanced.ShowDirector,
                    value => Configuration.Advanced.ShowDirector = value);
                DrawCheck(_L("Show Action Manager"),
                    () => Configuration.Advanced.ShowActionManager,
                    value => Configuration.Advanced.ShowActionManager = value);
                DrawCheck(_L("Show NG+ Chapter"),
                    () => Configuration.Advanced.ShowNewGamePlus,
                    value => Configuration.Advanced.ShowNewGamePlus = value);
                DrawCheck(_L("Show Hovered Item"),
                    () => Configuration.Advanced.ShowHoveredItem,
                    value => Configuration.Advanced.ShowHoveredItem = value);
            }
        }
    }
}
