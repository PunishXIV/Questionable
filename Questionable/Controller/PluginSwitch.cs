namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class PluginSwitch : IDisposable
{
    private const string WigglyQuest = "WigglyQuest";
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
    private bool SwitchedOff => _configuration.WigglyQuestOffIn == Environment.ProcessId;

    private void Update(IFramework framework)
    {
        if (!EzThrottler.Throttle("PluginSwitch", 500))
            return;

        if (_reloading && !IsLoaded("BossMod"))
        {
            _commandManager.ProcessCommand("/xlenableplugintemp \"BossMod\"");
            _reloading = false;
        }

        bool running = _questController.IsRunning ||
                       _questController.AutomationType != QuestController.EAutomationType.Manual;
        if (running)
        {
            _idleSince = DateTime.MinValue;
            if (BossModIpc.IsRebornLoaded)
            {
                if (EzThrottler.Throttle("RebornStop", 5000))
                {
                    _logger.LogWarning("Boss Mod Reborn is loaded, stopping");
                    _chatGui.PrintError(BossModIpc.RebornLoaded.Shown, CommandHandler.MessageTag, CommandHandler.TagColor);
                }

                _questController.StopAll("Boss Mod Reborn is loaded", requested: true);
                return;
            }

            if (IsLoaded(WigglyQuest))
                SwitchOff();

            if (RepairsBossMod(IsLoaded("BossMod"), !_bossMod.IsSupported(), _reloading, DateTime.Now - _repairedAt))
            {
                _logger.LogWarning("Boss Mod is loaded but its IPC is gone, reloading it");
                _commandManager.ProcessCommand("/xldisableplugintemp \"BossMod\"");
                _reloading = true;
                _repairedAt = DateTime.Now;
            }

            return;
        }

        if (!SwitchedOff)
            return;

        if (_idleSince == DateTime.MinValue)
            _idleSince = DateTime.Now;
        if (DateTime.Now - _idleSince >= GiveBackAfter)
            SwitchBackOn();
    }

    // A Boss Mod fork's unload empties the IPC names both use, so Boss Mod has none (2902).
    internal static bool RepairsBossMod(bool bossModLoaded, bool ipcGone, bool reloading, TimeSpan sinceRepair) =>
        bossModLoaded && ipcGone && !reloading && sinceRepair >= RepairEvery;

    private bool IsLoaded(string internalName) =>
        _pluginInterface.InstalledPlugins.Any(x => string.Equals(x.InternalName, internalName, StringComparison.Ordinal) && x.IsLoaded);

    private void SwitchOff()
    {
        _commandManager.ProcessCommand($"/xldisableplugintemp \"{WigglyQuest}\"");
        if (!SwitchedOff)
        {
            _logger.LogInformation("Switched {Plugin} off while Questionable runs", WigglyQuest);
            _chatGui.Print(_L("WigglyQuest is switched off while Questionable runs; it comes back on when Questionable stops."),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            Remember(Environment.ProcessId);
        }
    }

    private void SwitchBackOn()
    {
        if (!IsLoaded(WigglyQuest) && _pluginInterface.InstalledPlugins.Any(x => string.Equals(x.InternalName, WigglyQuest, StringComparison.Ordinal)))
        {
            _commandManager.ProcessCommand($"/xlenableplugintemp \"{WigglyQuest}\"");
            _logger.LogInformation("Switched {Plugin} back on", WigglyQuest);
        }

        Remember(0);
    }

    private void Remember(int processId)
    {
        _configuration.WigglyQuestOffIn = processId;
        _pluginInterface.SavePluginConfig(_configuration);
    }

    public void Dispose()
    {
        _framework.Update -= Update;
        if (SwitchedOff)
            IpcInvoke.TryOnFrameworkThread(_framework, SwitchBackOn);
    }
}
