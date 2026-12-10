namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class PluginSwitch : IDisposable
{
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
    private readonly Target[] _targets;
    private DateTime _idleSince = DateTime.MinValue;
    private EReload _reload;
    private DateTime _parkedAt = DateTime.MinValue;
    private DateTime _repairedAt = DateTime.MinValue;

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
        _targets =
        [
            new("WigglyQuest", () => true,
                () => _L("WigglyQuest is switched off while Questionable runs; it comes back on when Questionable stops."),
                () => _configuration.WigglyQuestOffIn, x => _configuration.WigglyQuestOffIn = x),
            // Reborn answers Boss Mod's IPC names too.
            new("BossModReborn", () => IsLoaded("BossMod"),
                () => _L("Boss Mod Reborn is switched off while Questionable runs; it comes back on when Questionable stops."),
                () => _configuration.BossModRebornOffIn, x => _configuration.BossModRebornOffIn = x),
        ];
        _framework.Update += Update;
    }

    private void Update(IFramework framework)
    {
        if (!EzThrottler.Throttle("PluginSwitch", 500))
            return;

        (_reload, string? command) = Reload(_reload, IsLoaded("BossModReborn"), IsLoaded("BossMod"));
        if (command != null)
        {
            _logger.LogInformation("Reloading Boss Mod after Boss Mod Reborn: {Command}", command);
            _commandManager.ProcessCommand(command);
            _repairedAt = DateTime.Now;
        }

        bool running = _questController.IsRunning ||
                       _questController.AutomationType != QuestController.EAutomationType.Manual;
        if (running)
        {
            _idleSince = DateTime.MinValue;
            if (_configuration.BossModOffIn == Environment.ProcessId)
            {
                if (!IsLoaded("BossMod"))
                    _commandManager.ProcessCommand("/xlenableplugintemp \"BossMod\"");
                _logger.LogInformation("Switched BossMod back on for Questionable");
                _configuration.BossModOffIn = 0;
                _pluginInterface.SavePluginConfig(_configuration);
            }

            foreach (Target target in _targets)
                if (IsLoaded(target.InternalName) && target.When())
                    SwitchOff(target);

            if (RepairsBossMod(IsLoaded("BossMod"), IsLoaded("BossModReborn"), !_bossMod.IsSupported(), _reload,
                    DateTime.Now - _repairedAt))
            {
                _logger.LogWarning("Boss Mod is loaded but its IPC is gone, reloading it");
                _commandManager.ProcessCommand("/xldisableplugintemp \"BossMod\"");
                _reload = EReload.Disabled;
                _repairedAt = DateTime.Now;
            }

            return;
        }

        if (!_targets.Any(SwitchedOff))
            return;

        if (_idleSince == DateTime.MinValue)
            _idleSince = DateTime.Now;
        if (DateTime.Now - _idleSince < GiveBackAfter)
            return;

        bool rebornOff = _targets.Any(x => x.InternalName == "BossModReborn" && SwitchedOff(x));
        if (ParksBossMod(rebornOff, IsLoaded("BossMod"), _configuration.BossModOffIn == Environment.ProcessId))
        {
            _commandManager.ProcessCommand("/xldisableplugintemp \"BossMod\"");
            _logger.LogInformation("Switched BossMod off before giving Boss Mod Reborn back");
            _configuration.BossModOffIn = Environment.ProcessId;
            _pluginInterface.SavePluginConfig(_configuration);
            _parkedAt = DateTime.Now;
            return;
        }

        // Boss Mod's unload takes Reborn's IPC with it, so Reborn loads after.
        if (GivesRebornBack(IsLoaded("BossMod"), !_bossMod.IsSupported(), DateTime.Now - _parkedAt))
            SwitchBackOn();
    }

    // Boss Mod counts as unloaded before its cleanup empties the shared IPC names (3324).
    internal static bool GivesRebornBack(bool bossModLoaded, bool ipcGone, TimeSpan parked) =>
        parked >= TimeSpan.FromSeconds(10) || (!bossModLoaded && ipcGone && parked >= TimeSpan.FromSeconds(2));

    // Either plugin's unload empties the IPC names both use, so the one left loaded has none (2902).
    internal static bool RepairsBossMod(bool bossModLoaded, bool rebornLoaded, bool ipcGone, EReload state,
        TimeSpan sinceRepair) =>
        bossModLoaded && !rebornLoaded && ipcGone && state == EReload.None && sinceRepair >= RepairEvery;

    // Both loaded answer the same IPC, so Reborn runs alone once Questionable stops.
    internal static bool ParksBossMod(bool rebornOff, bool bossModLoaded, bool bossModParked) =>
        rebornOff && bossModLoaded && !bossModParked;

    // A temporary disable lasts until the game closes, so a reload still owes the switch back.
    private static bool SwitchedOff(Target target) => target.OffIn() == Environment.ProcessId;

    private bool IsLoaded(string internalName) =>
        _pluginInterface.InstalledPlugins.Any(x => x.InternalName == internalName && x.IsLoaded);

    private void SwitchOff(Target target)
    {
        _commandManager.ProcessCommand($"/xldisableplugintemp \"{target.InternalName}\"");
        if (target.InternalName == "BossModReborn" && _reload == EReload.None)
            _reload = EReload.Pending;
        if (!SwitchedOff(target))
        {
            _logger.LogInformation("Switched {Plugin} off while Questionable runs", target.InternalName);
            _chatGui.Print(target.Message(), CommandHandler.MessageTag, CommandHandler.TagColor);
            Remember(target, Environment.ProcessId);
        }
    }

    internal enum EReload
    {
        None,
        Pending,
        Disabled,
    }

    // Reborn's unload removes Boss Mod's IPC too, until Boss Mod reloads.
    internal static (EReload Next, string? Command) Reload(EReload state, bool rebornLoaded, bool bossModLoaded) => state switch
    {
        EReload.Pending when !rebornLoaded && bossModLoaded => (EReload.Disabled, "/xldisableplugintemp \"BossMod\""),
        EReload.Pending when !rebornLoaded => (EReload.None, null),
        EReload.Disabled when !bossModLoaded => (EReload.None, "/xlenableplugintemp \"BossMod\""),
        _ => (state, null),
    };

    private void SwitchBackOn()
    {
        foreach (Target target in _targets.Where(SwitchedOff))
        {
            if (!IsLoaded(target.InternalName) &&
                _pluginInterface.InstalledPlugins.Any(x => x.InternalName == target.InternalName))
            {
                _commandManager.ProcessCommand($"/xlenableplugintemp \"{target.InternalName}\"");
                _logger.LogInformation("Switched {Plugin} back on", target.InternalName);
            }

            Remember(target, 0);
        }
    }

    private void Remember(Target target, int processId)
    {
        target.SetOffIn(processId);
        _pluginInterface.SavePluginConfig(_configuration);
    }

    public void Dispose()
    {
        _framework.Update -= Update;
        if (_targets.Any(SwitchedOff))
            IpcInvoke.TryOnFrameworkThread(_framework, SwitchBackOn);
    }

    private sealed record Target(string InternalName, Func<bool> When, Func<string> Message, Func<int> OffIn,
        Action<int> SetOffIn);
}
