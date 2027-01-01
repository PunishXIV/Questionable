using Dalamud.Game.Text.SeStringHandling;
using I18N.DotNet;
namespace Questionable;

[RegisterSingleton]
internal sealed class DalamudInitializer : IDisposable
{
    private readonly Configuration _configuration;
    private readonly ConfigurationLocalization _configurationLocalization;
    private readonly ConfigWindow _configWindow;
    private readonly IFramework _framework;
    private readonly ILogger<DalamudInitializer> _logger;
    private readonly MovementController _movementController;
    private readonly OneTimeSetupWindow _oneTimeSetupWindow;
    private readonly PartyWatchDog _partyWatchDog;
    private readonly QuestLookAhead _lookAhead;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly QuestController _questController;
    private readonly QuestRegistry _questRegistry;
    private readonly QuestWindow _questWindow;
    private readonly IChatGui _chatGui;
    private readonly IToastGui _toastGui;
    private readonly WindowSystem _windowSystem;
    private bool _disposed;
    private string? _lastToast;
    private DateTime _lastToastAt;

    public DalamudInitializer(
        IDalamudPluginInterface pluginInterface,
        IFramework framework,
        QuestController questController,
        QuestRegistry questRegistry,
        MovementController movementController,
        WindowSystem windowSystem,
        OneTimeSetupWindow oneTimeSetupWindow,
        QuestWindow questWindow,
        DebugOverlay debugOverlay,
        ConfigWindow configWindow,
        QuestSelectionWindow questSelectionWindow,
        QuestValidationWindow questValidationWindow,
        JournalProgressWindow journalProgressWindow,
        PathEditorWindow pathEditorWindow,
        QuestReportsWindow questReportsWindow,
        QuestSimWindow questSimWindow,
        WhatsNewWindow whatsNewWindow,
        IChatGui chatGui,
        IToastGui toastGui,
        Configuration configuration,
        PartyWatchDog partyWatchDog,
        QuestLookAhead lookAhead,
        ILogger<DalamudInitializer> logger)
    {
        _pluginInterface = pluginInterface;
        _framework = framework;
        _questController = questController;
        _questRegistry = questRegistry;
        _movementController = movementController;
        _windowSystem = windowSystem;
        _oneTimeSetupWindow = oneTimeSetupWindow;
        _questWindow = questWindow;
        _configWindow = configWindow;
        _chatGui = chatGui;
        _toastGui = toastGui;
        _configuration = configuration;
        _partyWatchDog = partyWatchDog;
        _lookAhead = lookAhead;
        _logger = logger;
        _configurationLocalization = new(configuration, SetupI18N);

        _windowSystem.AddWindow(oneTimeSetupWindow);
        _windowSystem.AddWindow(questWindow);
        _windowSystem.AddWindow(configWindow);
        _windowSystem.AddWindow(debugOverlay);
        _windowSystem.AddWindow(questSelectionWindow);
        _windowSystem.AddWindow(questValidationWindow);
        _windowSystem.AddWindow(journalProgressWindow);
        _windowSystem.AddWindow(pathEditorWindow);
        _windowSystem.AddWindow(questReportsWindow);
        _windowSystem.AddWindow(questSimWindow);
        _windowSystem.AddWindow(whatsNewWindow);

        _pluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        _pluginInterface.UiBuilder.OpenMainUi += ToggleQuestWindow;
        _pluginInterface.UiBuilder.OpenConfigUi += _configWindow.Toggle;
        _framework.Update += FrameworkUpdate;
        _toastGui.ErrorToast += OnErrorToast;
        if (_configuration.Advanced.StartMinimized)
            _questWindow.IsMinimized = true;

        if (_configuration.Advanced.ShowWindowOnStart)
            ToggleQuestWindow();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _configurationLocalization.Dispose();

        _toastGui.ErrorToast -= OnErrorToast;
        _framework.Update -= FrameworkUpdate;
        _pluginInterface.UiBuilder.OpenConfigUi -= _configWindow.Toggle;
        _pluginInterface.UiBuilder.OpenMainUi -= ToggleQuestWindow;
        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;

        _windowSystem.RemoveAllWindows();
    }

    private void FrameworkUpdate(IFramework framework)
    {
        _questRegistry.Update();
        _partyWatchDog.Update();
        _questController.Update();

        try
        {
            _movementController.Update();
        }
        catch (MovementController.PathfindingException e)
        {
            _questController.RecordNavigationFailure(e);
            if (_questController.SurvivesFailedWalk(e.Reason))
            {
                _logger.LogWarning(e, "Navigation failed ({Reason}), carrying on with quest {Quest}",
                    e.Reason, _questController.CurrentQuest?.ToString());
                return;
            }

            _logger.LogError(e, "Navigation failed ({Reason}), quest {Quest}, NeverFly:{NeverFly}",
                e.Reason, _questController.CurrentQuest?.ToString(), _configuration.Advanced.NeverFly);
            string text = GetPathfindingError(e.Reason);
            if (IsPlayerCaused(e.Reason))
                _chatGui.Print(text, CommandHandler.MessageTag, CommandHandler.TagColor);
            else
                _chatGui.PrintError(text, CommandHandler.MessageTag, CommandHandler.TagColor);
            _questController.Stop(_L("Pathfinding failed"));
        }

        if (_lookAhead.IsActive)
            _lookAhead.Update();
    }

    internal static bool IsPlayerCaused(MovementController.PathfindingFailureReason reason) =>
        reason is MovementController.PathfindingFailureReason.MovementBlocked;

    internal static string GetPathfindingError(MovementController.PathfindingFailureReason reason) => reason switch
    {
        MovementController.PathfindingFailureReason.MovementBlocked =>
            _L("Navigation stopped because another plugin is moving your character. Wait for it to finish before resuming QST."),
        MovementController.PathfindingFailureReason.Unavailable =>
            _L("Navigation stopped because MappingTheRealm is not available. Install or enable it on the Plugins page in settings, then resume QST."),
        MovementController.PathfindingFailureReason.Cancelled =>
            _L("Navigation stopped because MappingTheRealm cancelled the route. Resume QST when you're ready."),
        _ => _L("MappingTheRealm couldn't finish the route. Use Stuck? to copy troubleshooting information if this keeps happening."),
    };

    private void OnErrorToast(ref SeString message, ref bool isHandled)
    {
        DateTime now = DateTime.Now;
        if (!Repeats(message.TextValue, _lastToast, now - _lastToastAt))
            _logger.LogDebug("Error toast: {Message}", message.TextValue);
        _lastToast = message.TextValue;
        _lastToastAt = now;
    }

    // Rotation plugins can raise the same toast many times a second.
    internal static bool Repeats(string text, string? last, TimeSpan quiet) => string.Equals(text, last, StringComparison.Ordinal) && quiet < TimeSpan.FromSeconds(5);

    private void ToggleQuestWindow()
    {
        if (_configuration.IsPluginSetupComplete())
        {
            _questWindow.ToggleOrUncollapse();
        }
        else
        {
            _oneTimeSetupWindow.IsOpenAndUncollapsed = true;
        }
    }

    internal static void SetupI18N(CultureInfo culture) => GlobalLocalizer.Localizer.Load(culture);
    internal static void SetupI18N(string language)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        GlobalLocalizer.Localizer.LoadXML(
            Path.Combine(Svc.PluginInterface.AssemblyLocation.Directory?.FullName ??
                new FileInfo(typeof(DalamudInitializer).Assembly.Location).DirectoryName ?? "", "Resources", "I18N.xml"),
            CultureInfo.CurrentUICulture);
    }
}
