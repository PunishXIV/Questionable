using PunishLib;
using Questionable.AutoGen;
using WrathCombo.API;

namespace Questionable;

public sealed class QuestionablePlugin(
    IDalamudPluginInterface pluginInterface,
    IClientState clientState,
    IDutyState dutyState,
    ITargetManager targetManager,
    IFramework framework,
    IGameGui gameGui,
    IDataManager dataManager,
    ISigScanner sigScanner,
    IObjectTable objectTable,
    IPluginLog pluginLog,
    ICondition condition,
    IChatGui chatGui,
    ICommandManager commandManager,
    IAddonLifecycle addonLifecycle,
    IKeyState keyState,
    IContextMenu contextMenu,
    IToastGui toastGui,
    IGameInteropProvider gameInteropProvider,
    ITextureProvider textureProvider) : IAsyncDalamudPlugin
{
    private readonly PluginLifetime _lifetime = new();
    private readonly CancellationTokenSource _buildCancel = new();
#pragma warning disable CA2213 // These captured references are owned and disposed by PluginLifetime's DI container.
    private DalamudInitializer? _initializer;
    private QuestController? _questController;
    private PathDataUpdater? _pathDataUpdater;
#pragma warning restore CA2213
    private Configuration? _runtimeConfiguration;
    private bool _ecommonsInitialized;
    private readonly Stopwatch _loadClock = new();
    private readonly List<string> _loadStages = [];

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pluginInterface);
        ArgumentNullException.ThrowIfNull(chatGui);
        _ = BuildInBackground();
        return Task.CompletedTask;
    }

    private async Task BuildInBackground()
    {
        try
        {
            // Off the thread-pool thread LoadAsync runs on; Dalamud warns against blocking there.
            await _lifetime.InitializeAsync(
                () => Task.Run(BuildAndInitialize, _buildCancel.Token), StopEventSourcesAsync, ReleaseGlobals,
                e => pluginLog.Error(e, "Unable to finish plugin cleanup"), _buildCancel.Token).ConfigureAwait(false);
        }
        catch (Exception) when (_buildCancel.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            pluginLog.Error(e, "Unable to load plugin");
            try
            {
                chatGui.PrintError(_L("Unable to load plugin, check /xllog for details"), _L("Questionable"));
            }
            catch
            {
                // Reporting a load failure must not hide it from the log above.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _buildCancel.CancelAsync().ConfigureAwait(false);
        await _lifetime.DisposeAsync().ConfigureAwait(false);
        _buildCancel.Dispose();
    }

    private async ValueTask StopEventSourcesAsync()
    {
        var initializer = Interlocked.Exchange(ref _initializer, null);
        var questController = Interlocked.Exchange(ref _questController, null);
        try
        {
            // Stop background mutations before the container starts disposing their dependencies.
#pragma warning disable CA1849 // Cancel now; the DI container awaits updater disposal after event sources are stopped.
            Interlocked.Exchange(ref _pathDataUpdater, null)?.Dispose();
#pragma warning restore CA1849
        }
        finally
        {
            if (!framework.IsFrameworkUnloading && (initializer != null || questController != null))
            {
                try
                {
                    await framework.RunOnFrameworkThread(() =>
                    {
                        try
                        {
                            initializer?.Dispose();
                        }
                        finally
                        {
                            questController?.Shutdown();
                        }
                    }).ConfigureAwait(false);
                }
                catch
                {
                    // Dispatch can fail during framework shutdown; still detach the event sources.
                    initializer?.Dispose();
#pragma warning disable CA2219 // PluginLifetime logs this failure and still runs container/global cleanup.
                    throw;
#pragma warning restore CA2219
                }
            }
            else
                initializer?.Dispose();
        }
    }

    private void ReleaseGlobals()
    {
        try
        {
            if (Interlocked.Exchange(ref _runtimeConfiguration, null) is { } configuration)
                Configuration.ClearRuntime(configuration);
        }
        finally
        {
            if (_ecommonsInitialized)
            {
                _ecommonsInitialized = false;
                ECommonsMain.Dispose();
            }
        }
    }

    private void BuildAndInitialize()
    {
        long loadStart = Stopwatch.GetTimestamp();
        _loadClock.Restart();
        ECommonsMain.Init(pluginInterface, this, Module.DalamudReflector);
        _ecommonsInitialized = true;
        WrathIPCWrapper.Init(pluginInterface);
        PunishLibMain.Init(pluginInterface, "Questionable", new AboutPlugin()
        {
            Developer = "alydev and Kagekazu",
        });
        LoadStage("ECommons");

        HashSet<string> namespaces = typeof(QuestionablePlugin).Assembly.GetTypes()
            .Select(x => x.Namespace).OfType<string>().ToHashSet();
        ServiceCollection serviceCollection = [];
        serviceCollection.AddLogging(builder => builder.SetMinimumLevel(LogLevel.Trace)
            .ClearProviders()
            .AddDalamudLogger(pluginLog, t => LogCategory(t, namespaces)));
        serviceCollection.AddSingleton(_ => new RecentLog(t => LogCategory(t, namespaces)));
        serviceCollection.AddSingleton<ILoggerProvider>(x => x.GetRequiredService<RecentLog>());

        // Dalamud services supplied to the plugin constructor - Injectio can't discover these.
        serviceCollection.AddSingleton<IAsyncDalamudPlugin>(this);
        serviceCollection.AddSingleton(pluginInterface);
        serviceCollection.AddSingleton(clientState);
        serviceCollection.AddSingleton(dutyState);
        serviceCollection.AddSingleton(targetManager);
        serviceCollection.AddSingleton(framework);
        serviceCollection.AddSingleton(gameGui);
        serviceCollection.AddSingleton(dataManager);
        serviceCollection.AddSingleton(sigScanner);
        serviceCollection.AddSingleton(objectTable);
        serviceCollection.AddSingleton(pluginLog);
        serviceCollection.AddSingleton(condition);
        serviceCollection.AddSingleton(chatGui);
        serviceCollection.AddSingleton(commandManager);
        serviceCollection.AddSingleton(addonLifecycle);
        serviceCollection.AddSingleton(keyState);
        serviceCollection.AddSingleton(contextMenu);
        serviceCollection.AddSingleton(toastGui);
        serviceCollection.AddSingleton(gameInteropProvider);
        serviceCollection.AddSingleton(textureProvider);
        serviceCollection.AddSingleton(new WindowSystem(nameof(Questionable)));

        var savedConfig = (Configuration?)pluginInterface.GetPluginConfig();
        if (savedConfig != null && savedConfig.Version != Configuration.PluginConfigVersion)
        {
            pluginInterface.ConfigFile.CopyTo(Path.ChangeExtension(pluginInterface.ConfigFile.FullName, ".json.bak"), overwrite: true);
            savedConfig.Version = Configuration.PluginConfigVersion;
        }

        var configuration = savedConfig ?? new Configuration();
       
        if (savedConfig == null)
            configuration.WhatsNewVersion = WhatsNew.Current;

        if (!configuration.AutoRedeemOffResetApplied)
        {
            configuration.ResetAutoRedeem();
            configuration.AutoRedeemOffResetApplied = true;
            pluginInterface.SavePluginConfig(configuration);
        }

        if (!configuration.StepRefreshResetApplied)
        {
            configuration.ResetAutoStepRefresh();
            configuration.StepRefreshResetApplied = true;
            pluginInterface.SavePluginConfig(configuration);
        }

        if (!configuration.ProblemStopApplied)
        {
            configuration.KeepProblemStop();
            configuration.ProblemStopApplied = true;
            pluginInterface.SavePluginConfig(configuration);
        }

        if (!configuration.ClaimMailOnApplied)
        {
            configuration.TurnOnClaimMail();
            configuration.ClaimMailOnApplied = true;
            pluginInterface.SavePluginConfig(configuration);
        }

        serviceCollection.AddSingleton(configuration);
        _runtimeConfiguration = configuration;
        Configuration.InitializeRuntime(configuration);
        LocalizeShortcut.Initialize(configuration, dataManager, clientState);

        serviceCollection.AddQuestionable();

        serviceCollection.AddSingleton(sp =>
            new QuestGameData(sp.GetRequiredService<IDataManager>().GameData));

        // Same instance: JsonSchemaValidator is also the IQuestValidator singleton.
        serviceCollection.AddSingleton<IQuestValidator>(sp => sp.GetRequiredService<JsonSchemaValidator>());

        // Breaks the QuestController <-> MovementController constructor cycle.
        serviceCollection.AddSingleton(sp => new Lazy<QuestController>(sp.GetRequiredService<QuestController>));
        // Same for MovementController <-> operation providers (combat cleanup needs CombatController, which moves).
        serviceCollection.AddSingleton(sp =>
            new Lazy<OperationCoordinator>(sp.GetRequiredService<OperationCoordinator>));

        var serviceProvider = serviceCollection.BuildServiceProvider();
        _lifetime.SetServices(serviceProvider);
        LoadStage("settings and container");
        Initialize(serviceProvider);
        LoadStage("everything else");
        pluginLog.Information("Loaded in {Total} ms: {Stages}",
            (long)Stopwatch.GetElapsedTime(loadStart).TotalMilliseconds, string.Join(", ", _loadStages));
        _loadStages.Clear();
    }

    private void LoadStage(string name)
    {
        _loadStages.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {_loadClock.ElapsedMilliseconds} ms"));
        _loadClock.Restart();
    }


    private void Initialize(IServiceProvider serviceProvider)
    {
        serviceProvider.GetRequiredService<QuestData>();
        LoadStage("quest data");
        serviceProvider.GetRequiredService<TerritoryData>();
        LoadStage("territory data");
        serviceProvider.GetRequiredService<JsonSchemaValidator>();
        LoadStage("schemas");
        serviceProvider.GetRequiredService<QuestValidator>();
        LoadStage("validators");
        // Resolve before the registry loads: it discards a bundle left by an older plugin version.
        _pathDataUpdater = serviceProvider.GetRequiredService<PathDataUpdater>();
        LoadStage("path updater");
        serviceProvider.GetRequiredService<QuestRegistry>().Reload(projectInBackground: true);
        LoadStage("quest paths");
        serviceProvider.GetRequiredService<QuestBattleConfigComponent>().Reload();
        serviceProvider.GetRequiredService<ProfileController>();
        _questController = serviceProvider.GetRequiredService<QuestController>();
        serviceProvider.GetRequiredService<CharacterRun>();
        serviceProvider.GetRequiredService<RetainerPass>();
        serviceProvider.GetRequiredService<PluginSwitch>();
        serviceProvider.GetRequiredService<ErrorZip>();
        serviceProvider.GetRequiredService<BossModPresetCleanup>();
        // MovementController.Dispose reads this; resolve it now so unloading never reaches into a disposed container.
        _ = serviceProvider.GetRequiredService<Lazy<OperationCoordinator>>().Value;
        serviceProvider.GetRequiredService<CommandHandler>();
        serviceProvider.GetRequiredService<ContextMenuController>();
        serviceProvider.GetRequiredService<CraftworksSupplyController>();
        serviceProvider.GetRequiredService<CreditsController>();
        serviceProvider.GetRequiredService<HelpUiController>();
        serviceProvider.GetRequiredService<PointMenuHandler>();
        serviceProvider.GetRequiredService<HousingSelectBlockHandler>();
        serviceProvider.GetRequiredService<RewardPickHandler>();
        serviceProvider.GetRequiredService<YesNoChoiceHandler>();
        serviceProvider.GetRequiredService<DialogueChoiceHandler>();
        serviceProvider.GetRequiredService<ChocoboNamingController>();
        serviceProvider.GetRequiredService<QuestionableIpc>();
        _initializer = serviceProvider.GetRequiredService<DalamudInitializer>();
        serviceProvider.GetRequiredService<TextAdvanceIpc>();
        serviceProvider.GetRequiredService<YesAlreadyIpc>();

        _pathDataUpdater.CheckForUpdates();
    }

    // Categories use dots for nested types too, so cut only the namespace: Craft.Executor, not Executor.
    private static string LogCategory(string category, HashSet<string> namespaces)
    {
        for (int i = category.LastIndexOf('.'); i > 0; i = category.LastIndexOf('.', i - 1))
        {
            if (namespaces.Contains(category[..i]))
                return category[(i + 1)..];
        }

        return category[(category.LastIndexOf('.') + 1)..];
    }
}
