using Dalamud.Interface.Utility;
using Genesis;
using Character = Questionable.External.AutoRetainerIpc.Character;
namespace Questionable.Windows.ConfigComponents;

[RegisterSingleton]
internal sealed class ProfilesConfigComponent
(
    IDalamudPluginInterface pluginInterface,
    Configuration configuration,
    IObjectTable objectTable,
    AutoRetainerIpc autoRetainer,
    CharacterRun characterRun,
    ConfigShare configShare) : ConfigComponent(pluginInterface, configuration)
{
    private string _newProfileName = string.Empty;
    private string _renameTo = string.Empty;
    private IReadOnlyList<Character> _characters = [];
    private DateTime _loadedAt;

    private static string DefaultLabel => _L("Default");

    public void Draw()
    {
        ImGui.TextWrapped(_L("A profile lets a character use different settings. It only stores what you change while editing it; everything else follows the default settings."));

        using (QstWidgets.Section(_L("Edit a profile")))
            DrawEditedProfile();
        using (QstWidgets.Section(_L("New profile")))
            DrawCreateProfile();
        using (QstWidgets.Section(_L("Characters")))
            DrawCharacters();
        using (QstWidgets.Section(_L("Shared settings")))
            DrawShare();
    }

    private void DrawShare()
    {
        Configuration.CharacterConfiguration settings = Configuration.Characters;
        ImGui.TextColored(QstTheme.TextMuted, _L("Copies settings from a Config Share code onto your characters: make the code with the game's Config Share on the character to copy from. This overwrites the ticked parts on each character and can't be undone."));

        DrawSwitch(_L("Apply to each character in the list"), () => settings.ApplyShare, value => settings.ApplyShare = value,
            _L("Before questing on a character, Questionable downloads the code's settings once. A new code is applied again."));

        Vector2 size = ControlSize;
        Widgets.SettingRow(_L("Share code"), size, () =>
        {
            string code = settings.ShareCode;
            ImGui.SetNextItemWidth(size.X);
            if (ImGui.InputText("##ShareCode", ref code, 16))
            {
                settings.ShareCode = code.Trim();
                Save();
            }
        });

        string[] labels = ConfigShare.CategoryLabels;
        for (int i = 0; i < labels.Length; i++)
        {
            uint bit = 1u << i;
            bool ticked = (settings.ShareCategories & bit) != 0;
            if (Widgets.Check(labels[i], ref ticked))
            {
                settings.ShareCategories = ticked ? settings.ShareCategories | bit : settings.ShareCategories & ~bit;
                Save();
            }
        }

        using (ImRaii.Disabled(configShare.IsBusy || !ConfigShare.IsValid(settings.ShareCode, settings.ShareCategories) ||
                               objectTable[0] == null))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Download, _L("Apply to this character now")))
                configShare.Apply();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Needs a 16-character code and at least one ticked part."));

        if (configShare.Status is { } status)
            ImGui.TextColored(QstTheme.TextMuted, status);
    }

    private void DrawEditedProfile()
    {
        string[] names = ProfileNames();
        DrawComboOption(_L("Editing"), names, names,
            () => Configuration.ActiveProfileName ?? DefaultLabel,
            name =>
            {
                if (string.Equals(name, DefaultLabel, StringComparison.Ordinal))
                    Configuration.ClearActiveProfile();
                else
                    Configuration.ActivateProfile(name);
            },
            _L("The other pages change the profile picked here, which is also in use while this window is open. Closing the window switches back to your character's profile."));

        if (Configuration.ActiveProfileName is not { } activeProfile)
            return;

        DrawNameRow(_L("New name"), () => _renameTo, value => _renameTo = value, FontAwesomeIcon.Pen, _L("Rename"), () =>
        {
            if (!Configuration.RenameProfile(activeProfile, _renameTo.Trim()))
                return;

            _renameTo = string.Empty;
            Save();
        });

        if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.Trash, _LF("Delete '{0}'", activeProfile),
                _L("Hold CTRL to delete. Characters using this profile go back to the default settings.")))
        {
            Configuration.DeleteProfile(activeProfile);
            Save();
        }
    }

    private void DrawCreateProfile() =>
        DrawNameRow(_L("Profile name"), () => _newProfileName, value => _newProfileName = value, FontAwesomeIcon.Plus, _L("Create"), () =>
        {
            string name = _newProfileName.Trim();
            Configuration.CreateProfile(name);
            Configuration.ActivateProfile(name);
            _newProfileName = string.Empty;
            Save();
        });

    private void DrawNameRow(string label, Func<string> get, Action<string> set, FontAwesomeIcon icon, string buttonLabel, Action apply)
    {
        float button = ImGuiComponents.GetIconButtonWithTextWidth(icon, buttonLabel) + ImGui.GetStyle().ItemSpacing.X;
        float room = Widgets.Available - button - ImGui.CalcTextSize(label).X - 13f * ImGuiHelpers.GlobalScale;
        Vector2 input = ControlSize with { X = Math.Max(60f * ImGuiHelpers.GlobalScale, Math.Min(room, ControlSize.X)) };
        Widgets.SettingRow(label, input with { X = input.X + button }, () =>
        {
            string name = get();
            ImGui.SetNextItemWidth(input.X);
            if (ImGui.InputText("##Name", ref name, 64))
                set(name);
            ImGui.SameLine();
            using (ImRaii.Disabled(!IsAvailableName(name)))
            {
                if (ImGuiComponentsLocal.IconButtonWithText(icon, buttonLabel))
                    apply();
            }
        });
    }

    private void DrawCharacters()
    {
        if (autoRetainer.IsReady() && DateTime.Now - _loadedAt > TimeSpan.FromSeconds(2))
        {
            _characters = autoRetainer.GetCharacters();
            _loadedAt = DateTime.Now;
        }

        if (!autoRetainer.IsReady() || _characters.Count == 0)
        {
            if (ProfileController.CurrentContentId is not { } currentId)
            {
                ImGui.TextDisabled(_L("Log in to pick a profile for your character."));
                return;
            }

            ImGui.TextWrapped(!autoRetainer.IsReady()
                ? _L("Install and enable AutoRetainer to see all your characters and quest on several in a row.")
                : _L("AutoRetainer has no characters yet. Log in to each character once while AutoRetainer is enabled."));
            DrawTable([(currentId, objectTable[0]?.Name.ToString() ?? _L("Current character"))], canTick: false);
            return;
        }

        // Wrapping at the full width pushes the help marker past the card edge.
        using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + Widgets.Available - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X))
            ImGui.TextUnformatted(_L("Tick characters to quest on them in a row. Start on a ticked one; when its run ends, Questionable moves to the next. Each uses its own profile and stop conditions."));
        Genesis.Widgets.HelpMarker(_L("The run-end commands on the Stopping page run for every character; logging out or closing the game only happens after the last one."));
        DrawCheck(_L("Stop at duties without Duty Support"),
            () => Configuration.Characters.StopAtGroupDuties,
            value => Configuration.Characters.StopAtGroupDuties = value,
            _L("Only while questing through the character list. For duties such as Thornmarch: each character stops there and the list moves on to the next, so you can run them together later. Applies even if the duty could be run unsynced."));
        DrawCheck(_L("Quest window stop buttons end the whole list"),
            () => Configuration.Characters.StopButtonsEndList,
            value => Configuration.Characters.StopButtonsEndList = value,
            _L("Only while questing through the character list. A stop you arm in the quest window (after this quest, after the next accept, before the next zone trip, after attuning) normally ends just this character and the list moves on. With this on, the list ends there."));
        DrawRun();
        DrawTable([.. _characters.Select(x => (x.ContentId.ToString(CultureInfo.InvariantCulture), $"{x.Name}@{x.World}"))],
            canTick: true);
    }

    private void DrawRun()
    {
        if (characterRun.Status is not { } status)
            return;

        ImGui.TextColored(QstTheme.Accent, status);
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Times, _L("Cancel list")))
            characterRun.Cancel();
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Stops switching characters. Questing on the current character keeps going."));
    }

    private void DrawTable(List<(string ContentId, string Name)> characters, bool canTick)
    {
        using var table = ImRaii.Table("Characters", canTick ? 4 : 2,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp,
            new Vector2(Widgets.Available, 0));
        if (!table)
            return;

        if (canTick)
        {
            ImGui.TableSetupColumn("##Ticked", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
            ImGui.TableSetupColumn("##LogIn", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        }

        ImGui.TableSetupColumn(_L("Character"));
        ImGui.TableSetupColumn(_L("Profile"), ImGuiTableColumnFlags.WidthFixed, 170 * ImGuiHelpers.GlobalScale);
        ImGui.TableHeadersRow();

        bool canLogIn = canTick && characterRun.CanLogIn;
        string[] profiles = ProfileNames();
        if (canTick && characters.Count > 1)
            DrawAllRow(characters, profiles);

        foreach ((string contentId, string name) in characters)
        {
            using var id = ImRaii.PushId(contentId);
            ImGui.TableNextRow();

            if (canTick)
            {
                ImGui.TableNextColumn();
                ulong numericId = ulong.Parse(contentId, CultureInfo.InvariantCulture);
                bool ticked = Configuration.Characters.EnabledIds.Contains(numericId);
                if (QstWidgets.TickBox("Ticked", ref ticked))
                {
                    if (ticked)
                        Configuration.Characters.EnabledIds.Add(numericId);
                    else
                        Configuration.Characters.EnabledIds.Remove(numericId);
                    Save();
                }

                ImGui.TableNextColumn();
                if (!string.Equals(contentId, ProfileController.CurrentContentId, StringComparison.Ordinal))
                    DrawLogIn(numericId, canLogIn);
            }

            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (string.Equals(contentId, ProfileController.CurrentContentId, StringComparison.Ordinal))
                ImGui.TextColored(QstTheme.Accent, name);
            else
                ImGui.TextUnformatted(name);
            if (canTick)
                DrawResult(ulong.Parse(contentId, CultureInfo.InvariantCulture));

            ImGui.TableNextColumn();
            int index = Math.Max(0, Array.IndexOf(profiles, Configuration.GetProfileForCharacter(contentId) ?? DefaultLabel));
            ImGui.SetNextItemWidth(-1);
            if (ImGui.Combo("##Profile", ref index, profiles, profiles.Length))
            {
                Configuration.AssignProfile(contentId, index == 0 ? null : profiles[index]);
                if (string.Equals(contentId, ProfileController.CurrentContentId, StringComparison.Ordinal))
                    Configuration.ActivateForCharacter(contentId);
                Save();
            }
        }
    }

    private void DrawLogIn(ulong contentId, bool canLogIn)
    {
        using (ImRaii.Disabled(!canLogIn))
        {
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.SignInAlt, new Vector2(ImGui.GetFrameHeight())))
                characterRun.LogIn(_characters.First(x => x.ContentId == contentId));
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(canLogIn ? _L("Log in to this character.")
                : !characterRun.HasLifestream ? _L("Lifestream is needed to switch characters.")
                : _L("Only works at the title screen, or in game while you're not questing, fighting or in a duty."));
    }

    private void DrawResult(ulong contentId)
    {
        if (characterRun.ResultOf(contentId) is not { } result)
            return;

        (string label, Vector4 color, string tooltip) = result.Result switch
        {
            CharacterRun.EResult.Condition => (_L("Stop condition"), QstTheme.Success,
                _L("Stopped at a stop condition you set, such as a quest or level.")),
            CharacterRun.EResult.NothingLeft => (_L("Nothing left"), QstTheme.Info,
                _L("Stopped: no quest left that this character can do now.")),
            CharacterRun.EResult.Duty => (_L("Duty"), QstTheme.Amber,
                _L("Stopped at a duty without Duty Support. Run it yourself, then start again.")),
            _ => (_L("Error"), QstTheme.Danger, _L("Stopped by an error, or stopped by you.")),
        };
        ImGui.SameLine();
        if (QstWidgets.Chip(label, color))
            QstWidgets.Tooltip($"{tooltip}\n{result.Reason}");
    }

    private void DrawAllRow(List<(string ContentId, string Name)> characters, string[] profiles)
    {
        using var id = ImRaii.PushId("All");
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        List<ulong> ids = [.. characters.Select(x => ulong.Parse(x.ContentId, CultureInfo.InvariantCulture))];
        bool all = ids.TrueForAll(Configuration.Characters.EnabledIds.Contains);
        if (QstWidgets.TickBox("Ticked", ref all))
        {
            Configuration.Characters.EnabledIds.RemoveAll(ids.Contains);
            if (all)
                Configuration.Characters.EnabledIds.AddRange(ids);
            Save();
        }

        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(QstTheme.TextMuted, _L("All characters"));

        ImGui.TableNextColumn();
        string[] picked = [.. characters.Select(x => Configuration.GetProfileForCharacter(x.ContentId) ?? DefaultLabel).Distinct()];
        ImGui.SetNextItemWidth(-1);
        using var combo = ImRaii.Combo("##Profile", picked.Length == 1 ? picked[0] : _L("Mixed"));
        if (!combo)
            return;

        foreach (string profile in profiles)
        {
            if (!ImGui.Selectable(profile, picked.Length == 1 && string.Equals(picked[0], profile, StringComparison.Ordinal)))
                continue;

            foreach ((string contentId, _) in characters)
                Configuration.AssignProfile(contentId, string.Equals(profile, DefaultLabel, StringComparison.Ordinal) ? null : profile);
            if (ProfileController.CurrentContentId is { } current && characters.Exists(x => string.Equals(x.ContentId, current, StringComparison.Ordinal)))
                Configuration.ActivateForCharacter(current);
            Save();
        }
    }

    private string[] ProfileNames() => [DefaultLabel, .. Configuration.Profiles.Keys.Order()];

    private bool IsAvailableName(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Length > 0 && !string.Equals(trimmed, DefaultLabel, StringComparison.Ordinal) && !Configuration.Profiles.ContainsKey(trimmed);
    }
}
