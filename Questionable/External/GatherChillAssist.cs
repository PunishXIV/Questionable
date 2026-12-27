namespace Questionable.External;

[RegisterSingleton]
internal sealed class GatherChillAssist : Ipc, IDisposable
{
    public override string InternalName => "GatherChill";
    public override bool IsReady() => IsLoaded();
    private readonly IClientState _clientState;
    private readonly EzIPCDisposalToken[] _disposalTokens;
    private readonly IFramework _framework;
    private readonly Pause _pause;
    [EzIPC("PausePassiveAssist")] private readonly Action<string> _pauseAssist = null!;
    private readonly QuestController _questController;
    [EzIPC("ResumePassiveAssist")] private readonly Action<string> _resumeAssist = null!;
    private readonly TerritoryData _territoryData;

    public GatherChillAssist(IFramework framework,
        QuestController questController,
        TerritoryData territoryData,
        IClientState clientState)
    {
        _framework = framework;
        _questController = questController;
        _territoryData = territoryData;
        _clientState = clientState;
        _pause = new Pause(() => Call(_pauseAssist), () => Call(_resumeAssist));
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        IpcInvoke.TryOnFrameworkThread(_framework, () => _pause.Update(false));
        DisposeAll(_disposalTokens);
    }

    private void OnUpdate(IFramework framework)
    {
        bool hasActiveQuest = (_questController.IsRunning ||
                               _questController.AutomationType != QuestController.EAutomationType.Manual) &&
                              !_territoryData.IsDutyInstance(_clientState.TerritoryType);
        _pause.Update(hasActiveQuest);
    }

    private void Call(Action<string> endpoint)
    {
        if (IsLoaded())
            IpcInvoke.SafeAction(() => endpoint(GatherChillIpc.CallerName));
    }

    // Its Auto Interact reopens the node we just gathered from, and Artisan can't craft at an open node (168).
    internal sealed class Pause(Action pause, Action resume, TimeProvider? timeProvider = null)
    {
        // Gather & Chill forgets the pause when it reloads.
        internal static readonly TimeSpan RepeatInterval = TimeSpan.FromSeconds(1);

        private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
        private long? _pausedAt;

        public void Update(bool hasActiveQuest)
        {
            if (!hasActiveQuest)
            {
                if (_pausedAt == null)
                    return;

                _pausedAt = null;
                resume();
                return;
            }

            if (_pausedAt is { } pausedAt && _clock.GetElapsedTime(pausedAt) < RepeatInterval)
                return;

            _pausedAt = _clock.GetTimestamp();
            pause();
        }
    }
}
