using System.Runtime.Serialization;
using Dalamud.Configuration;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using GrandCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;
namespace Questionable;

internal sealed class Configuration : IPluginConfiguration
{
    private static Configuration? _runtimeInstance;

    // GetPluginConfig deserializes the base settings without activating a profile.
    internal static Configuration Instance() => Volatile.Read(ref _runtimeInstance)
        ?? throw new InvalidOperationException("Runtime configuration has not been initialized.");

    internal static void InitializeRuntime(Configuration configuration) =>
        Interlocked.Exchange(ref _runtimeInstance, configuration);

    internal static void ClearRuntime(Configuration configuration) =>
        Interlocked.CompareExchange(ref _runtimeInstance, null, configuration);
    #region Serialised data
    public const int PluginSetupVersion = 6;
    public const int PluginConfigVersion = 2;
    public int PluginSetupCompleteVersion { get; set; }
#pragma warning disable IDE1006 // Configuration members are never renamed (AGENTS.md naming rules).
    [JsonProperty(nameof(General))] private GeneralConfiguration _general { get; } = new();
    [JsonProperty(nameof(Stop))] private StopConfiguration _stop { get; } = new();
    [JsonProperty(nameof(Duties))] private DutyConfiguration _duties { get; } = new();
    [JsonProperty(nameof(SinglePlayerDuties))] private SinglePlayerDutyConfiguration _singlePlayerDuties { get; } = new();
    [JsonProperty(nameof(Notifications))] private NotificationConfiguration _notifications { get; } = new();
    [JsonProperty(nameof(Advanced))] private AdvancedConfiguration _advanced { get; } = new();
#pragma warning restore IDE1006
    public WindowConfig DebugWindowConfig { get; } = new();
    public WindowConfig ConfigWindowConfig { get; } = new();
    public WindowConfig JournalWindowConfig { get; } = new();
    public PriorityConfiguration Priority { get; } = new();
    public CharacterConfiguration Characters { get; } = new();
    public JobGearConfiguration JobGear { get; } = new();
    public ReportConfiguration Reports { get; } = new();
    public PathDataConfiguration PathData { get; } = new();
    public JournalConfiguration Journal { get; } = new();
    public DailiesConfiguration Dailies { get; } = new();
    public int Version { get; set; } = PluginConfigVersion;
    public int WigglyQuestOffIn { get; set; }
    public int BossModRebornOffIn { get; set; }

    public bool AutoRedeemOffResetApplied { get; set; }
    public bool StepRefreshResetApplied { get; set; }
    public bool ProblemStopApplied { get; set; }
    public bool ClaimMailOnApplied { get; set; }

    // Last version whose What's New entries were shown; null for users from before the window existed.
    public string? WhatsNewVersion { get; set; }

    public Dictionary<string, Dictionary<string, JObject>> Profiles { get; set; } = [];

    public Dictionary<string, string> CharacterProfiles { get; set; } = [];
    #endregion

    internal bool IsPluginSetupComplete() => PluginSetupCompleteVersion == PluginSetupVersion;
    internal void MarkPluginSetupComplete() => PluginSetupCompleteVersion = PluginSetupVersion;

    [JsonIgnore] public GeneralConfiguration General => _activeGeneral ?? _general;
    [JsonIgnore] public StopConfiguration Stop => _activeStop ?? _stop;
    [JsonIgnore] public DutyConfiguration Duties => _activeDuties ?? _duties;
    [JsonIgnore] public SinglePlayerDutyConfiguration SinglePlayerDuties => _activeQuestBattles ?? _singlePlayerDuties;
    [JsonIgnore] public NotificationConfiguration Notifications => _activeNotifications ?? _notifications;
    [JsonIgnore] public AdvancedConfiguration Advanced => _activeAdvanced ?? _advanced;

    internal GeneralConfiguration BaseGeneral => _general;
    internal AdvancedConfiguration BaseAdvanced => _advanced;

    #region Character Profiles
    internal event EventHandler? LanguageChanged;

    internal void SetLanguage(string language)
    {
        string previousLanguage = General.Language;
        General.Language = language;
        NotifyLanguageChanged(previousLanguage);
    }

    private void NotifyLanguageChanged(string previousLanguage)
    {
        if (!string.Equals(previousLanguage, General.Language, StringComparison.OrdinalIgnoreCase))
            LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    [JsonIgnore] private GeneralConfiguration? _activeGeneral;
    [JsonIgnore] private StopConfiguration? _activeStop;
    [JsonIgnore] private DutyConfiguration? _activeDuties;
    [JsonIgnore] private SinglePlayerDutyConfiguration? _activeQuestBattles;
    [JsonIgnore] private NotificationConfiguration? _activeNotifications;
    [JsonIgnore] private AdvancedConfiguration? _activeAdvanced;

    internal void ActivateForCharacter(string contentId)
    {
        if (!CharacterProfiles.TryGetValue(contentId, out var profileName) ||
            !Profiles.TryGetValue(profileName, out var patches))
        {
            ClearActiveProfile();
            return;
        }

        ApplyPatches(profileName, patches);
    }

    internal void ActivateProfile(string profileName)
    {
        if (!Profiles.TryGetValue(profileName, out var patches))
        {
            ClearActiveProfile();
            return;
        }

        ApplyPatches(profileName, patches);
    }

    internal void ClearActiveProfile()
    {
        string previousLanguage = General.Language;
        CaptureActiveProfile();
        ActiveProfileName = null;
        _activeGeneral = null;
        _activeStop = null;
        _activeDuties = null;
        _activeQuestBattles = null;
        _activeNotifications = null;
        _activeAdvanced = null;
        NotifyLanguageChanged(previousLanguage);
    }

    [JsonIgnore] internal string? ActiveProfileName { get; private set; }

    // Another plugin's profile for this session; it follows renames and ends with a delete.
    [JsonIgnore] internal string? SessionProfile { get; set; }

    private void ApplyPatches(string profileName, Dictionary<string, JObject> patches)
    {
        string previousLanguage = General.Language;
        CaptureActiveProfile();
        ActiveProfileName = profileName;
        _activeGeneral = MergeSection(_general, patches, "General");
        _activeStop = MergeSection(_stop, patches, "Stop");
        _activeDuties = MergeSection(_duties, patches, "Duties");
        _activeQuestBattles = MergeSection(_singlePlayerDuties, patches, "SinglePlayerDuties");
        _activeNotifications = MergeSection(_notifications, patches, "Notifications");
        _activeAdvanced = MergeSection(_advanced, patches, "Advanced");
        NotifyLanguageChanged(previousLanguage);
    }

    private static readonly JsonMergeSettings PatchMerge = new()
    {
        MergeArrayHandling = MergeArrayHandling.Replace,
        MergeNullValueHandling = MergeNullValueHandling.Merge,
    };

    private static T MergeSection<T>(T @base, Dictionary<string, JObject> patches, string sectionKey)
        where T : class
    {
        var merged = JObject.FromObject(@base);
        if (patches.TryGetValue(sectionKey, out var patch))
            merged.Merge(patch, PatchMerge);

        return merged.ToObject<T>()!;
    }

    // A bad patch would break every later load of this profile, so it is checked against the settings first.
    internal Dictionary<string, JObject>? ParsePatches(string json)
    {
        Dictionary<string, object> sections = new()
        {
            ["General"] = _general,
            ["Stop"] = _stop,
            ["Duties"] = _duties,
            ["SinglePlayerDuties"] = _singlePlayerDuties,
            ["Notifications"] = _notifications,
            ["Advanced"] = _advanced,
        };
        try
        {
            if (JToken.Parse(json) is not JObject root)
                return null;

            Dictionary<string, JObject> patches = [];
            foreach (JProperty section in root.Properties())
            {
                if (!sections.TryGetValue(section.Name, out object? @base) || section.Value is not JObject patch)
                    return null;

                JObject merged = JObject.FromObject(@base);
                // A null over a list or object setting would load fine and crash quest selection later.
                if (patch.Properties().Any(x => merged.Property(x.Name, StringComparison.Ordinal) is not { } setting ||
                                                (x.Value.Type == JTokenType.Null && setting.Value.Type != JTokenType.Null)))
                    return null;
                merged.Merge(patch, PatchMerge);
                _ = merged.ToObject(@base.GetType());
                patches[section.Name] = patch;
            }

            return patches;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or FormatException or InvalidCastException or OverflowException)
        {
            return null;
        }
    }

    internal bool SetProfile(string profileName, string patchesJson)
    {
        if (string.IsNullOrWhiteSpace(profileName) || ParsePatches(patchesJson) is not { } patches)
            return false;

        bool active = ActiveProfileName == profileName;
        // Otherwise re-applying it first saves the old settings over the new patches.
        if (active)
            ActiveProfileName = null;
        Profiles[profileName] = patches;
        if (active)
            ApplyPatches(profileName, patches);
        return true;
    }

    internal string? GetProfileJson(string profileName)
    {
        CaptureActiveProfile();
        return Profiles.TryGetValue(profileName, out var patches) ? JsonConvert.SerializeObject(patches) : null;
    }

    [OnSerializing]
    internal void CaptureActiveProfile(StreamingContext context = default)
    {
        if (ActiveProfileName == null || !Profiles.TryGetValue(ActiveProfileName, out var patches))
            return;

        CapturePatch(patches, "General", _general, _activeGeneral);
        CapturePatch(patches, "Stop", _stop, _activeStop);
        CapturePatch(patches, "Duties", _duties, _activeDuties);
        CapturePatch(patches, "SinglePlayerDuties", _singlePlayerDuties, _activeQuestBattles);
        CapturePatch(patches, "Notifications", _notifications, _activeNotifications);
        CapturePatch(patches, "Advanced", _advanced, _activeAdvanced);
    }

    private static void CapturePatch<T>(Dictionary<string, JObject> patches, string sectionKey, T @base, T? active)
        where T : class
    {
        if (active == null)
            return;

        JObject baseJson = JObject.FromObject(@base);
        JObject patch = [];
        foreach (JProperty property in JObject.FromObject(active).Properties())
        {
            if (!JToken.DeepEquals(property.Value, baseJson[property.Name]))
                patch[property.Name] = property.Value.DeepClone();
        }

        if (patch.Count == 0)
            patches.Remove(sectionKey);
        else
            patches[sectionKey] = patch;
    }

    internal void CreateProfile(string profileName)
    {
        Profiles.TryAdd(profileName, []);
    }

    internal void DeleteProfile(string profileName)
    {
        Profiles.Remove(profileName);

        var toRemove = new List<string>();
        foreach (var (charId, name) in CharacterProfiles)
            if (name == profileName)
                toRemove.Add(charId);
        foreach (var charId in toRemove)
            CharacterProfiles.Remove(charId);

        if (SessionProfile == profileName)
            SessionProfile = null;
        if (ActiveProfileName == profileName)
            ClearActiveProfile();
    }

    internal bool RenameProfile(string oldName, string newName)
    {
        if (oldName == newName || Profiles.ContainsKey(newName) || !Profiles.Remove(oldName, out var patches))
            return false;

        Profiles[newName] = patches;
        foreach (var charId in CharacterProfiles.Where(x => x.Value == oldName).Select(x => x.Key).ToList())
            CharacterProfiles[charId] = newName;

        if (ActiveProfileName == oldName)
            ActiveProfileName = newName;
        if (SessionProfile == oldName)
            SessionProfile = newName;
        return true;
    }

    internal void AssignProfile(string contentId, string? profileName)
    {
        if (profileName == null || !Profiles.ContainsKey(profileName))
            CharacterProfiles.Remove(contentId);
        else
            CharacterProfiles[contentId] = profileName;
    }

    internal string? GetProfileForCharacter(string contentId) =>
        CharacterProfiles.TryGetValue(contentId, out var profileName) && Profiles.ContainsKey(profileName)
            ? profileName
            : null;
    #endregion

    #region Variables
    // Saved by name in RewardOrder and RewardRulesOff.
    internal enum ERewardRule
    {
        UnownedCollectible,
        GearUpgrade,
        Coffer,
        AllaganPieces,
        VendorValue,
    }

    internal sealed class GeneralConfiguration
    {
        public string Language { get; set; } = "en";
        public ECombatModule CombatModule { get; set; } = ECombatModule.BossMod;
        public uint MountId { get; set; } = 1;
        public int MountDistance { get; set; } = 50;
        public GrandCompany GrandCompany { get; set; } = GrandCompany.None;
        public Job CombatJob { get; set; } = Job.ADV;
        public Job ArcanistJob { get; set; } = Job.SMN;
        public Job CraftingJob { get; set; } = Job.ADV;
        public Job GatheringJob { get; set; } = Job.ADV;
        public Job SocietyCombatJob { get; set; } = Job.ADV;
        public bool SocietyLowestJob { get; set; }
        public EGearsetUpdateSource GearsetUpdateSource { get; set; } = EGearsetUpdateSource.Vanilla;
        public string ChocoboName { get; set; } = string.Empty;
        public bool SummonChocobo { get; set; }
        public bool CollectJobGear { get; set; } = true;
        public string DisplayName { get; set; } = "Anonymous";
        public bool UseEscToCancelQuesting { get; set; } = true;
        public bool StopOnPlayerMove { get; set; }
        public bool UseQuestionableTheme { get; set; } = true;
        public bool ShowIncompleteSeasonalEvents { get; set; } = true;
        public bool ShowCompleteSeasonalEvents { get; set; }
        public bool QuestIcons { get; set; } = true;
        public bool HideRemainingTasks { get; set; }
        public bool HideInAllInstances { get; set; } = true;
        public bool HidePatch { get; set; }
        public bool HideQuestStartedJob { get; set; }
        public bool HideThingsNotAvailable { get; set; }
        public bool HideQuestRequiredLevel { get; set; }
        public bool ConfigureTextAdvance { get; set; } = true;
        public bool DontSkipCutscenes { get; set; }
        public bool DontShowAnswerSuggestions { get; set; }
        public bool SkipLowPriorityDuties { get; set; }
        public bool UseTickets { get; set; }
        public bool ConfirmCurrencyOverCap { get; set; }
        public bool SameJobThroughoutQuest { get; set; }
        public bool IgnoreNextQuestIfPrioSet { get; set; }
        public bool TitleBarPillCenter { get; set; } = true;
        public bool ClaimMail { get; set; } = true;
        public List<uint> DeliveryNpcs { get; set; } = [];
        public Dictionary<uint, EDeliveryItem> DeliveryItems { get; set; } = [];

        public EDeliveryItem DeliveryItemFor(uint npc) => DeliveryItems.GetValueOrDefault(npc, EDeliveryItem.Gather);
        public bool RunNoviceHall { get; set; } = true;
        public bool SendRetainers { get; set; }
        public bool RetainersOnStart { get; set; }
        public bool RetainersAtBell { get; set; }
        public bool SendVentures { get; set; } = true;
        public bool SendSubmersibles { get; set; } = true;
        public uint RetainerBell { get; set; }
        public bool AutoStepRefreshEnabled { get; set; }
        public int AutoStepRefreshDelaySeconds { get; set; } = 30;
        public int AutoStepRefreshMaxTries { get; set; } = 3;
        public int DeathLimit { get; set; } = 5;
        public List<ERewardRule> RewardOrder { get; set; } = [];
        public HashSet<ERewardRule> RewardRulesOff { get; set; } = [];
        public bool RepairGear { get; set; } = true;
        public int RepairBelowPercent { get; set; } = 30;
    }

    internal sealed class StopConfiguration
    {
        public bool Enabled { get; set; }

        [JsonProperty(ItemConverterType = typeof(ElementIdNConverter))]
        public List<ElementId> QuestsToStopAfter { get; set; } = [];

        [JsonProperty(ItemConverterType = typeof(ElementIdNConverter))]
        public List<ElementId> QuestsToStopWhenAccepted { get; set; } = [];

        public bool LevelToStopAfter { get; set; }
        public int TargetLevel { get; set; } = 50;
        public bool PriorityListEmpty { get; set; }
        public bool RunCommandAfterStop { get; set; }
        public string CommandAfterStop { get; set; } = "";
        public bool RemoveWhenCompleteConditionMet { get; set; }
        public bool RunAfterProblemStop { get; set; }
        public EEndAction EndAction { get; set; }
        public EDestination Destination { get; set; }
        public int WaitSeconds { get; set; }

        // A list, so a profile replaces it as a whole when merged.
        public List<StopPreset> PresetsAfterQuest { get; set; } = [];

        internal string? GetPreset(ElementId questId)
        {
            string id = questId.ToString();
            return PresetsAfterQuest.FirstOrDefault(x => x.QuestId == id)?.Preset;
        }

        internal void SetPreset(ElementId questId, string? preset)
        {
            string id = questId.ToString();
            PresetsAfterQuest.RemoveAll(x => x.QuestId == id);
            if (preset != null)
                PresetsAfterQuest.Add(new StopPreset { QuestId = id, Preset = preset });
        }
    }

    // Outside the profiles: the player's answer and the admin token belong to this install.
    internal sealed class ReportConfiguration
    {
        public bool? Share { get; set; }
        public bool ShowCounts { get; set; } = true;
        public string AdminToken { get; set; } = string.Empty;
        public bool ReportProjectPaths { get; set; }
    }

    // Outside the profile sections, so each character keeps its own record.
    internal sealed class JobGearConfiguration
    {
        // Content id to the sets already collected, as "<job>:<level>".
        public Dictionary<string, List<string>> Collected { get; set; } = [];
    }

    internal sealed class CharacterConfiguration
    {
        public List<ulong> EnabledIds { get; set; } = [];
        public bool StopAtGroupDuties { get; set; }
        public bool ApplyShare { get; set; }
        public string ShareCode { get; set; } = string.Empty;
        public uint ShareCategories { get; set; }
        public Dictionary<ulong, string> ShareApplied { get; set; } = [];
    }

    internal sealed class StopPreset
    {
        public string QuestId { get; set; } = string.Empty;
        public string Preset { get; set; } = string.Empty;
    }

    // Values are Satisfy's run kinds: 0 craft, 1 gather, 2 fish.
    internal enum EDeliveryItem
    {
        Craft,
        Gather,
        Fish,
    }

    internal enum EEndAction
    {
        None,
        LogOut,
        CloseGame,
    }

    internal enum EDestination
    {
        None,
        HomeWorld,
        Auto,
        Inn,
        PrivateEstate,
        FreeCompany,
        Apartment,
        GrandCompany,
    }

    internal sealed class DutyConfiguration
    {
        public bool RunInstancedContentWithAutoDuty { get; set; }
        public bool RunUnsynced { get; set; } = true;
        public int UnsyncLevelGap { get; set; } = 15;
        public bool SetAsideManualDuties { get; set; } = true;
        public bool CatchUpForStory { get; set; }
        public HashSet<uint> WhitelistedDutyCfcIds { get; set; } = [];
        public HashSet<uint> BlacklistedDutyCfcIds { get; set; } = [];
        public Dictionary<string, bool> ExpansionHeaderStates { get; set; } = [];
    }

    internal sealed class SinglePlayerDutyConfiguration
    {
        public bool RunSoloInstancesWithBossMod { get; set; }
        public bool RetryOnFailure { get; set; } = true;
        public int MaxAttempts { get; set; } = 5;

        [SuppressMessage("Performance", "CA1822", Justification = "Will be fixed when no longer WIP")]
        public byte RetryDifficulty => 2;

        public HashSet<uint> WhitelistedSinglePlayerDutyCfcIds { get; set; } = [];
        public HashSet<uint> BlacklistedSinglePlayerDutyCfcIds { get; set; } = [];
        public Dictionary<string, bool> HeaderStates { get; set; } = [];
    }

    internal sealed class NotificationConfiguration
    {
        public bool Enabled { get; set; } = true;
        public XivChatType ChatType { get; set; } = XivChatType.Debug;
        public bool ShowTrayMessage { get; set; }
        public bool FlashTaskbar { get; set; }
        public bool NotifyOnStopCondition { get; set; }
        public bool NotifyOnCriticalFailure { get; set; } = true;
        public bool NotifyOnRequestedStop { get; set; }
        public string Sound { get; set; } = string.Empty;
        public bool OnlyWhenUnfocused { get; set; }
    }

    internal sealed class AdvancedConfiguration
    {
        public bool DebugOverlay { get; set; }
        public bool ShowSavedPos { get; set; }
        public bool ShowFlagPos { get; set; }
        public bool CombatDataOverlay { get; set; }
        public bool HighlightSelectedNpc { get; set; } = true;
        public ObjectHighlightColor HighlightColor { get; set; } = ObjectHighlightColor.Yellow;
        public bool NeverFly { get; set; }
        public bool AdditionalStatusInformation { get; set; }
        public bool ShowTracked { get; set; }
        public bool ShowDailies { get; set; }
        public bool ShowDirector { get; set; }
        public bool ShowActionManager { get; set; }
        public bool ShowNewGamePlus { get; set; }
        public bool ShowHoveredItem { get; set; }
        public bool SkipAetherCurrents { get; set; }
        public bool SkipClassJobQuests { get; set; }
        public bool SkipARealmRebornHardModePrimals { get; set; }
        public bool SkipCrystalTowerRaids { get; set; }
        public bool SkipFeistyLittleChocobo { get; set; }
        public bool StopMSQ { get; set; }
        public bool PreventQuestCompletion { get; set; }
        public bool SkipCraftworksDelivery { get; set; }
        [JsonIgnore] public bool AbandonQuestBeforeCompletion { get; set; }
        [JsonIgnore] public bool RemoveFromPriorityWhenAbandoned { get; set; }
        public bool ShowWindowOnStart { get; set; }
        public bool StartMinimized { get; set; }
        public bool OpenEditor { get; set; }
        public bool NamazuPreferCraft { get; set; }
        public bool Debug { get; set; }
        public bool DebugLocalisation { get; set; }

        public bool AllowPathGeneration { get; set; }
        public bool AutoRedeemRewardItems { get; set; }
        public HashSet<uint> AutoRedeemItemBlacklist { get; set; } = [];
    }

    internal void ResetAutoRedeem()
    {
        _advanced.AutoRedeemRewardItems = false;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (!profile.TryGetValue(nameof(Advanced), out JObject? advancedPatch))
                continue;

            advancedPatch.Remove(nameof(AdvancedConfiguration.AutoRedeemRewardItems));
            if (!advancedPatch.HasValues)
                profile.Remove(nameof(Advanced));
        }
    }

    // The old auto refresh was hidden in 2025 with some users' saved value still on.
    internal void ResetAutoStepRefresh()
    {
        _general.AutoStepRefreshEnabled = false;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (!profile.TryGetValue(nameof(General), out JObject? generalPatch))
                continue;

            generalPatch.Remove(nameof(GeneralConfiguration.AutoStepRefreshEnabled));
            if (!generalPatch.HasValues)
                profile.Remove(nameof(General));
        }
    }

    // The stop command used to run after problem stops too; keep that for setups that already use it.
    internal void KeepProblemStop()
    {
        _stop.RunAfterProblemStop = _stop.RunCommandAfterStop;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (profile.TryGetValue(nameof(Stop), out JObject? stopPatch) &&
                stopPatch.Value<bool?>(nameof(StopConfiguration.RunCommandAfterStop)) is { } runCommand &&
                runCommand != _stop.RunAfterProblemStop)
                stopPatch[nameof(StopConfiguration.RunAfterProblemStop)] = runCommand;
        }
    }

    // Claiming reward mail was saved as off while it had no setting; it is on by default now.
    internal void TurnOnClaimMail()
    {
        _general.ClaimMail = true;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (!profile.TryGetValue(nameof(General), out JObject? generalPatch))
                continue;

            generalPatch.Remove(nameof(GeneralConfiguration.ClaimMail));
            if (!generalPatch.HasValues)
                profile.Remove(nameof(General));
        }
    }

    internal sealed class PriorityConfiguration
    {
        public Dictionary<string, List<string>> Presets { get; set; } = [];
        public bool AddPresetsToList { get; set; }
    }

    internal sealed class JournalConfiguration
    {
        public bool AvailableOnly { get; set; }
        public bool BlueOnly { get; set; }
        public bool HideNoPaths { get; set; }
        public bool HideCompleted { get; set; }
        public bool HideUnobtainable { get; set; }
        public bool HideRepeatable { get; set; }
    }

    internal sealed class DailiesConfiguration
    {
        public List<EAlliedSociety> Societies { get; set; } = [];
        public Dictionary<EAlliedSociety, int> ArrLimits { get; set; } = [];
    }

    internal sealed class PathDataConfiguration
    {
        public bool AutoUpdate { get; set; } = true;

        public long InstalledDataVersion { get; set; }

        public string? BundlePluginVersion { get; set; }

        public DateTimeOffset? LastCheck { get; set; }
    }
    #endregion
    public sealed class ElementIdNConverter : JsonConverter<ElementId>
    {
        public override void WriteJson(JsonWriter writer, ElementId? value, JsonSerializer serializer) => writer.WriteValue(value?.ToString());

        public override ElementId? ReadJson(JsonReader reader, Type objectType, ElementId? existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            string? value = reader.Value is { } raw ? Convert.ToString(raw, CultureInfo.InvariantCulture) : null;
            return value != null ? ElementId.FromString(value) : null;
        }
    }
}
