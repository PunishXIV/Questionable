namespace Questionable.Utils;

internal static partial class LocalizeShortcut
{
    private static bool _debug;
    private static IDataManager _dataManager = null!;
    private static IClientState _clientState = null!;
    internal static Action<string>? Recorder;

    internal static void Initialize(Configuration configuration, IDataManager dataManager, IClientState clientState)
    {
        _debug = configuration.Advanced.Debug && configuration.Advanced.DebugLocalisation;
        _dataManager = dataManager;
        _clientState = clientState;
    }
}
