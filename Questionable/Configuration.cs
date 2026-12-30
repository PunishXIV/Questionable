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
    internal void Save() => Svc.PluginInterface.SavePluginConfig(this);

    private static Configuration? _runtimeInstance;

    internal static Configuration Instance() => Volatile.Read(ref _runtimeInstance)
        ?? throw new InvalidOperationException("Runtime configuration has not been initialized.");

    internal static void InitializeRuntime(Configuration configuration) =>
        Interlocked.Exchange(ref _runtimeInstance, configuration);

    internal static void ClearRuntime(Configuration configuration) =>
        Interlocked.CompareExchange(ref _runtimeInstance, null, configuration);
    public const int PluginSetupVersion = 6;
    public const int PluginConfigVersion = 2;
    public int PluginSetupCompleteVersion { get; set; }
    [JsonProperty(nameof(General))] private GeneralConfiguration OwnGeneral { get; } = new();
    [JsonProperty(nameof(Stop))] private StopConfiguration OwnStop { get; } = new();
    [JsonProperty(nameof(Duties))] private DutyConfiguration OwnDuties { get; } = new();
    [JsonProperty(nameof(SinglePlayerDuties))] private SinglePlayerDutyConfiguration OwnSinglePlayerDuties { get; } = new();
    [JsonProperty(nameof(Notifications))] private NotificationConfiguration OwnNotifications { get; } = new();
    [JsonProperty(nameof(Advanced))] private AdvancedConfiguration OwnAdvanced { get; } = new();
    [JsonProperty(nameof(Dailies))] private DailiesConfiguration OwnDailies { get; } = new();
    public WindowConfig DebugWindowConfig { get; } = new();
    public WindowConfig ConfigWindowConfig { get; } = new();
    public WindowConfig JournalWindowConfig { get; } = new();
    public Dictionary<string, bool> OpenSections { get; set; } = [];
    public PriorityConfiguration Priority { get; } = new();
    public CharacterConfiguration Characters { get; } = new();
    public JobGearConfiguration JobGear { get; } = new();
    public ReportConfiguration Reports { get; } = new();
    public PathDataConfiguration PathData { get; } = new();
    public JournalConfiguration Journal { get; } = new();
    public int Version { get; set; } = PluginConfigVersion;
    public int WigglyQuestOffIn { get; set; }
    public int BossModRebornOffIn { get; set; }
    public int BossModOnIn { get; set; }

    public bool AutoRedeemOffResetApplied { get; set; }
    public bool ProblemStopApplied { get; set; }
    public bool ClaimMailOnApplied { get; set; }

    public string? WhatsNewVersion { get; set; }

    public Dictionary<string, Dictionary<string, JObject>> Profiles { get; set; } = [];

    public Dictionary<string, string> CharacterProfiles { get; set; } = [];

    internal bool IsPluginSetupComplete() => PluginSetupCompleteVersion == PluginSetupVersion;
    internal void MarkPluginSetupComplete() => PluginSetupCompleteVersion = PluginSetupVersion;

    [JsonIgnore] public GeneralConfiguration General => _activeGeneral ?? OwnGeneral;
    [JsonIgnore] public StopConfiguration Stop => _activeStop ?? OwnStop;
    [JsonIgnore] public DutyConfiguration Duties => _activeDuties ?? OwnDuties;
    [JsonIgnore] public SinglePlayerDutyConfiguration SinglePlayerDuties => _activeQuestBattles ?? OwnSinglePlayerDuties;
    [JsonIgnore] public NotificationConfiguration Notifications => _activeNotifications ?? OwnNotifications;
    [JsonIgnore] public AdvancedConfiguration Advanced => _activeAdvanced ?? OwnAdvanced;
    [JsonIgnore] public DailiesConfiguration Dailies => _activeDailies ?? OwnDailies;

    internal GeneralConfiguration BaseGeneral => OwnGeneral;
    internal AdvancedConfiguration BaseAdvanced => OwnAdvanced;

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
    [JsonIgnore] private DailiesConfiguration? _activeDailies;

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
        _activeDailies = null;
        NotifyLanguageChanged(previousLanguage);
    }

    [JsonIgnore] internal string? ActiveProfileName { get; private set; }

    [JsonIgnore] internal string? SessionProfile { get; set; }

    private void ApplyPatches(string profileName, Dictionary<string, JObject> patches)
    {
        string previousLanguage = General.Language;
        CaptureActiveProfile();
        ActiveProfileName = profileName;
        _activeGeneral = MergeSection(OwnGeneral, patches, "General");
        _activeStop = MergeSection(OwnStop, patches, "Stop");
        _activeDuties = MergeSection(OwnDuties, patches, "Duties");
        _activeQuestBattles = MergeSection(OwnSinglePlayerDuties, patches, "SinglePlayerDuties");
        _activeNotifications = MergeSection(OwnNotifications, patches, "Notifications");
        _activeAdvanced = MergeSection(OwnAdvanced, patches, "Advanced");
        _activeDailies = MergeSection(OwnDailies, patches, "Dailies");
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

    internal Dictionary<string, JObject>? ParsePatches(string json)
    {
        Dictionary<string, object> sections = new()
        {
            ["General"] = OwnGeneral,
            ["Stop"] = OwnStop,
            ["Duties"] = OwnDuties,
            ["SinglePlayerDuties"] = OwnSinglePlayerDuties,
            ["Notifications"] = OwnNotifications,
            ["Advanced"] = OwnAdvanced,
            ["Dailies"] = OwnDailies,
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
                // A null over a list or object setting loads fine and crashes quest selection later.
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

        bool active = string.Equals(ActiveProfileName, profileName, StringComparison.Ordinal);
        // Re-applying it first would save the old settings over the new patches.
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

        CapturePatch(patches, "General", OwnGeneral, _activeGeneral);
        CapturePatch(patches, "Stop", OwnStop, _activeStop);
        CapturePatch(patches, "Duties", OwnDuties, _activeDuties);
        CapturePatch(patches, "SinglePlayerDuties", OwnSinglePlayerDuties, _activeQuestBattles);
        CapturePatch(patches, "Notifications", OwnNotifications, _activeNotifications);
        CapturePatch(patches, "Advanced", OwnAdvanced, _activeAdvanced);
        CapturePatch(patches, "Dailies", OwnDailies, _activeDailies);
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
            if (string.Equals(name, profileName, StringComparison.Ordinal))
                toRemove.Add(charId);
        foreach (var charId in toRemove)
            CharacterProfiles.Remove(charId);

        if (string.Equals(SessionProfile, profileName, StringComparison.Ordinal))
            SessionProfile = null;
        if (string.Equals(ActiveProfileName, profileName, StringComparison.Ordinal))
            ClearActiveProfile();
    }

    internal bool RenameProfile(string oldName, string newName)
    {
        if (string.Equals(oldName, newName, StringComparison.Ordinal) || Profiles.ContainsKey(newName) || !Profiles.Remove(oldName, out var patches))
            return false;

        Profiles[newName] = patches;
        foreach (var charId in CharacterProfiles.Where(x => string.Equals(x.Value, oldName, StringComparison.Ordinal)).Select(x => x.Key).ToList())
            CharacterProfiles[charId] = newName;

        if (string.Equals(ActiveProfileName, oldName, StringComparison.Ordinal))
            ActiveProfileName = newName;
        if (string.Equals(SessionProfile, oldName, StringComparison.Ordinal))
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
        public Genesis.ThemeChoice? SelectedTheme { get; set; }
        public bool UseDalamudTheme { get; set; }
        // Stays above CombatModule: loading a removed plugin below turns it on.
        public bool CombatPluginRemoved { get; set; }

        public ECombatModule CombatModule
        {
            get;
            set
            {
                bool known = Enum.IsDefined(value);
                field = known ? value : ECombatModule.BossMod;
                CombatPluginRemoved |= !known;
            }
        } = ECombatModule.BossMod;

        public uint TravelMount { get; set; }
        public GrandCompany GrandCompany { get; set; } = GrandCompany.None;
        public Job CombatJob { get; set; } = Job.ADV;
        public bool LowestCombatJob { get; set; }
        public Job ArcanistJob { get; set; } = Job.SMN;
        public Job CraftingJob { get; set; } = Job.ADV;
        public Job GatheringJob { get; set; } = Job.ADV;
        public Job SocietyCombatJob { get; set; } = Job.ADV;
        public bool SocietyLowestJob { get; set; }
        public bool SocietyDamageFirst { get; set; }
        public EGearsetUpdateSource GearsetUpdateSource { get; set; } = EGearsetUpdateSource.Vanilla;
        public string ChocoboName { get; set; } = string.Empty;
        public bool SummonChocobo { get; set; }
        public bool SkipSniping { get; set; } = true;
        public bool ClearTimeManeuvers { get; set; } = true;
        public bool CollectJobGear { get; set; } = true;
        public string DisplayName { get; set; } = "Anonymous";
        public bool ShowIncompleteSeasonalEvents { get; set; } = true;
        public bool ShowCompleteSeasonalEvents { get; set; }
        public bool HideInAllInstances { get; set; } = true;
        public bool ShowRemainingTasks { get; set; }
        public bool ConfigureTextAdvance { get; set; } = true;
        public bool DontSkipCutscenes { get; set; }
        public bool ConfirmCurrencyOverCap { get; set; }
        public bool SameJobThroughoutQuest { get; set; }
        public bool TitleBarPillCenter { get; set; } = true;
        public bool ClaimMail { get; set; } = true;
        public bool TryQuestsWithoutPath { get; set; }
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
        public bool BeforeRankUpQuests { get; set; }
        public bool RunCommandAfterStop { get; set; }
        public string CommandAfterStop { get; set; } = "";
        public bool RemoveWhenCompleteConditionMet { get; set; }
        public bool RunAfterProblemStop { get; set; }
        public EEndAction EndAction { get; set; }
        public EDestination Destination { get; set; }
        public int WaitSeconds { get; set; }

        // A list, so a profile replaces it as a whole.
        public List<StopPreset> PresetsAfterQuest { get; set; } = [];

        internal string? GetPreset(ElementId questId)
        {
            string id = questId.ToString();
            return PresetsAfterQuest.FirstOrDefault(x => string.Equals(x.QuestId, id, StringComparison.Ordinal))?.Preset;
        }

        internal void SetPreset(ElementId questId, string? preset)
        {
            string id = questId.ToString();
            PresetsAfterQuest.RemoveAll(x => string.Equals(x.QuestId, id, StringComparison.Ordinal));
            if (preset != null)
                PresetsAfterQuest.Add(new StopPreset { QuestId = id, Preset = preset });
        }
    }

    internal sealed class ReportConfiguration
    {
        public bool? Share { get; set; }
        public bool ShowCounts { get; set; } = true;
        public string AdminToken { get; set; } = string.Empty;
        public bool ReportProjectPaths { get; set; }
    }

    internal sealed class JobGearConfiguration
    {
        public Dictionary<string, List<string>> Collected { get; set; } = [];
    }

    internal sealed class CharacterConfiguration
    {
        public List<ulong> EnabledIds { get; set; } = [];
        public Dictionary<ulong, uint> EmptyMailCount { get; set; } = [];
        public bool StopAtGroupDuties { get; set; }
        public bool StopButtonsEndList { get; set; }
        public bool ApplyShare { get; set; }
        public string ShareCode { get; set; } = string.Empty;
        public uint ShareCategories { get; set; }
        public Dictionary<ulong, string> ShareApplied { get; set; } = [];
        public Dictionary<ulong, CharacterResult> Results { get; set; } = [];
    }

    internal sealed class CharacterResult
    {
        public CharacterRun.EResult Result { get; set; }
        public string Reason { get; set; } = string.Empty;
        public List<ushort> Quests { get; set; } = [];
    }

    internal sealed class StopPreset
    {
        public string QuestId { get; set; } = string.Empty;
        public string Preset { get; set; } = string.Empty;
    }

    // Satisfy's run kinds: 0 craft, 1 gather, 2 fish.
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
        public bool LootOutsideMainScenario { get; set; } = true;
        public HashSet<uint> WhitelistedDutyCfcIds { get; set; } = [];
        public HashSet<uint> BlacklistedDutyCfcIds { get; set; } = [];
        public Dictionary<string, bool> ExpansionHeaderStates { get; set; } = [];
    }

    internal sealed class SinglePlayerDutyConfiguration
    {
        public bool RunSoloInstancesWithBossMod { get; set; }
        public bool RetryOnFailure { get; set; } = true;
        public int MaxAttempts { get; set; } = 5;

        public const byte RetryDifficulty = 2;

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
        public bool? SkipRoleQuests { get; set; }
        public bool BasicUnlocks { get; set; } = true;
        public bool SkipARealmRebornHardModePrimals { get; set; }
        public bool SkipCrystalTowerRaids { get; set; }
        public bool SkipFeistyLittleChocobo { get; set; }
        public bool StopMSQ { get; set; }
        public bool PreventQuestCompletion { get; set; }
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
        OwnAdvanced.AutoRedeemRewardItems = false;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (!profile.TryGetValue(nameof(Advanced), out JObject? advancedPatch))
                continue;

            advancedPatch.Remove(nameof(AdvancedConfiguration.AutoRedeemRewardItems));
            if (!advancedPatch.HasValues)
                profile.Remove(nameof(Advanced));
        }
    }

    // Setups that already used the stop command keep it after problem stops.
    internal void KeepProblemStop()
    {
        OwnStop.RunAfterProblemStop = OwnStop.RunCommandAfterStop;

        foreach (Dictionary<string, JObject> profile in Profiles.Values)
        {
            if (profile.TryGetValue(nameof(Stop), out JObject? stopPatch) &&
                stopPatch.Value<bool?>(nameof(StopConfiguration.RunCommandAfterStop)) is { } runCommand &&
                runCommand != OwnStop.RunAfterProblemStop)
                stopPatch[nameof(StopConfiguration.RunAfterProblemStop)] = runCommand;
        }
    }

    // Saved as off before it had a setting.
    internal void TurnOnClaimMail()
    {
        OwnGeneral.ClaimMail = true;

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
