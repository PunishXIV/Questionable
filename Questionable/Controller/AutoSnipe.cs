using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Common.Lua;
using Snipe = Lumina.Excel.Sheets.Snipe;
namespace Questionable.Controller;

// From CBT's "Sniper no sniping" by croizat, pattern from xan.
[RegisterSingleton]
internal sealed unsafe class AutoSnipe : IDisposable
{
    // Cut off at the first call it matches a second function.
    private const string StartSignature =
        "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 48 83 EC 50 48 8B F9 48 8D 4C 24 ?? E8 ?? ?? ?? ?? 48 8B 4C 24 ?? BA 02 00 00 00";

    private const int Cleared = 1;
    private const int TimeUp = 3;

    private delegate int StartDelegate(EventSceneModuleImplBase* scene, lua_State* state);

    private readonly Lazy<QuestController> _questController;
    private readonly Configuration _configuration;
    private readonly ExcelSheet<Snipe> _snipes;
    private readonly IFramework _framework;
    private readonly ILogger<AutoSnipe> _logger;
    private readonly Hook<StartDelegate>? _startHook;

    public AutoSnipe(IGameInteropProvider gameInteropProvider, Lazy<QuestController> questController,
        Configuration configuration, IDataManager dataManager, IFramework framework, ILogger<AutoSnipe> logger)
    {
        _questController = questController;
        _configuration = configuration;
        _snipes = dataManager.GetExcelSheet<Snipe>();
        _framework = framework;
        _logger = logger;
        try
        {
            _startHook = gameInteropProvider.HookFromSignature<StartDelegate>(StartSignature, OnStart);
            _startHook.Enable();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Can't skip sniping in this game version, the player has to do it");
        }
    }

    public bool IsReady => _configuration.General.SkipSniping && _startHook is { IsEnabled: true };

    public void Dispose()
    {
        IpcInvoke.TryOnFrameworkThread(_framework, () =>
        {
            _startHook?.Dispose();
        }, _logger);
    }

    private int OnStart(EventSceneModuleImplBase* scene, lua_State* state)
    {
        try
        {
            QuestController controller = _questController.Value;
            if (IsReady && (controller.IsRunning || controller.AutomationType != QuestController.EAutomationType.Manual))
            {
                uint row = (uint)state->lua_tonumber(2);
                int result = _snipes.GetRowOrDefault(row) is { Unknown21: > 0 } ? TimeUp : Cleared;
                _logger.LogInformation("Skipping sniping task {Row} with result {Result}", row, result);
                state->lua_pushnumber(result);
                return 1;
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Could not skip a sniping task");
        }

        return _startHook!.Original(scene, state);
    }
}
