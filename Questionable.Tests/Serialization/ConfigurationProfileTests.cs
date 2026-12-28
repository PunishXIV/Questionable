using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Questionable.Model.Common;
using Xunit;

namespace Questionable.Tests.Serialization;

public sealed class ConfigurationProfileTests
{
    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"Nope\": {}}")]
    [InlineData("{\"General\": {\"NoSuchSetting\": true}}")]
    [InlineData("{\"General\": {\"SummonChocobo\": \"often\"}}")]
    [InlineData("{\"General\": true}")]
    [InlineData("{\"Stop\": {\"QuestsToStopWhenAccepted\": null}}")]
    public void BadPatch_IsRejected(string json)
    {
        Configuration configuration = new();
        Assert.False(configuration.SetProfile("Ipc", json));
        Assert.False(configuration.Profiles.ContainsKey("Ipc"));
    }

    [Theory]
    [InlineData("Plugin", true)]
    [InlineData("", false)]
    [InlineData(" Plugin", false)]
    [InlineData("default", false)]
    public void ProfileName_FollowsProfilesPage(string name, bool expected) =>
        Assert.Equal(expected, Questionable.Controller.ProfileController.IsValidName(name));

    [Fact]
    public void SessionProfile_FollowsRenameAndDelete()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Temp");
        configuration.SessionProfile = "Temp";

        configuration.RenameProfile("Temp", "New");
        Assert.Equal("New", configuration.SessionProfile);
        configuration.DeleteProfile("New");
        Assert.Null(configuration.SessionProfile);
    }

    [Fact]
    public void ActiveProfile_TakesNewPatches()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Ipc");
        configuration.ActivateProfile("Ipc");
        Assert.False(configuration.General.SummonChocobo);

        Assert.True(configuration.SetProfile("Ipc", "{\"General\": {\"SummonChocobo\": true}}"));

        Assert.True(configuration.General.SummonChocobo);
        Assert.Contains("SummonChocobo", configuration.GetProfileJson("Ipc"), StringComparison.Ordinal);
        configuration.ClearActiveProfile();
        Assert.False(configuration.General.SummonChocobo);
    }

    [Fact]
    public void ProfilePreset_RemovalSticks()
    {
        Configuration configuration = new();
        Questionable.Model.Questing.QuestId quest = new(500);
        configuration.Stop.SetPreset(quest, "custom:Mine");
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        Assert.Equal("custom:Mine", configuration.Stop.GetPreset(quest));

        configuration.Stop.SetPreset(quest, null);
        configuration.CaptureActiveProfile();
        configuration.ClearActiveProfile();
        configuration.ActivateProfile("Alt");

        Assert.Null(configuration.Stop.GetPreset(quest));
        configuration.ClearActiveProfile();
        Assert.Equal("custom:Mine", configuration.Stop.GetPreset(quest));
    }

    [Fact]
    public void Societies_FollowTheProfile()
    {
        Configuration configuration = JsonConvert.DeserializeObject<Configuration>(
            "{\"Dailies\": {\"Societies\": [1, 2], \"ArrLimits\": {\"Amaljaa\": 3}}}")!;
        Assert.Equal([EAlliedSociety.Amaljaa, EAlliedSociety.Sylphs], configuration.Dailies.Societies);

        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        configuration.Dailies.Societies.Remove(EAlliedSociety.Amaljaa);
        configuration.Dailies.ArrLimits[EAlliedSociety.Amaljaa] = 6;

        Configuration saved = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(configuration))!;

        Assert.Equal([EAlliedSociety.Amaljaa, EAlliedSociety.Sylphs], saved.Dailies.Societies);
        Assert.Equal(3, saved.Dailies.ArrLimits[EAlliedSociety.Amaljaa]);
        saved.ActivateProfile("Alt");
        Assert.Equal([EAlliedSociety.Sylphs], saved.Dailies.Societies);
        Assert.Equal(6, saved.Dailies.ArrLimits[EAlliedSociety.Amaljaa]);
    }

    [Fact]
    public void AbandonOptions_NeverSaved()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        configuration.Advanced.AbandonQuestBeforeCompletion = true;
        configuration.Advanced.RemoveFromPriorityWhenAbandoned = true;

        string json = JsonConvert.SerializeObject(configuration);
        configuration.ClearActiveProfile();
        configuration.ActivateProfile("Alt");

        Assert.DoesNotContain("Abandon", json, StringComparison.Ordinal);
        Assert.False(configuration.Advanced.AbandonQuestBeforeCompletion);
        Assert.False(configuration.Advanced.RemoveFromPriorityWhenAbandoned);
    }

    [Fact]
    public void ProfileEdit_StoresSparsePatch()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");

        configuration.General.TravelMount = 71;
        configuration.CaptureActiveProfile();

        JObject patch = configuration.Profiles["Alt"]["General"];
        Assert.Equal(71u, patch["TravelMount"]!.Value<uint>());
        Assert.Single(patch.Properties());
        Assert.Equal(0u, configuration.BaseGeneral.TravelMount);
    }

    [Fact]
    public void ProfileEditOtherSection_KeepsBase()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");

        configuration.Stop.Enabled = true;
        configuration.Duties.WhitelistedDutyCfcIds.Add(1234);
        configuration.ClearActiveProfile();

        Assert.False(configuration.Stop.Enabled);
        Assert.Empty(configuration.Duties.WhitelistedDutyCfcIds);
        Assert.True(configuration.Profiles["Alt"]["Stop"]["Enabled"]!.Value<bool>());
    }

    [Fact]
    public void ProfileActivation_PatchesCollections()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        configuration.Duties.WhitelistedDutyCfcIds.Add(1234);
        configuration.ClearActiveProfile();

        configuration.ActivateProfile("Alt");

        Assert.Contains(1234u, configuration.Duties.WhitelistedDutyCfcIds);
    }

    [Fact]
    public void ValueBackToBase_IsDroppedFromPatch()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        configuration.General.TravelMount = 71;
        configuration.CaptureActiveProfile();

        configuration.General.TravelMount = 0;
        configuration.CaptureActiveProfile();

        Assert.False(configuration.Profiles["Alt"].ContainsKey("General"));
    }

    [Fact]
    public void Serializing_CapturesActiveProfileEdits()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");
        configuration.General.TravelMount = 71;

        Configuration roundTripped = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(configuration))!;

        Assert.Equal(0u, roundTripped.General.TravelMount);
        roundTripped.ActivateProfile("Alt");
        Assert.Equal(71u, roundTripped.General.TravelMount);
    }

    [Fact]
    public void CharacterBinding_FollowsRenameAndDelete()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.AssignProfile("42", "Alt");

        Assert.True(configuration.RenameProfile("Alt", "Crafter"));
        Assert.Equal("Crafter", configuration.GetProfileForCharacter("42"));

        configuration.DeleteProfile("Crafter");
        Assert.Null(configuration.GetProfileForCharacter("42"));
        Assert.Empty(configuration.CharacterProfiles);
    }

    [Fact]
    public void UnboundCharacter_UsesBase()
    {
        Configuration configuration = new();
        configuration.CreateProfile("Alt");
        configuration.ActivateProfile("Alt");

        configuration.ActivateForCharacter("42");

        Assert.Null(configuration.ActiveProfileName);
    }
}
