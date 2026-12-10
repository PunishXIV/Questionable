namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class ErrorZip : IDisposable
{
    private readonly QuestController _questController;
    private readonly QuickAccessComponent _quickAccess;
    private readonly BossModIpc _bossMod;

    public ErrorZip(QuestController questController, QuickAccessComponent quickAccess, BossModIpc bossMod)
    {
        _questController = questController;
        _quickAccess = quickAccess;
        _bossMod = bossMod;
        _questController.ErrorShown += OnError;
    }

    // Solo duties Boss Mod Reborn can't do aren't ours to fix.
    private void OnError(object? sender, ProblemEventArgs e)
    {
        if (!_bossMod.RebornOnSoloDuty(_questController.CurrentQuest))
            _quickAccess.Export(auto: true, e);
    }

    public void Dispose() => _questController.ErrorShown -= OnError;
}
