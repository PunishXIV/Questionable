using ECommons.Automation;
using ECommons.Interop;
using FFXIVClientStructs.FFXIV.Component.GUI;
namespace Questionable.Controller.GameUi;

// From Pandora's Box "Auto Active Time Maneuver".
[RegisterSingleton]
internal sealed class ActiveTimeManeuver : IDisposable
{
    private const string DirectChat = "DirectChat";

    private readonly QuestController _questController;
    private readonly Configuration _configuration;
    private readonly IGameGui _gameGui;
    private readonly IFramework _framework;
    private readonly ILogger<ActiveTimeManeuver> _logger;
    private bool _directChatOff;

    public ActiveTimeManeuver(QuestController questController, Configuration configuration, IGameGui gameGui,
        IFramework framework, ILogger<ActiveTimeManeuver> logger)
    {
        _questController = questController;
        _configuration = configuration;
        _gameGui = gameGui;
        _framework = framework;
        _logger = logger;
        _framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        _framework.Update -= OnUpdate;
        IpcInvoke.TryOnFrameworkThread(_framework, RestoreDirectChat, _logger);
    }

    private void OnUpdate(IFramework framework)
    {
        bool running = _questController.IsRunning ||
                       _questController.AutomationType != QuestController.EAutomationType.Manual;
        if (!running || !_configuration.General.ClearTimeManeuvers || !IsOnScreen())
        {
            RestoreDirectChat();
            return;
        }

        // With direct chat on, the key presses end up in chat.
        if (Svc.GameConfig.UiControl.GetBool(DirectChat))
        {
            Svc.GameConfig.UiControl.Set(DirectChat, false);
            _directChatOff = true;
        }

        if (!EzThrottler.Throttle(nameof(ActiveTimeManeuver), 30))
            return;

        if (IsChatFocused())
            WindowsKeypress.SendKeypress(LimitedKeys.Escape);
        WindowsKeypress.SendKeypress(LimitedKeys.A);
    }

    private bool IsOnScreen() =>
        _gameGui.GetAddonByName("QTE") is { IsNull: false, IsVisible: true } ||
        _gameGui.GetAddonByName("QTE", 2) is { IsNull: false, IsVisible: true };

    private void RestoreDirectChat()
    {
        if (!_directChatOff)
            return;

        Svc.GameConfig.UiControl.Set(DirectChat, true);
        _directChatOff = false;
    }

    private static unsafe bool IsChatFocused()
    {
        foreach (var unit in AtkStage.Instance()->RaptureAtkUnitManager->FocusedUnitsList.Entries)
        {
            if (unit.Value != null && string.Equals(unit.Value->NameString, "ChatLog", StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
