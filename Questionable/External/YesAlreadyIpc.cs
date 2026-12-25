namespace Questionable.External;

[RegisterSingleton]
internal sealed class YesAlreadyIpc : Ipc, IDisposable
{
    private const string StopRequestsTag = "YesAlready.StopRequests";

    public override string InternalName => "YesAlready";
    public override bool IsReady() => IsLoaded();
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly HashSet<string> _stopRequests;
    private readonly IClientState _clientState;

    private readonly IFramework _framework;
    private readonly ILogger<YesAlreadyIpc> _logger;
    private readonly QuestController _questController;
    private readonly TerritoryData _territoryData;

    public YesAlreadyIpc(IDalamudPluginInterface pluginInterface,
        IFramework framework,
        QuestController questController,
        TerritoryData territoryData,
        IClientState clientState,
        ILogger<YesAlreadyIpc> logger)
    {
        _pluginInterface = pluginInterface;
        _framework = framework;
        _questController = questController;
        _territoryData = territoryData;
        _clientState = clientState;
        _logger = logger;
        _stopRequests = pluginInterface.GetOrCreateData<HashSet<string>>(StopRequestsTag, () => []);

        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        IpcInvoke.TryOnFrameworkThread(_framework,
            () => SetPaused(_stopRequests, _pluginInterface.InternalName, false), _logger);
        _pluginInterface.RelinquishData(StopRequestsTag);
    }

    private void OnUpdate(IFramework framework)
    {
        bool hasActiveQuest = (_questController.IsRunning ||
                               _questController.AutomationType != QuestController.EAutomationType.Manual) &&
                              !_territoryData.IsDutyInstance(_clientState.TerritoryType);
        if (SetPaused(_stopRequests, _pluginInterface.InternalName, hasActiveQuest))
            _logger.LogDebug("YesAlready {State}", hasActiveQuest ? "paused" : "resumed");
    }

    // Asked every frame: YesAlready empties the set when it loads.
    internal static bool SetPaused(HashSet<string> requests, string name, bool paused) =>
        paused ? requests.Add(name) : requests.Remove(name);
}
