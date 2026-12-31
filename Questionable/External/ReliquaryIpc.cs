namespace Questionable.External;

[RegisterSingleton]
internal sealed class ReliquaryIpc : Ipc, IDisposable
{
    private readonly ILogger<ReliquaryIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("CanContinueQuest")] private readonly Func<uint, uint[], bool> _canContinue = null!;
    [EzIPC("ContinueQuest")] private readonly Func<uint, uint[], bool> _continue = null!;

    public ReliquaryIpc(ILogger<ReliquaryIpc> logger)
    {
        _logger = logger;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "RelicTracker";
    public override bool IsReady() => IsLoaded();

    // Also false while Reliquary is already working.
    public bool CanContinue(QuestId questId, uint[] missing) =>
        IpcInvoke.SafeFunc(() => _canContinue(questId.Value, missing), fallback: false, _logger, string.Create(CultureInfo.InvariantCulture, $"Unable to ask Reliquary about {questId}"));

    public bool Continue(QuestId questId, uint[] missing) =>
        IpcInvoke.SafeFunc(() => _continue(questId.Value, missing), fallback: false, _logger, string.Create(CultureInfo.InvariantCulture, $"Unable to hand {questId} to Reliquary"));

    public void Dispose() => DisposeAll(_disposalTokens);
}
