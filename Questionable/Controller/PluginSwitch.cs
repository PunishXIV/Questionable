namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class PluginSwitch : IDisposable
{
    private const string WigglyQuest = "WigglyQuest";
    private const string Reborn = "BossModReborn";
    private const string BossMod = "BossMod";
    private static readonly TimeSpan SwitchWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan GiveBackAfter = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RepairEvery = TimeSpan.FromMinutes(5);

    private readonly QuestController _questController;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IChatGui _chatGui;
    private readonly ILogger<PluginSwitch> _logger;
    private readonly BossModIpc _bossMod;
    private DateTime _idleSince = DateTime.MinValue;
    private bool _reloading;
    private DateTime _repairedAt = DateTime.MinValue;
    private DateTime _rebornOffAt = DateTime.MinValue;
    private DateTime _bossModOffAt = DateTime.MinValue;
    private bool _turnsOn;

    public PluginSwitch(QuestController questController, Configuration configuration,
        IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IFramework framework,
        IChatGui chatGui, ILogger<PluginSwitch> logger, BossModIpc bossMod)
    {
        _bossMod = bossMod;
        _questController = questController;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _chatGui = chatGui;
        _logger = logger;
        _framework.Update += Update;
    }

    // A temporary disable lasts until the game closes, so a reload still owes the switch back.
    private bool SwitchedOff(string plugin) =>
        (string.Equals(plugin, Reborn, StringComparison.Ordinal) ? _configuration.BossModRebornOffIn : _configuration.WigglyQuestOffIn) == Environment.ProcessId;

    private bool TurnedOn => _configuration.BossModOnIn == Environment.ProcessId;

    // Quest battles can use Boss Mod while the player does the other fights.
    private bool NeedsBossMod => _configuration.General.CombatModule != ECombatModule.None ||
                                 _configuration.SinglePlayerDuties.RunSoloInstancesWithBossMod;

    public bool PrepareBossMod()
    {
        if (!NeedsBossMod)
            return true;

        bool rebornLoaded = IsLoaded(Reborn);
        bool bossModOff = !IsLoaded(BossMod) || _bossModOffAt != DateTime.MinValue;
        if (DateTime.Now - _rebornOffAt < SwitchWait || (!rebornLoaded && !(bossModOff && SwitchedOff(Reborn))))
            return true;

        if (!IsInstalled(BossMod))
        {
            _logger.LogWarning("Quest start blocked: Boss Mod Reborn is loaded and Boss Mod isn't installed");
            _chatGui.PrintError(_L("Boss Mod Reborn doesn't work with Questionable. Install Boss Mod, then start Questionable again."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return false;
        }

        if (rebornLoaded)
            SwitchOff(Reborn, bossModOff
                ? _L("Boss Mod Reborn is switched off and Boss Mod on while Questionable runs; both change back when Questionable stops.")
                : _L("Boss Mod Reborn is switched off while Questionable runs; it comes back on when Questionable stops."));
        if (bossModOff)
        {
            _configuration.BossModOnIn = Environment.ProcessId;
            _pluginInterface.SavePluginConfig(_configuration);
        }

        _turnsOn = bossModOff;
        _bossModOffAt = DateTime.MinValue;
        _rebornOffAt = DateTime.Now;
        // Reborn's unload always takes Boss Mod's IPC with it.
        _repairedAt = DateTime.MinValue;
        _bossMod.IsSwitching = true;
        return true;
    }

    private void Update(IFramework framework)
    {
        if (!EzThrottler.Throttle("PluginSwitch", 500))
            return;

        if (_turnsOn && !IsLoaded(Reborn) && IsUnloaded(IsLoaded(BossMod), !_bossMod.IsSupported(), DateTime.Now - _rebornOffAt))
        {
            _commandManager.ProcessCommand("/xlenableplugintemp \"BossMod\"");
            _logger.LogInformation("Switched Boss Mod on while Questionable runs");
            _turnsOn = false;
            _repairedAt = DateTime.Now;
        }

        if (_reloading && !IsLoaded(BossMod))
        {
            _commandManager.ProcessCommand("/xlenableplugintemp \"BossMod\"");
            _reloading = false;
        }

        if (_bossMod.IsSwitching)
            _bossMod.IsSwitching = Waits(DateTime.Now - _rebornOffAt, _repairedAt > _rebornOffAt && !_reloading && _bossMod.IsReady());

        bool running = _questController.IsRunning ||
                       _questController.AutomationType != QuestController.EAutomationType.Manual;
        if (running)
        {
            _idleSince = DateTime.MinValue;
            if (IsLoaded(WigglyQuest))
                SwitchOff(WigglyQuest, _L("WigglyQuest is switched off while Questionable runs; it comes back on when Questionable stops."));

            if (NeedsBossMod && RepairsBossMod(IsLoaded(BossMod), !_bossMod.IsSupported(), _reloading, DateTime.Now - _repairedAt))
            {
                _logger.LogWarning("Boss Mod is loaded but its IPC is gone, reloading it");
                _commandManager.ProcessCommand("/xldisableplugintemp \"BossMod\"");
                _reloading = true;
                _repairedAt = DateTime.Now;
            }

            return;
        }

        if (!SwitchedOff(WigglyQuest) && !SwitchedOff(Reborn))
            return;

        if (_idleSince == DateTime.MinValue)
            _idleSince = DateTime.Now;
        if (DateTime.Now - _idleSince < GiveBackAfter)
            return;

        if (TurnedOn && _bossModOffAt == DateTime.MinValue)
            SwitchOffBossMod();
        else if (!TurnedOn || IsUnloaded(IsLoaded(BossMod), !_bossMod.IsSupported(), DateTime.Now - _bossModOffAt))
            SwitchBackOn();
    }

    // Either one counts as unloaded before its cleanup empties the IPC names both use (3324).
    internal static bool IsUnloaded(bool loaded, bool ipcGone, TimeSpan sinceOff) =>
        sinceOff >= TimeSpan.FromSeconds(10) || (!loaded && ipcGone && sinceOff >= TimeSpan.FromSeconds(2));

    // A Boss Mod fork's unload empties the IPC names both use, so Boss Mod has none (2902).
    internal static bool RepairsBossMod(bool bossModLoaded, bool ipcGone, bool reloading, TimeSpan sinceRepair) =>
        bossModLoaded && ipcGone && !reloading && sinceRepair >= RepairEvery;

    internal static bool Waits(TimeSpan sinceSwitch, bool bossModBack) => !bossModBack && sinceSwitch < SwitchWait;

    private bool IsLoaded(string internalName) =>
        _pluginInterface.InstalledPlugins.Any(x => string.Equals(x.InternalName, internalName, StringComparison.Ordinal) && x.IsLoaded);

    private bool IsInstalled(string internalName) =>
        _pluginInterface.InstalledPlugins.Any(x => string.Equals(x.InternalName, internalName, StringComparison.Ordinal));

    private void SwitchOffBossMod()
    {
        _commandManager.ProcessCommand("/xldisableplugintemp \"BossMod\"");
        _logger.LogInformation("Switched Boss Mod back off");
        _bossModOffAt = DateTime.Now;
    }

    private void SwitchOff(string plugin, string message)
    {
        _commandManager.ProcessCommand($"/xldisableplugintemp \"{plugin}\"");
        if (!SwitchedOff(plugin))
        {
            _logger.LogInformation("Switched {Plugin} off while Questionable runs", plugin);
            _chatGui.Print(message, CommandHandler.MessageTag, CommandHandler.TagColor);
            Remember(plugin, Environment.ProcessId);
        }
    }

    private void SwitchBackOn()
    {
        if (TurnedOn && _bossModOffAt == DateTime.MinValue)
            SwitchOffBossMod();
        _configuration.BossModOnIn = 0;
        _turnsOn = false;
        _bossModOffAt = DateTime.MinValue;

        foreach (string plugin in new[] { WigglyQuest, Reborn }.Where(SwitchedOff))
        {
            if (!IsLoaded(plugin) && IsInstalled(plugin))
            {
                _commandManager.ProcessCommand($"/xlenableplugintemp \"{plugin}\"");
                _logger.LogInformation("Switched {Plugin} back on", plugin);
            }

            Remember(plugin, 0);
        }
    }

    private void Remember(string plugin, int processId)
    {
        if (string.Equals(plugin, Reborn, StringComparison.Ordinal))
            _configuration.BossModRebornOffIn = processId;
        else
            _configuration.WigglyQuestOffIn = processId;
        _pluginInterface.SavePluginConfig(_configuration);
    }

    public void Dispose()
    {
        _framework.Update -= Update;
        if (SwitchedOff(WigglyQuest) || SwitchedOff(Reborn))
            IpcInvoke.TryOnFrameworkThread(_framework, SwitchBackOn);
    }
}
