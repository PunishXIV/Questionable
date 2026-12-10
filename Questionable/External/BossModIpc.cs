using System.Collections.ObjectModel;
using Dalamud.Plugin.Ipc.Exceptions;

namespace Questionable.External;

[RegisterSingleton]
internal sealed class BossModIpc : Ipc, IDisposable
{
    public override string InternalName => PluginName;
    public override bool IsReady() => IpcInvoke.SafeFunc(() =>
        {
            var _ = _getActivePreset();
            return ProviderLoaded();
        }, fallback: false);
    public enum EPreset
    {
        Overworld,
        QuestBattle,
        Passive
    }

    private const string PluginName = "BossMod";
    private static LocalText ProviderLostReason => _LE("BossMod disappeared. Check its settings and stop its presets, then confirm it is stopped.");

    private static readonly ReadOnlyDictionary<EPreset, PresetDefinition> PresetDefinitions = new Dictionary<EPreset, PresetDefinition>
    {
        { EPreset.Overworld, new("Questionable", "Overworld") },
        { EPreset.QuestBattle, new("Questionable - Quest Battles", "QuestBattle") },
        { EPreset.Passive, new("Questionable - Passive", "Passive") }
    }.AsReadOnly();

    private readonly Configuration _configuration;
    private readonly TerritoryData _territoryData;
    private readonly ICommandManager _commandManager;
    private readonly ILogger<BossModIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("Presets.ClearActive")] private readonly Func<bool> _clearPreset = null!;
    [EzIPC("Presets.Create")] private readonly Func<string, bool, bool> _createPreset = null!;
    [EzIPC("Presets.GetActive")] private readonly Func<string?> _getActivePreset = null!;
    [EzIPC("Presets.GetActiveList")] private readonly Func<List<string>> _getActivePresets = null!;
    [EzIPC("Presets.Get")] private readonly Func<string, string?> _getPreset = null!;
    [EzIPC("Presets.SetActive")] private readonly Func<string, bool> _setPreset = null!;
    [EzIPC("Presets.Delete")] private readonly Func<string, bool> _deletePreset = null!;
    [EzIPC("Configuration")] private readonly Func<IReadOnlyList<string>, bool, IReadOnlyList<string>> _configurationCommand = null!;

    public BossModIpc(Configuration configuration, TerritoryData territoryData, ICommandManager commandManager,
        ILogger<BossModIpc> logger, IChatGui chatGui)
    {
        _chatGui = chatGui;
        _configuration = configuration;
        _territoryData = territoryData;
        _commandManager = commandManager;
        _logger = logger;
        _disposalTokens = EzIPC.Init(this, PluginName, SafeWrapper.None);
    }

    private readonly IChatGui _chatGui;
    private readonly HashSet<string> _written = [];
    private Session? _session;
    private bool _removePending;
    private bool _rebornInstalled;

    public bool HasQuestBattle => _session is { IsQuestBattle: true };
    public bool HasPendingCleanup => _session is { Stopping: true };
    public string? CleanupReason => _session?.Reason?.Shown;

    // Boss Mod also returns null for multiple presets.
    public bool CanConfirmStopped
    {
        get
        {
            try
            {
                return _session is { } session &&
                    (session.ProviderLost || (session.ControlLost && session.Settings.All(x => !x.Pending))) &&
                    ProviderAvailable() && ActivePresetCount() == 0;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public bool TryConfirmStopped()
    {
        if (!CanConfirmStopped)
            return false;

        // The old Boss Mod is gone; don't restore its snapshot into the new one.
        _session = null;
        TryRemovePresets();
        return true;
    }

    public bool IsSupported()
    {
        try
        {
            _getActivePreset();
            return true;
        }
        catch (Exception e)
        {
            return !IpcInvoke.IsMissing(e);
        }
    }

    private int? ActivePresetCount()
    {
        try
        {
            return ActivePresets().Count;
        }
        catch (Exception e) when (IpcInvoke.IsMissing(e))
        {
            return null;
        }
    }
    public bool IsRebornInstalled()
    {
        if (EzThrottler.Throttle("IsRebornInstalled", miliseconds: 1000))
            _rebornInstalled = IsPluginLoaded("BossModReborn");
        return _rebornInstalled;
    }

    public bool RebornWithoutBossMod() => IsRebornInstalled() && !IsLoaded();

    private bool ProviderLoaded() => IsLoaded() || RebornWithoutBossMod();

    // Reborn has no AIConfig.Enabled; reading it returns an error text.
    private bool HasOldAi() => !RebornWithoutBossMod();

    // Reborn has no Presets.GetActiveList, only its one active preset.
    private List<string> ActivePresets() => ActivePresets(_getActivePresets, _getActivePreset, RebornWithoutBossMod);

    internal static List<string> ActivePresets(Func<List<string>> list, Func<string?> single, Func<bool> rebornAlone)
    {
        try
        {
            return list();
        }
        catch (Exception e) when (IpcInvoke.IsMissing(e) && rebornAlone())
        {
            return single() is { } active ? [active] : [];
        }
    }

    public bool RebornOnSoloDuty(QuestController.QuestProgress? quest) =>
        RebornSoloDuty(quest?.FindStep()?.InteractionType, RebornWithoutBossMod());

    internal static bool RebornSoloDuty(EInteractionType? step, bool rebornAlone) =>
        rebornAlone && step == EInteractionType.SinglePlayerDuty;

    private PresetDefinition AddPreset(EPreset preset)
    {
        PresetDefinition definition = PresetDefinitions[preset];
        ClearObstacleMaps();
        if (!_written.Contains(definition.Name) || _getPreset(definition.Name) == null)
        {
            if (!_createPreset(definition.Content, true))
                throw new TaskException(_LE("BossMod rejected creation of preset '{0}'.", definition.Name));
            _written.Add(definition.Name);
        }
        return definition;
    }

    // Every create or delete rewrites Boss Mod's whole preset file.
    public void RemovePresets()
    {
        _removePending = true;
        TryRemovePresets();
    }

    public void KeepPresets() => _removePending = false;

    private void TryRemovePresets()
    {
        if (!_removePending || _session != null)
            return;
        try
        {
            if (_written.Count > 0)
            {
                List<string> active = ActivePresets();
                foreach (string name in _written.Where(x => !active.Contains(x)))
                    _deletePreset(name);
                _written.Clear();
            }
            _removePending = false;
        }
        catch (Exception)
        {
        }
    }

    public void SetActivePreset(EPreset preset) => ActivatePreset(preset, questBattle: false);

    public void StartQuestBattle() => ActivatePreset(EPreset.QuestBattle, questBattle: true);

    private void ActivatePreset(EPreset preset, bool questBattle)
    {
        Session session = Acquire(questBattle);
        try
        {
            OverrideSetting(session, "AutorotationConfig", "ClearPresetOnCombatEnd", false);
            if (questBattle)
            {
                OverrideSetting(session, "AutorotationConfig", "ClearPresetOnDeath", false);
                OverrideSetting(session, "ZoneModuleConfig", "EnableQuestBattles", true);
            }
            PresetDefinition definition = AddPreset(preset);
            // Boss Mod's old AI fights the presets.
            if (HasOldAi() && ReadSetting("AIConfig", "Enabled"))
                WriteSetting("AIConfig", "Enabled", false);

            string? previousExpected = session.ExpectedPreset;
            bool previousPending = session.PresetPending;
            session.ExpectedPreset = definition.Name;
            session.PresetPending = true; // SetActive can apply its change and then throw.
            if (!_setPreset(definition.Name))
            {
                session.ExpectedPreset = previousExpected;
                session.PresetPending = previousPending;
                throw new TaskException(_LE("BossMod rejected activation of preset '{0}'.", definition.Name));
            }
        }
        catch (Exception e)
        {
            MarkFailed(session, e);
            throw e is NeedsPlayerException || session.ProviderLost
                ? new NeedsPlayerException(session.Reason!.Value, e)
                : new TaskException(session.Reason!.Value, e);
        }
    }

    private Session Acquire(bool questBattle)
    {
        if (HasPendingCleanup)
            throw new TaskException(_session?.Reason ?? _LE("Waiting for BossMod cleanup."));
        if (_session != null)
        {
            VerifyPreset();
            _session.IsQuestBattle |= questBattle;
            return _session;
        }

        // With both loaded, either one may answer until PluginSwitch has reloaded Boss Mod.
        if (IsRebornInstalled() && IsLoaded())
            throw new NeedsPlayerException(_LE("Boss Mod Reborn is loaded and answers Boss Mod's calls. Disable Boss Mod Reborn and use Boss Mod."));
        if (!ProviderAvailable())
            throw new NeedsPlayerException(_LE("Boss Mod isn't answering. Turn Boss Mod off and on again in /xlplugins, then restart Questionable."));

        return _session = new Session(questBattle);
    }

    public void VerifyPreset()
    {
        if (_session is not { } session)
            throw new TaskException(_LE("Questionable's BossMod preset is no longer active."));
        if (session.Stopping)
            throw session.ControlLost || session.ProviderLost
                ? new NeedsPlayerException(session.Reason!.Value)
                : new TaskException(session.Reason!.Value);
        try
        {
            EnsureProvider(session);
            List<string> active = session.PresetPending ? ActivePresets() : [];
            EPresetCheck check = session.PresetPending
                ? CheckPreset(active, session.ExpectedPreset, session.SwitchedBack)
                : EPresetCheck.Ok;
            if (check == EPresetCheck.SwitchBack)
            {
                session.SwitchedBack = true;
                _logger.LogWarning("Another plugin switched BossMod away from {Preset} (active: {Active}); switching it back once",
                    session.ExpectedPreset, PresetNames(active));
                // Boss Mod re-adds its AI preset on every rebuild while its AI is on.
                if (active.Contains(AiPreset) && HasOldAi() && ReadSetting("AIConfig", "Enabled"))
                {
                    WriteSetting("AIConfig", "Enabled", false);
                    _chatGui.Print(_L("Boss Mod's AI was switched on during the fight; Questionable switched it off again, since it fights Questionable's preset."),
                        CommandHandler.MessageTag, CommandHandler.TagColor);
                }
                if (_setPreset(session.ExpectedPreset!))
                {
                    active = ActivePresets();
                    check = CheckPreset(active, session.ExpectedPreset, session.SwitchedBack);
                }
            }
            if (check != EPresetCheck.Ok)
            {
                session.ControlLost = true;
                session.PresetPending = false;
                throw new NeedsPlayerException(active.Contains(AiPreset)
                    ? _LE("Boss Mod's AI was switched on during Questionable's fight (/vbm ai on). Switch it off with /vbm ai off, then restart Questionable.")
                    : _LE("BossMod's active preset changed to {0}. Stop its presets, then confirm it is stopped.", PresetNames(active)));
            }
        }
        catch (Exception e)
        {
            MarkFailed(session, e);
            throw e is NeedsPlayerException || session.ProviderLost
                ? new NeedsPlayerException(session.Reason!.Value, e)
                : new TaskException(session.Reason!.Value, e);
        }
    }

    public void PollQuestBattle()
    {
        if (HasPendingCleanup)
        {
            if (!StopPreset())
                throw new TaskException(_session?.Reason ?? _LE("Waiting for BossMod cleanup."));
        }
        else if (HasQuestBattle)
            VerifyPreset();
    }

    public void StopQuestBattle()
    {
        if (HasQuestBattle && !StopPreset())
            throw new TaskException(_session?.Reason ?? _LE("Waiting for BossMod cleanup."));
    }

    public bool PausePreset() => SetPaused(paused: true);

    public bool ResumePreset() => SetPaused(paused: false);

    private bool SetPaused(bool paused)
    {
        if (_session is not { } session)
            return false;
        try
        {
            VerifyPreset();
            if (paused)
            {
                if (session.PausedPreset != null)
                    return true;
                session.PausedPreset = session.ExpectedPreset ??
                    throw new TaskException(_LE("Questionable has no BossMod preset to pause."));
            }
            string? desired = paused ? null : session.PausedPreset ??
                throw new TaskException(_LE("Questionable has no paused BossMod preset to resume."));
            session.ExpectedPreset = desired;
            bool accepted = desired == null ? ClearPreset() : _setPreset(desired);
            if (!accepted ||
                (ActivePresetCount() > 1) ||
                !string.Equals(_getActivePreset(), desired, StringComparison.Ordinal))
                throw new TaskException(_LE("BossMod rejected the combat item rotation change."));
            if (!paused)
                session.PausedPreset = null;
            return true;
        }
        catch (Exception e)
        {
            MarkFailed(session, e);
            return false;
        }
    }

    public bool StopPreset()
    {
        if (_session is not { } session)
            return true;
        session.Stopping = true;
        try
        {
            EnsureProvider(session);
            if (session.PresetPending)
            {
                if (!ClearPreset())
                    throw new TaskException(_LE("BossMod rejected turning its presets off."));
                session.PresetPending = false;
            }
        }
        catch (Exception e)
        {
            MarkFailed(session, e);
        }

        bool settingsRestored = !session.ProviderLost && RestoreSettings(session);
        if (session.ProviderLost || session.ControlLost || session.PresetPending || !settingsRestored)
            return false;
        _session = null;
        TryRemovePresets();
        return true;
    }

    internal enum EPresetCheck
    {
        Ok,
        SwitchBack,
        Lost,
    }

    private const string AiPreset = "VBM Multibox";

    internal static string PresetNames(IReadOnlyList<string> active) =>
        active.Count == 0 ? "no preset" : string.Join(", ", active.Select(x => $"'{x}'"));

    internal static EPresetCheck CheckPreset(IReadOnlyList<string> active, string? expected, bool switchedBack)
    {
        if (active.Count <= 1 && string.Equals(active.Count == 1 ? active[0] : null, expected, StringComparison.Ordinal))
            return EPresetCheck.Ok;
        return switchedBack || expected == null ? EPresetCheck.Lost : EPresetCheck.SwitchBack;
    }

    // False also means no preset was active.
    private bool ClearPreset() =>
        _clearPreset() ||
        (_getActivePreset() == null && ActivePresetCount() is null or 0);

    public void ClearObstacleMaps() => _commandManager.ProcessCommand("/vbm clear-maps");

    private bool ProviderAvailable()
    {
        bool available;
        try
        {
            available = ProviderLoaded() && IsSupported();
        }
        catch (Exception)
        {
            available = false;
        }
        if (!available && _session is { } session)
        {
            session.ProviderLost = session.Stopping = true;
            session.Reason = ProviderLostReason;
        }
        return available;
    }

    private void EnsureProvider(Session session)
    {
        if (session.ProviderLost || !ProviderAvailable())
        {
            session.ProviderLost = true;
            throw new NeedsPlayerException(ProviderLostReason);
        }
    }

    private void MarkFailed(Session session, Exception exception)
    {
        session.Stopping = true;
        if (!ProviderAvailable())
            session.ProviderLost = true;
        session.Reason = session.ProviderLost
            ? ProviderLostReason
            : TaskException.TextOf(exception);
    }

    private void OverrideSetting(Session session, string type, string field, bool value)
    {
        if (session.Settings.Any(x => x.Type == type && x.Field == field))
            return;
        EnsureProvider(session);
        bool previous = ReadSetting(type, field);
        var setting = new SettingOverride(type, field, previous, value);
        session.Settings.Add(setting);
        if (previous != value)
        {
            setting.Pending = true; // A throwing IPC can still have applied the value.
            WriteSetting(type, field, value);
        }
    }

    private bool RestoreSettings(Session session)
    {
        foreach (SettingOverride setting in session.Settings.Where(x => x.Pending))
        {
            try
            {
                EnsureProvider(session);
                if (ReadSetting(setting.Type, setting.Field) == setting.Applied)
                    WriteSetting(setting.Type, setting.Field, setting.Previous);
                setting.Pending = false;
            }
            catch (Exception e)
            {
                MarkFailed(session, e);
                if (session.ProviderLost)
                    break;
            }
        }
        return session.Settings.All(x => !x.Pending);
    }

    private bool ReadSetting(string type, string field)
    {
        // This endpoint takes the command without "cfg".
        IReadOnlyList<string> result = _configurationCommand([type, field], false);
        if (result.Count != 1 || !bool.TryParse(result[0], out bool value))
        {
            if (Svc.PluginInterface.InstalledPlugins.Any(x => x.InternalName == "BossModReborn"))
                throw new NeedsPlayerException(_LE("Boss Mod Reborn didn't unload cleanly and still answers Boss Mod's calls. Restart the game, then restart Questionable."));
            throw new TaskException(_LE("Unable to read BossMod setting {0}.{1}.", type, field));
        }
        return value;
    }

    private void WriteSetting(string type, string field, bool value)
    {
        IReadOnlyList<string> result = _configurationCommand([type, field, value ? "true" : "false"], false);
        if (result.Count != 0 || ReadSetting(type, field) != value)
            throw new TaskException(_LE("BossMod rejected setting {0}.{1} to {2}.", type, field, value));
    }

    private sealed class Session(bool questBattle)
    {
        public bool SwitchedBack { get; set; }
        public string? ExpectedPreset { get; set; }
        public string? PausedPreset { get; set; }
        public bool PresetPending { get; set; }
        public bool IsQuestBattle { get; set; } = questBattle;
        public bool Stopping { get; set; }
        public bool ProviderLost { get; set; }
        public bool ControlLost { get; set; }
        public LocalText? Reason { get; set; }
        public List<SettingOverride> Settings { get; } = [];
    }

    private sealed class SettingOverride(string type, string field, bool previous, bool applied)
    {
        public string Type { get; } = type;
        public string Field { get; } = field;
        public bool Previous { get; } = previous;
        public bool Applied { get; } = applied;
        public bool Pending { get; set; }
    }

    public bool CanRunQuestBattle(ElementId questId, SinglePlayerDutyOptions? dutyOptions)
    {
        if (!IsSupported())
            return false;

        if (!_configuration.SinglePlayerDuties.RunSoloInstancesWithBossMod)
            return false;

        dutyOptions ??= new();
        if (!_territoryData.TryGetQuestBattleCfc(questId, dutyOptions.Index, out TerritoryData.CfcData? cfcData))
            return false;

        if (_configuration.SinglePlayerDuties.BlacklistedSinglePlayerDutyCfcIds.Contains(cfcData.Id))
            return false;

        if (_configuration.SinglePlayerDuties.WhitelistedSinglePlayerDutyCfcIds.Contains(cfcData.Id))
            return true;

        return dutyOptions.Enabled;
    }

    public void Dispose() => DisposeAll(_disposalTokens);

    public sealed class PresetDefinition(string name, string fileName)
    {
        public string Name { get; } = name;
        public string Content { get; } = Load(fileName);

        public static string Load(string name)
        {
            Stream stream =
                typeof(BossModIpc).Assembly.GetManifestResourceStream(
                    $"Questionable.Controller.CombatModules.BossModPreset.{name}") ??
                throw new InvalidOperationException(_LF("Preset {0} was not found", name));
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }
    }
}

[RegisterSingleton<ICombatModule, BossModModule>(Duplicate = DuplicateStrategy.Append)]
internal sealed class BossModModule
(
    ILogger<BossModModule> logger,
    BossModIpc bossModIpc,
    Configuration configuration,
    IFramework framework) : ICombatModule, IDisposable
{
    public string Name => "Boss Mod";

    public bool MovesPlayer => true;

    public bool CanHandleFight(CombatController.CombatData combatData)
    {
        if (configuration.General.CombatModule != ECombatModule.BossMod)
            return false;

        return bossModIpc.IsSupported();
    }

    public bool Start(CombatController.CombatData combatData)
    {
        try
        {
            bossModIpc.SetActivePreset(BossModIpc.EPreset.Overworld);
            return true;
        }
        catch (IpcError e)
        {
            logger.LogWarning(e, "Could not start combat");
            return false;
        }
    }

    public bool Pause() => bossModIpc.PausePreset();

    public bool Resume() => bossModIpc.ResumePreset();

    public bool Stop()
    {
        try
        {
            return bossModIpc.StopPreset();
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not turn off combat");
            return false;
        }
    }

    public void Update(IGameObject gameObject)
    {
    }

    public void VerifyActive() => bossModIpc.VerifyPreset();

    public bool CanAttack(IBattleNpc target) => true;

    public void Dispose() => IpcInvoke.TryOnFrameworkThread(framework, () =>
    {
        Stop();
        bossModIpc.RemovePresets();
    }, logger);
}

[RegisterSingleton]
internal sealed class BossModPresetCleanup : IDisposable
{
    private readonly QuestController _questController;
    private readonly BossModIpc _bossModIpc;

    public BossModPresetCleanup(QuestController questController, BossModIpc bossModIpc)
    {
        _questController = questController;
        _bossModIpc = bossModIpc;
        _questController.AutomationTypeChanged += OnAutomationTypeChanged;
    }

    public void Dispose() => _questController.AutomationTypeChanged -= OnAutomationTypeChanged;

    private void OnAutomationTypeChanged(object? sender, AutomationEventArgs e)
    {
        if (e.AutomationType == QuestController.EAutomationType.Manual)
            _bossModIpc.RemovePresets();
        else
            _bossModIpc.KeepPresets();
    }
}
