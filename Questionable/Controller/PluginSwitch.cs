namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class PluginSwitch : IDisposable
{
    private static readonly TimeSpan GiveBackAfter = TimeSpan.FromSeconds(30);

    private readonly QuestController _questController;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IChatGui _chatGui;
    private readonly ILogger<PluginSwitch> _logger;
    private readonly Target[] _targets;
    private DateTime _idleSince = DateTime.MinValue;
    private EReload _reload;
    private DateTime _parkedAt = DateTime.MinValue;

    public PluginSwitch(QuestController questController, Configuration configuration,
        IDalamudPluginInterface pluginInterface, ICommandManager commandManager, IFramework framework,
        IChatGui chatGui, ILogger<PluginSwitch> logger)
    {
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
        if (!IsLoaded("BossMod") || DateTime.Now - _parkedAt >= TimeSpan.FromSeconds(10))
            SwitchBackOn();
    }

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
        if (!SwitchedOff(target))
        {
            _logger.LogInformation("Switched {Plugin} off while Questionable runs", target.InternalName);
            _chatGui.Print(target.Message(), CommandHandler.MessageTag, CommandHandler.TagColor);
            Remember(target, Environment.ProcessId);
            if (target.InternalName == "BossModReborn")
                _reload = EReload.Pending;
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
