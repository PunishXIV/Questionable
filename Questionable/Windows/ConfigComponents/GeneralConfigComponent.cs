using System.Xml.Linq;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Genesis;
using Lumina.Excel.Sheets;
using GrandCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;
namespace Questionable.Windows.ConfigComponents;

[RegisterSingleton]
internal sealed class GeneralConfigComponent : ConfigComponent
{
    private static readonly (Job ClassJob, string Name) DefaultClassJob = (Job.ADV, _L("Auto (highest level/item level)"));

    private readonly string[] _grandCompanyNames =
        [_L("Auto"), _L("Maelstrom"), _L("Twin Adder"), _L("Immortal Flames")];

    private readonly PathDataUpdater _pathDataUpdater;
    private readonly IDataManager _dataManager;
    private readonly ItemBlacklistSelector _itemBlacklistSelector;
    private readonly PluginConfigComponent _plugins;
    private readonly AutoRetainerIpc _autoRetainer;
    private uint? _itemToRemove;
    private readonly Lazy<List<Job>> _sortedClassJobs;
    private readonly Lazy<(Job[] Ids, string[] Names)> _combatJobs;
    private readonly Lazy<(Job[] Ids, string[] Names)> _craftJobs;
    private readonly Lazy<(Job[] Ids, string[] Names)> _gatherJobs;
    private readonly Lazy<(uint[] Ids, string[] Names)> _bells;
    private readonly Lazy<(uint[] Ids, string[] Names)> _mounts;
    private (ulong ContentId, ushort Owned, uint[] Ids, string[] Names)? _ownedMounts;
    private string _languageSearch = string.Empty;
    private string _mountSearch = string.Empty;

    public GeneralConfigComponent(
        IDalamudPluginInterface pluginInterface,
        Configuration configuration,
        IDataManager dataManager,
        ClassJobUtils classJobUtils,
        PathDataUpdater pathDataUpdater,
        PluginConfigComponent plugins,
        AutoRetainerIpc autoRetainer)
        : base(pluginInterface, configuration)
    {
        _plugins = plugins;
        _autoRetainer = autoRetainer;
        _pathDataUpdater = pathDataUpdater;
        _dataManager = dataManager;
        _itemBlacklistSelector = new(dataManager);

        _sortedClassJobs = new(() => [.. classJobUtils.SortedJobs.Select(x => x.ClassJob)]);
        _combatJobs = new(() => BuildJobList(
            Enum.GetValues<Job>().Where(x => x != Job.ADV && !x.IsCrafter() && !x.IsGatherer() && !x.IsClass()),
            prependDefault: true));
        _craftJobs = new(() => BuildJobList(
            Enum.GetValues<Job>().Where(x => x != Job.ADV && x.IsCrafter()),
            prependDefault: true));
        _bells = new(() =>
        (
            [SummoningBell.Nearest, SummoningBell.Inn, SummoningBell.Apartment, SummoningBell.PrivateHouse,
                SummoningBell.FcHouse, .. SummoningBell.Bells.Select(x => x.TerritoryId)],
            [_L("Nearest bell, found by MappingTheRealm"), _L("Inn room"), _L("Apartment"), _L("Private house"),
                _L("Free company house"),
                .. SummoningBell.Bells.Select(x => dataManager.GetExcelSheet<TerritoryType>().GetRow(x.TerritoryId).PlaceName.Value.Name.ExtractText())]
        ));
        _gatherJobs = new(() => BuildJobList(
            Enum.GetValues<Job>().Where(x => x == Job.MIN || x == Job.BTN),
            prependDefault: true));
        _mounts = new(() => BuildMounts(dataManager));
    }

    private static (uint[] Ids, string[] Names) BuildMounts(IDataManager dataManager)
    {
        List<(uint Id, string Name)> mounts = [.. dataManager.GetExcelSheet<Mount>()
            .Where(x => x is { RowId: > 0, Icon: > 0 })
            .Select(x => (Id: x.RowId, Name: x.Singular.ExtractText()))
            .Where(x => !string.IsNullOrEmpty(x.Name))
            .OrderBy(x => x.Name, StringComparer.Ordinal)];
        return ([MappingTheRealmIpc.OwnMount, MappingTheRealmIpc.RouletteMount, .. mounts.Select(x => x.Id)],
            [_L("MappingTheRealm's setting"), _L("Mount Roulette"), .. mounts.Select(x => x.Name)]);
    }

    private unsafe (uint[] Ids, string[] Names) OwnedMounts()
    {
        (uint[] ids, string[] names) = _mounts.Value;
        PlayerState* playerState = PlayerState.Instance();
        if (playerState == null || !playerState->IsLoaded)
            return (ids, names);

        if (_ownedMounts is not { } cached || cached.ContentId != playerState->ContentId ||
            cached.Owned != playerState->NumOwnedMounts)
        {
            (uint[] ownedIds, string[] ownedNames) = KeepOwned(ids, names, id => PlayerState.Instance()->IsMountUnlocked(id));
            cached = (playerState->ContentId, playerState->NumOwnedMounts, ownedIds, ownedNames);
            _ownedMounts = cached;
        }

        return (cached.Ids, cached.Names);
    }

    internal static (uint[] Ids, string[] Names) KeepOwned(uint[] ids, string[] names, Func<uint, bool> isOwned)
    {
        int[] keep = [.. Enumerable.Range(0, ids.Length)
            .Where(i => ids[i] is MappingTheRealmIpc.OwnMount or MappingTheRealmIpc.RouletteMount || isOwned(ids[i]))];
        return ([.. keep.Select(i => ids[i])], [.. keep.Select(i => names[i])]);
    }

    private (Job[] Ids, string[] Names) BuildJobList(IEnumerable<Job> source, bool prependDefault)
    {
        List<Job> sorted = _sortedClassJobs.Value;
        List<Job> jobs = [.. source.OrderBy(x => sorted.IndexOf(x))];
        if (prependDefault)
        {
            Job[] ids = [DefaultClassJob.ClassJob, .. jobs];
            string[] names = [DefaultClassJob.Name, .. jobs.Select(x => x.ToString())];
            return (ids, names);
        }

        return ([.. jobs], [.. jobs.Select(x => x.ToString())]);
    }

    public void DrawGeneral()
    {
        using var _ = ImRaii.TextWrapPos(ImGui.GetWindowContentRegionMax().X);
        DrawPreferences();
        DrawUi();
        DrawUpdates();
    }

    public void DrawQuestingPage()
    {
        using var _ = ImRaii.TextWrapPos(ImGui.GetWindowContentRegionMax().X);
        DrawQuesting();
        DrawStoryQuests();
        DrawExtraQuests();
        DrawRecovery();
    }

    public void DrawRewardsPage()
    {
        using var _ = ImRaii.TextWrapPos(ImGui.GetWindowContentRegionMax().X);
        DrawBetweenQuests();
        DrawRewardRules();
        DrawRewardRedemption();
    }

    private static readonly Dictionary<string, string> EnglishNames = new(StringComparer.Ordinal)
    {
        ["en"] = "English",
        ["ja-jp"] = "Japanese",
        ["zh-cn"] = "Chinese (Simplified)",
        ["zh-tw"] = "Chinese (Traditional)",
        ["ko"] = "Korean",
    };

    private static readonly Lazy<Dictionary<string, string>> LanguageSamples = new(() =>
    {
        string[] keys = ["Language", "Preferences", "Preferred combat job", "Mount for travel",
            "The mount MappingTheRealm calls on Questionable's trips. 'MappingTheRealm's setting' uses the mount chosen in MappingTheRealm."];
        using Stream stream = typeof(GeneralConfigComponent).Assembly.GetManifestResourceStream("Resources.I18N.xml")!;
        return XDocument.Load(stream).Root!.Elements("Entry")
            .Where(x => keys.Contains(x.Element("Key")?.Value))
            .SelectMany(x => x.Elements("Value"))
            .GroupBy(x => x.Attribute("lang")!.Value, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => string.Concat(x.Select(v => v.Value)), StringComparer.Ordinal);
    });

    private static unsafe bool CanDraw(string text)
    {
        var font = ImGui.GetFont();
        foreach (char character in text)
        {
            if (character > 0x7F && font.FindGlyphNoFallback(character) == null)
                return false;
        }

        return true;
    }

    private void DrawPreferences()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Preferences"));
        Vector2 size = ControlSize;
        Dictionary<string, string> languages = new(StringComparer.Ordinal){
            { "en",    _L("English") },
            { "ja-jp", _L("Japanese") },
            { "zh-cn", _L("Chinese (Simplified)") },
            { "zh-tw", _L("Chinese (Traditional)") },
            { "ko",    _L("Korean") },
        };
        string language = Configuration.General.Language;
        // Dalamud only loads Korean / Chinese glyphs when Dalamud itself uses that language; without them the window is boxes.
        string[] codes = languages.Keys.Where(x => string.Equals(x, language, StringComparison.Ordinal) || CanDraw(LanguageSamples.Value.GetValueOrDefault(x, ""))).ToArray();
        string[] names = codes.Select(x => CanDraw(languages[x]) ? languages[x] : EnglishNames[x]).ToArray();
        Widgets.SettingRow(_L("Language"), size, () =>
        {
            if (ImGuiComponentsLocal.DrawSearchableCombo("", codes, names, Configuration.General.Language,
                    ref _languageSearch, ref language, width: size.X))
            {
                Configuration.SetLanguage(language);
                Save();
            }
        });

        DrawComboOption(_L("Preferred Grand Company"), [.. Enumerable.Range(0, _grandCompanyNames.Length).Select(x => (GrandCompany)x)],
            _grandCompanyNames,
            () => Configuration.General.GrandCompany,
            value => Configuration.General.GrandCompany = value);

        (uint[] mountIds, string[] mountNames) = OwnedMounts();
        uint mount = Configuration.General.TravelMount;
        Widgets.SettingRow(_L("Mount for travel"), size, () =>
        {
            if (ImGuiComponentsLocal.DrawSearchableCombo("", mountIds, mountNames, Configuration.General.TravelMount,
                    ref _mountSearch, ref mount, width: size.X))
            {
                Configuration.General.TravelMount = mount;
                Save();
            }
        }, _L("The mount MappingTheRealm calls on Questionable's trips. 'MappingTheRealm's setting' uses the mount chosen in MappingTheRealm."));

        _plugins.DrawCombatPicker();

        (Job[] combatJobIds, string[] combatJobNames) = _combatJobs.Value;
        DrawComboOption(_L("Preferred combat job"), combatJobIds, combatJobNames,
            () => Configuration.General.CombatJob,
            v => Configuration.General.CombatJob = v,
            _L("The job Questionable switches to when a quest needs a combat job and you're on another one, such as after a crafting or gathering quest, some A Realm Reborn side quests and allied society quests. Jobs without a gearset are skipped, so with only one levelled job it just uses that one."));

        DrawComboOption(_L("Arcanist job line"), [Job.SMN, Job.SCH], [_L("Summoner"), _L("Scholar")],
            () => Configuration.General.ArcanistJob,
            v => Configuration.General.ArcanistJob = v,
            _L("Which job's quests and soul crystal an Arcanist works towards."));

        (Job[] craftJobIds, string[] craftJobNames) = _craftJobs.Value;
        DrawComboOption(_L("Preferred crafting job"), craftJobIds, craftJobNames,
            () => Configuration.General.CraftingJob,
            v => Configuration.General.CraftingJob = v);

        (Job[] gatherJobIds, string[] gatherJobNames) = _gatherJobs.Value;
        DrawComboOption(_L("Preferred gathering job"), gatherJobIds, gatherJobNames,
            () => Configuration.General.GatheringJob,
            v => Configuration.General.GatheringJob = v);

        DrawComboOption(_L("Allied society combat job"),
            [(Job.ADV, false), (Job.ADV, true), .. combatJobIds[1..].Select(x => (x, false))],
            [_L("Same as preferred combat job"), _L("Lowest level that can take the quest"), .. combatJobNames[1..]],
            () => (Configuration.General.SocietyCombatJob, Configuration.General.SocietyLowestJob),
            v => (Configuration.General.SocietyCombatJob, Configuration.General.SocietyLowestJob) = v,
            _L("Battle society quests switch to this job. 'Lowest level' picks your lowest combat job that can take the quest, to level alt jobs. The next other quest switches back to your preferred combat job."));

        DrawSwitch(_L("Namazu: do them as a crafter, not a gatherer"),
            () => Configuration.Advanced.NamazuPreferCraft,
            value => Configuration.Advanced.NamazuPreferCraft = value,
            _L("Namazu quests can be done as a crafter or a gatherer; this picks which."));

        using (ImRaii.Disabled(!StylistIpc.IsInstalled))
        {
            DrawComboOption(_L("Equip gear with"), Enum.GetValues<EGearsetUpdateSource>(), Enum.GetNames<EGearsetUpdateSource>(),
                () => Configuration.General.GearsetUpdateSource,
                value => Configuration.General.GearsetUpdateSource = value,
                StylistIpc.IsInstalled ? null : _L("Stylist is not installed."));
        }

        Widgets.SettingRow(_L("Chocobo name"), size, () =>
        {
            string chocoboName = Configuration.General.ChocoboName;
            string randomName = NameGenerator.GenerateFirstName(fast: Configuration.General.GrandCompany == 0);
            ImGui.SetNextItemWidth(size.X);
            if (ImGui.InputTextEx("##ChocoboName", randomName, ref chocoboName, 20))
                Configuration.General.ChocoboName = chocoboName;

            if (ImGui.IsItemDeactivatedAfterEdit())
            {
                if (string.IsNullOrWhiteSpace(Configuration.General.ChocoboName))
                    Configuration.General.ChocoboName = randomName;
                Save();
            }
        }, _L("The name to give your chocobo during the \"My Little Chocobo\" quest.") + "\n" +
           _L("Generates a random name if invalid or left blank."));
    }

    private void DrawUi()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("UI"));
        bool showEvents = DrawSwitch(_L("Show seasonal events"),
            () => Configuration.General.ShowIncompleteSeasonalEvents,
            value => Configuration.General.ShowIncompleteSeasonalEvents = value);

        using (ImRaii.Disabled(!showEvents))
        using (ImRaii.PushIndent())
        {
            DrawSwitch(_L("Also show finished event quests"),
                () => Configuration.General.ShowCompleteSeasonalEvents,
                value => Configuration.General.ShowCompleteSeasonalEvents = value);
        }

        DrawSwitch(_L("Hide quest window in all instanced duties"),
            () => Configuration.General.HideInAllInstances,
            value => Configuration.General.HideInAllInstances = value);

        DrawSwitch(_L("Show remaining tasks"),
            () => Configuration.General.ShowRemainingTasks,
            value => Configuration.General.ShowRemainingTasks = value,
            _L("Lists what Questionable is doing now and the next few steps in the quest window."));

        DrawSwitch(_L("Show window on start"),
            () => Configuration.Advanced.ShowWindowOnStart,
            value => Configuration.Advanced.ShowWindowOnStart = value,
            _L("When enabled, the quest window opens when the plugin loads."));

        DrawSwitch(_L("Start minimized"),
            () => Configuration.Advanced.StartMinimized,
            value => Configuration.Advanced.StartMinimized = value,
            _L("When enabled, the quest window starts minimized."));
    }

    private void DrawQuesting()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("While questing"));
        bool textAdvance = DrawSwitch(_L("Set up TextAdvance for questing"),
            () => Configuration.General.ConfigureTextAdvance,
            value => Configuration.General.ConfigureTextAdvance = value,
            _L("While Questionable runs, TextAdvance accepts and turns in quests, skips cutscenes and dialogue, and hands over requested items. Quest reward choices need this."));

        if (textAdvance)
        {
            using (ImRaii.PushIndent())
            {
                DrawSwitch(_L("Don't skip cutscenes or dialogue"),
                    () => Configuration.General.DontSkipCutscenes,
                    value => Configuration.General.DontSkipCutscenes = value,
                    _L("TextAdvance still accepts and turns in quests, but you watch cutscenes and click through dialogue yourself."));
            }
        }

        DrawSwitch(_L("Keep going when a reward goes over a currency cap"),
            () => Configuration.General.ConfirmCurrencyOverCap,
            value => Configuration.General.ConfirmCurrencyOverCap = value,
            _L("When a quest reward would take your gil, company seals or tomestones over the cap. Off: Questionable stops so you can spend them. On: it keeps going and the extra is lost."));

        DrawSwitch(_L("Switch back to the job a quest was started with"),
            () => Configuration.General.SameJobThroughoutQuest,
            value => Configuration.General.SameJobThroughoutQuest = value,
            _L("Class and job quests must be finished on the class they were accepted on. If you've changed job since, Questionable switches back before talking to the quest's NPCs."));

        DrawSwitch(_L("Keep your chocobo companion summoned"),
            () => Configuration.General.SummonChocobo,
            value => Configuration.General.SummonChocobo = value,
            _L("Summons your chocobo companion in the field with Gysahl Greens when it isn't summoned or has under 5 minutes left (needs 'My Feisty Little Chocobo'). Knightshopper buys 99 more when you run out. Pandora's Box auto-summon pauses while Questionable runs."));

        DrawSwitch(_L("Skip sniping"),
            () => Configuration.General.SkipSniping,
            value => Configuration.General.SkipSniping = value,
            _L("Skips the sniping minigame in quests while Questionable runs. Off: Questionable waits there so you can do it yourself, and dailies with sniping are skipped."));

        DrawSwitch(_L("Do active time maneuvers"),
            () => Configuration.General.ClearTimeManeuvers,
            value => Configuration.General.ClearTimeManeuvers = value,
            _L("Presses the buttons for you when a prompt appears in a duty or quest battle while Questionable runs. Off: you press them yourself."));

        DrawSwitch(_L("Try quests without a path"),
            () => Configuration.General.TryQuestsWithoutPath,
            value => Configuration.General.TryQuestsWithoutPath = value,
            _L("Also does quests nobody has made a path for, when the game's own data says clearly what to do. Nobody has tested these, so stay at your keyboard; the journal marks them with a flask. Quests with duties, quest battles or items to bring stay out."));
    }

    private void DrawBetweenQuests()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Between quests"));
        DrawSwitch(_L("Collect free job gear"),
            () => Configuration.General.CollectJobGear,
            value => Configuration.General.CollectJobGear = value,
            _L("Between quests, fetches the free level 80, 89 and 99 job gear (The Tempest, Old Sharlayan, Tuliyollal) once its shop is unlocked and it beats what you wear, then equips your best gear. Once per character and job."));

        bool repairGear = DrawSwitch(_L("Repair gear"),
            () => Configuration.General.RepairGear,
            value => Configuration.General.RepairGear = value,
            _L("Between quests, Questionable repairs gear below the set condition: with Dark Matter when one of your crafters can, otherwise at the nearest mender for gil."));

        using (ImRaii.Disabled(!repairGear))
        using (ImRaii.PushIndent())
        {
            DrawNumber(_L("Repair below condition (%)"),
                () => Configuration.General.RepairBelowPercent,
                value => Configuration.General.RepairBelowPercent = value, 1, 99, 5);
        }

        DrawSwitch(_L("Claim Mog Station and reward mail"),
            () => Configuration.General.ClaimMail,
            value => Configuration.General.ClaimMail = value,
            _L("Between quests, when a delivery moogle is nearby or you're in Limsa Lominsa, Gridania or Ul'dah, walks to it and has Mogmail claim waiting Mog Station and reward mail. Never teleports just for mail. Mogmail's Auto Pop decides whether items get used. Needs Mogmail."));

        DrawSwitch(_L("Run the Hall of the Novice for the Neophyte's Ring"),
            () => Configuration.General.RunNoviceHall,
            value => Configuration.General.RunNoviceHall = value,
            _L("Before a main story quest, at class level 49-59 without the Neophyte's Ring, AutoDuty runs the three new Hall of the Novice exercises. The ring gives 30% more EXP up to level 60. Needs AutoDuty with duties on."));
    }

    public void DrawRetainersPage()
    {
        using var _ = ImRaii.TextWrapPos(ImGui.GetWindowContentRegionMax().X);
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("AutoRetainer"));
        using var disabled = ImRaii.Disabled(!_autoRetainer.IsReady());
        Configuration.GeneralConfiguration general = Configuration.General;

        DrawSwitch(_L("Send out between quests"), () => general.SendRetainers, value => general.SendRetainers = value);
        DrawSwitch(_L("Send out when you start questing"), () => general.RetainersOnStart,
            value => general.RetainersOnStart = value);

        using (ImRaii.Disabled(!general.SendRetainers && !general.RetainersOnStart))
        {
            DrawComboOption(_L("Characters"), [false, true],
                [_L("All AutoRetainer characters (multi-mode)"), _L("Only this character, at a summoning bell")],
                () => general.RetainersAtBell, value => general.RetainersAtBell = value,
                general.RetainersAtBell
                    ? _L("Questionable goes to the summoning bell you pick and AutoRetainer sends this character's retainers there, then switches AutoRetainer off again. No character switching. Inn and housing bells need Lifestream.")
                    : _L("AutoRetainer does one multi-mode pass over all its multi-mode characters, then Questionable logs back in to this character and keeps questing. Needs Lifestream."));

            if (general.RetainersAtBell)
            {
                (uint[] ids, string[] names) = _bells.Value;
                DrawComboOption(_L("Summoning bell"), ids, names, () => general.RetainerBell,
                    value => general.RetainerBell = value);
            }

            DrawSwitch(_L("Retainers"), () => general.SendVentures, value => general.SendVentures = value);
            using (ImRaii.Disabled(general.RetainersAtBell))
                DrawSwitch(_L("Submersibles"), () => general.SendSubmersibles, value => general.SendSubmersibles = value,
                    general.RetainersAtBell ? _L("Submersibles go through AutoRetainer's multi-mode only.") : null);
        }
    }

    private void DrawRecovery()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Recovery and reports"));
        DrawNumber(_L("Deaths on one step before stopping"),
            () => Configuration.General.DeathLimit,
            value => Configuration.General.DeathLimit = value, 1, 10,
            help: _L("After a death Questionable returns and retries the step; it stops once you die this many times on the same step."));

        DrawSwitch(_L("Share quest results to help fix paths"),
            () => Configuration.Reports.Share == true,
            value => Configuration.Reports.Share = value,
            _L("After each quest Questionable runs, it sends whether the path worked. If it stopped, also the step, what went wrong, plugin versions and its last ten actions. When a quest errors, it also uploads the troubleshooting zip (Questionable's logs and settings, with your character names removed), kept for 30 days. Never your account or IP address. Reports are kept for 180 days."));
    }

    private void DrawStoryQuests()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Needed for the main story"));
        DrawPickUp(_L("Pick up ARR hard mode primal quests"),
            () => Configuration.Advanced.SkipARealmRebornHardModePrimals,
            value => Configuration.Advanced.SkipARealmRebornHardModePrimals = value,
            _L("Hard mode Ifrit/Garuda/Titan are required for the Patch 2.5 quest 'Good Intentions' and to start Heavensward."));

        DrawPickUp(_L("Pick up Crystal Tower quests"),
            () => Configuration.Advanced.SkipCrystalTowerRaids,
            value => Configuration.Advanced.SkipCrystalTowerRaids = value,
            _L("Crystal Tower raids are required for the Patch 2.55 quest 'A Time to Every Purpose' and to start Heavensward."));

        if (Configuration.Advanced.SkipARealmRebornHardModePrimals || Configuration.Advanced.SkipCrystalTowerRaids)
        {
            using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.Amber))
                ImGui.TextWrapped(_L("With one of these off, you have to do those quests yourself before Heavensward."));
        }
    }

    private void DrawExtraQuests()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Extras along the way"));
        DrawPickUp(_L("Pick up aether currents and aether current quests"),
            () => Configuration.Advanced.SkipAetherCurrents,
            value => Configuration.Advanced.SkipAetherCurrents = value,
            _L("When off, you pick up aether currents yourself, or later with an aether current preset in Priority Quests."));

        DrawPickUp(_L("Pick up class and job quests"),
            () => Configuration.Advanced.SkipClassJobQuests,
            value =>
            {
                Configuration.Advanced.SkipRoleQuests ??= Configuration.Advanced.SkipClassJobQuests;
                Configuration.Advanced.SkipClassJobQuests = value;
            },
            _L("Turning this off isn't recommended if you queue with the Duty Finder or Party Finder: ARR, Heavensward and Stormblood (level 70) skills come from these quests."));

        bool roleQuests = DrawPickUp(_L("Pick up role quests"),
            () => Configuration.Advanced.SkipRoleQuests ?? Configuration.Advanced.SkipClassJobQuests,
            value => Configuration.Advanced.SkipRoleQuests = value,
            _L("The Shadowbringers role quests for your current job, until you finish one role's story."));

        using (ImRaii.Disabled(!roleQuests))
        using (ImRaii.PushIndent())
        {
            DrawSwitch(_L("Also Endwalker and Dawntrail role quests"),
                () => Configuration.Advanced.LaterRoleQuests,
                value => Configuration.Advanced.LaterRoleQuests = value);
        }

        DrawPickUp(_L("Pick up \"My Feisty Little Chocobo\""),
            () => Configuration.Advanced.SkipFeistyLittleChocobo,
            value => Configuration.Advanced.SkipFeistyLittleChocobo = value,
            _L("'My Feisty Little Chocobo' lets your chocobo companion fight with you in the field. When on, it is done automatically after 'My Little Chocobo'."));

        DrawSwitch(_L("Pick up basic unlocks"),
            () => Configuration.Advanced.BasicUnlocks,
            value => Configuration.Advanced.BasicUnlocks = value,
            _L("Four short quests at level 15-19: 'Color Your World' (dyes), 'If I Had a Glamour' (glamour), 'Rising to the Challenge' (challenge log) and 'Marvelously Mutable Materia' (materia)."));

        using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted))
            ImGui.TextWrapped(_L("Custom deliveries, delivery moogles, levequests, job unlocks and more are presets in Priority Quests."));
    }

    private void DrawRewardRules()
    {
        using Widgets.CardScope card = QstWidgets.TitledCard(_L("Quest reward choice"));
        using (ImRaii.PushColor(ImGuiCol.Text, QstTheme.TextMuted))
            ImGui.TextWrapped(_L("The first ticked rule that matches picks the reward; otherwise the highest vendor value. Needs \"Set up TextAdvance for questing\" on the Questing page."));

        List<Configuration.ERewardRule> order = Configuration.General.RewardOrder
            .Concat(RewardPickHandler.DefaultOrder).Distinct().ToList();
        for (int i = 0; i < order.Count; i++)
        {
            Configuration.ERewardRule rule = order[i];
            using ImRaii.IdDisposable id = ImRaii.PushId((int)rule);
            using (ImRaii.Disabled(i == 0))
            {
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.ArrowUp))
                    MoveRewardRule(order, i, i - 1);
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(i == order.Count - 1))
            {
                if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.ArrowDown))
                    MoveRewardRule(order, i, i + 1);
            }

            ImGui.SameLine();
            bool enabled = !Configuration.General.RewardRulesOff.Contains(rule);
            bool changed = ImGui.Checkbox("##Enabled", ref enabled);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(RewardRuleLabel(rule));
            if (ImGui.IsItemClicked())
            {
                enabled = !enabled;
                changed = true;
            }

            if (changed)
            {
                if (enabled)
                    Configuration.General.RewardRulesOff.Remove(rule);
                else
                    Configuration.General.RewardRulesOff.Add(rule);
                Save();
            }
        }
    }

    private void MoveRewardRule(List<Configuration.ERewardRule> order, int from, int to)
    {
        (order[from], order[to]) = (order[to], order[from]);
        Configuration.General.RewardOrder = order;
        Save();
    }

    private static string RewardRuleLabel(Configuration.ERewardRule rule) => rule switch
    {
        Configuration.ERewardRule.UnownedCollectible => _L("Unowned collectible (mount, minion, orchestrion roll, card, fashion accessory)"),
        Configuration.ERewardRule.GearUpgrade => _L("Gear upgrade for your current job"),
        Configuration.ERewardRule.Coffer => _L("Gear coffer for your current job"),
        Configuration.ERewardRule.AllaganPieces => _L("Allagan pieces (sold for gil)"),
        _ => _L("Highest vendor value"),
    };

    // The settings store "skip".
    private bool DrawPickUp(string label, Func<bool> getSkip, Action<bool> setSkip, string help) =>
        DrawSwitch(label, () => !getSkip(), value => setSkip(!value), help);

    private void DrawRewardRedemption()
    {
        using (QstWidgets.TitledCard(_L("Reward item redemption")))
        {
            bool autoRedeemRewardItems = DrawSwitch(_L("Automatically open redeemable items (coffers, minions, emotes, etc.)"),
                () => Configuration.Advanced.AutoRedeemRewardItems,
                value => Configuration.Advanced.AutoRedeemRewardItems = value,
                _L("After turning in a quest (or before accepting one), uses items that unlock mounts, minions, orchestrion rolls, emotes and similar. Turn off to open them yourself."));

            using (ImRaii.Disabled(!autoRedeemRewardItems))
            {
                using (ImRaii.PushIndent())
                {
                    ImGui.TextWrapped(_L(
                        "Items on this list are never opened automatically. Add venture coffers, Grand Company coffers, or anything else you want to keep closed."));

                    HashSet<uint> blacklist = Configuration.Advanced.AutoRedeemItemBlacklist;
                    _itemBlacklistSelector.OnSelect = itemId =>
                    {
                        if (blacklist.Add(itemId))
                            Save();
                    };
                    _itemBlacklistSelector.DrawSelection(blacklist);

                    if (blacklist.Count > 0)
                    {
                        if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.Trash, _L("Clear all"), _L("Hold CTRL to enable this button.")))
                        {
                            blacklist.Clear();
                            Save();
                        }

                        ImGui.Separator();
                    }

                    foreach (uint itemId in blacklist.OrderBy(x => x))
                    {
                        using (ImRaii.PushId($"BlacklistItem{itemId}"))
                        {
                            float right = ImGui.GetCursorPosX() + Widgets.Available;
                            string name = _dataManager.ItemName(itemId);
                            ImGui.AlignTextToFramePadding();
                            ImGui.Text($"{name} ({itemId})");

                            using (ImRaii.PushFont(UiBuilder.IconFont))
                            {
                                ImGui.SameLine();
                                ImGui.SetCursorPosX(right - ImGui.CalcTextSize(FontAwesomeIcon.Times.ToIconString()).X -
                                                    ImGui.GetStyle().FramePadding.X * 2);
                            }

                            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Times))
                                _itemToRemove = itemId;
                        }
                    }

                    if (_itemToRemove is uint removeId)
                    {
                        blacklist.Remove(removeId);
                        _itemToRemove = null;
                        Save();
                    }
                }
            }
        }
    }

    private void DrawUpdates()
    {
        using (QstWidgets.TitledCard(_L("Updates")))
        {
            DrawSwitch(_L("Automatically download quest/gathering path updates"),
                () => Configuration.PathData.AutoUpdate,
                value => Configuration.PathData.AutoUpdate = value,
                _L("Downloads newer quest/gathering paths without needing a full plugin update."));

            DrawSwitch(_L("Show community quest results"),
                () => Configuration.Reports.ShowCounts,
                value => Configuration.Reports.ShowCounts = value,
                _L("Shows how often each quest's path worked for others in the last 30 days: green works, orange needs more reports, red has problems, grey has no data. Sends nothing about you."));

            if (ImGui.Button(_L("Check for path updates now")))
                _pathDataUpdater.CheckForUpdatesManually();

            ImGui.SameLine();
            ImGui.TextColored(QstTheme.TextMuted, _pathDataUpdater.Status);

            long installedVersion = Configuration.PathData.InstalledDataVersion;
            ImGui.TextColored(QstTheme.TextMuted,
                installedVersion == 0
                    ? _L("Using the path data bundled with the plugin.")
                    : _LF("Downloaded path data version: {0}", installedVersion));
        }
    }
}
