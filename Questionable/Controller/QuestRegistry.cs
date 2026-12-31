using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dalamud.Plugin.Ipc;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static Questionable.Domain.QuestInfo;
using static Questionable.Utils.CacheUtils;
using Sheets = Lumina.Excel.Sheets;
namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class QuestRegistry : IDisposable
{
    private readonly IChatGui _chatGui;
    private readonly IFramework _framework;
    private Dictionary<uint, (ElementId QuestId, QuestStep Step)> _cfcSteps = [];
    private readonly JsonSchemaValidator _jsonSchemaValidator;
    private readonly ILogger<QuestRegistry> _logger;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly QuestData _questData;
    private Dictionary<ElementId, Quest> _quests = [];
    private readonly QuestValidator _questValidator;
    private readonly Configuration _configuration;

    private readonly ICallGateProvider<object> _reloadDataIpc;
    private readonly StageTargets _stageTargets;
    private readonly AetherCurrentData _aetherCurrents;
    private readonly TerritoryData _territoryData;
    private CancellationTokenSource? _load;
    private Action? _afterLoad;
    private QuestSet _tested = new([], []);
    private QuestSet _withUntested = new([], []);
    private bool _showsUntested;

    public QuestRegistry(
        IDalamudPluginInterface pluginInterface,
        QuestData questData,
        QuestValidator questValidator,
        JsonSchemaValidator jsonSchemaValidator,
        ILogger<QuestRegistry> logger,
        TerritoryData territoryData,
        Configuration configuration,
        IFramework framework,
        IChatGui chatGui,
        StageTargets stageTargets,
        AetherCurrentData aetherCurrents)
    {
        _aetherCurrents = aetherCurrents;
        _stageTargets = stageTargets;
        _framework = framework;
        _pluginInterface = pluginInterface;
        _questData = questData;
        _questValidator = questValidator;
        _jsonSchemaValidator = jsonSchemaValidator;
        _logger = logger;
        _territoryData = territoryData;
        _chatGui = chatGui;
        _configuration = configuration;
        _reloadDataIpc = _pluginInterface.GetIpcProvider<object>("Questionable.ReloadData");
    }

    // Read live: before login the game still reports A Realm Reborn.
    public unsafe EExpansionVersion CharacterExpansion => (EExpansionVersion)PlayerState.Instance()->MaxExpansion;

    public IEnumerable<Quest> AllQuests => _quests.Values;
    private CachedValue<int> _count = new(ttlSeconds: 1);
    public int Count => _count.Get(() => _quests.Count(x => !x.Value.Root.Disabled));
    public bool ValidationRunning => _questValidator.Running;
    public int ValidationIssueCount => _questValidator.IssueCount;
    public int ValidationErrorCount => _questValidator.ErrorCount;

    // By festival, in UTC.
    public IReadOnlyDictionary<ushort, DateTime> EventEnds { get; private set; } = new Dictionary<ushort, DateTime>();

    public event EventHandler? Reloaded;

    public void Reload(Action? then = null)
    {
        _load?.Cancel();
        _afterLoad += then;
        Loading = LoadAsync(_load = new CancellationTokenSource());
    }

    // Reading takes seconds and would freeze the game; only the swap has to be on its thread.
    private async Task LoadAsync(CancellationTokenSource load)
    {
        CancellationToken token = load.Token;
        try
        {
            Loaded loaded = await Task.Run(() => Read(token), token).ConfigureAwait(false);
            await _framework.RunOnFrameworkThread(() => Swap(loaded, load)).ConfigureAwait(false);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Interlocked.CompareExchange(ref _load, null, load);
            _logger.LogError(e, "Failed to load quests");
        }
    }

    public void Dispose()
    {
        _load?.Cancel();
        _load?.Dispose();
        _load = null;
    }

    private Loaded Read(CancellationToken token)
    {
        Loaded loaded = ReadProject(token) ?? ReadBundle(token) ?? new();
        bool empty = loaded.Quests.Count == 0;
        if (empty)
            _logger.LogWarning("Bundled quests were not loaded, we have no quests!");
        AddUserDirectory(loaded, token);
        AddCurrentZones(loaded.Quests);
        loaded.Tested = new(loaded.Quests, FindCfcSteps(loaded.Quests));
        loaded.WithUntested = empty ? loaded.Tested : AddUntested(loaded.Quests, token);
        return loaded;
    }

    private void Swap(Loaded loaded, CancellationTokenSource load)
    {
        if (_load != load || load.IsCancellationRequested)
            return;

        _load = null;
        load.Dispose();
        _questValidator.Reset();
        _tested = loaded.Tested;
        _withUntested = loaded.WithUntested;
        EventEnds = loaded.EventEnds;
        ShowQuests();
        foreach (ParsedQuest quest in loaded.Written)
            _jsonSchemaValidator.Enqueue(quest.QuestId, quest.Node);
        ValidateQuests();
        Reloaded?.Invoke(this, EventArgs.Empty);
        try
        {
            _reloadDataIpc.SendMessage();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Error during Reload.SendMessage IPC");
        }

        _logger.LogInformation("Loaded {Count} quests in total", _quests.Count);
        Action? then = _afterLoad;
        _afterLoad = null;
        then?.Invoke();
    }

    // Written paths and the checked list always win.
    private QuestSet AddUntested(Dictionary<ElementId, Quest> tested, CancellationToken token)
    {
        Dictionary<ElementId, Quest> quests = new(tested);
        foreach (IQuestInfo info in _questData.GetAll())
        {
            token.ThrowIfCancellationRequested();
            if (info.QuestId is not QuestId { Value: var id } || tested.ContainsKey(info.QuestId) ||
                QuestFunctions.IsQuestRemoved(info.QuestId) || _stageTargets.NeedsPath(id))
                continue;

            QuestRoot root = ImplicitSteps.EmptyRoot(_stageTargets.Stages(id));
            if (ImplicitSteps.Fill(root, stage => _stageTargets.For(id, stage)))
                quests[info.QuestId] = new Quest { Id = info.QuestId, Root = root, Info = info, Source = Quest.ESource.GameData };
        }

        _logger.LogInformation("Found {Count} untested quests without a path", quests.Count - tested.Count);
        return new(quests, FindCfcSteps(quests));
    }

    private void AddCurrentZones(Dictionary<ElementId, Quest> quests)
    {
        if (quests.Count == 0)
            return;

        foreach (AetherCurrentZoneInfo zone in _questData.GetAll().OfType<AetherCurrentZoneInfo>())
        {
            uint territoryId = zone.QuestId.Value;
            quests.TryAdd(zone.QuestId, new Quest
            {
                Id = zone.QuestId,
                Root = new()
                {
                    QuestSequence =
                    [
                        new()
                        {
                            Sequence = 0,
                            Steps =
                            [
                                .. _aetherCurrents.Spots(territoryId).Select(x =>
                                    new QuestStep(EInteractionType.AttuneAetherCurrent, x.DataId, x.Position, territoryId) { AetherCurrentId = x.Id }),
                            ],
                        },
                    ],
                },
                Info = zone,
                Source = Quest.ESource.Assembly,
            });
        }
    }

    // Logging in, switching profiles and other plugins all change the setting.
    public void Update()
    {
        if (IsLoading || _showsUntested == _configuration.General.TryQuestsWithoutPath)
            return;

        ShowQuests();
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    private void ShowQuests()
    {
        _showsUntested = _configuration.General.TryQuestsWithoutPath;
        (_quests, _cfcSteps) = _showsUntested ? _withUntested : _tested;
    }

    private Loaded? ReadProject(CancellationToken token)
    {
        bool withProject = _configuration.Advanced.Debug || _pluginInterface.IsDev
#if DEBUG
        || true
#endif
        ;
        if (!withProject || GetProjectDirectory() is not { } directory)
            return null;

        try
        {
            Loaded loaded = new();
            AddListed(loaded, CheckedQuests.ReadFrom(directory), Quest.ESource.ProjectDirectory, token);
            AddEventEnds(loaded, () =>
            {
                using FileStream stream = File.OpenRead(Path.Combine(directory.FullName, PathDataBundle.EventEndsName));
                return PathDataBundle.ReadEventEnds(stream);
            });
            int listed = loaded.Quests.Count;
            ReadProject(directory, x => AddWritten(loaded, x, Quest.ESource.ProjectDirectory), token);
            _logger.LogInformation("Loaded {Count} quests from project directory ({Files} path files, {Listed} from game data)",
                loaded.Quests.Count, loaded.Quests.Count - listed, listed);
            return loaded;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogError(e, "Failed to load quests from project directory");
            _ = _framework.RunOnFrameworkThread(() => _chatGui.PrintError(
                _LF("Unable to load quests from the project folder - {0}: {1}", e.GetType().Name, e.Message),
                CommandHandler.MessageTag, CommandHandler.TagColor));
            return null;
        }
    }

    // A mistake in the dates must not cost anyone their quest paths.
    private void AddEventEnds(Loaded loaded, Func<IReadOnlyDictionary<ushort, DateTime>> read)
    {
        try
        {
            loaded.EventEnds = read();
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not read the event end dates; using the built-in ones");
        }
    }

    private DirectoryInfo? GetProjectDirectory()
    {
        DirectoryInfo? solutionDirectory = _pluginInterface.AssemblyLocation.Directory?.Parent?.Parent;
        if (solutionDirectory == null)
            return null;

        DirectoryInfo directory = new(Path.Combine(solutionDirectory.FullName, "QuestPaths"));
        return directory.Exists ? directory : null;
    }

    internal static void ReadProject(DirectoryInfo projectDirectory, Action<ParsedQuest> add, CancellationToken token)
    {
        foreach (string expansionFolder in ExpansionData.ExpansionFolders.Values)
        {
            DirectoryInfo directory = new(Path.Combine(projectDirectory.FullName, expansionFolder));
            if (directory.Exists)
                ReadDirectory(directory, add, token);
        }
    }

    private static void ReadDirectory(DirectoryInfo directory, Action<ParsedQuest> add, CancellationToken token)
    {
        foreach (FileInfo fileInfo in directory.GetFiles("*.json"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using FileStream stream = new(fileInfo.FullName, FileMode.Open, FileAccess.Read);
                if (ParseQuest(fileInfo.Name, stream) is { } quest)
                    add(quest);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new InvalidDataException($"Unable to load file {fileInfo.FullName}", e);
            }
        }

        foreach (DirectoryInfo childDirectory in directory.GetDirectories())
            ReadDirectory(childDirectory, add, token);
    }

    private void AddUserDirectory(Loaded loaded, CancellationToken token)
    {
        DirectoryInfo directory = new(Path.Combine(_pluginInterface.ConfigDirectory.FullName, "Quests"));
        if (!directory.Exists)
            return;

        _logger.LogInformation("Loading quests from {DirectoryName}", directory);
        try
        {
            ReadDirectory(directory, x => AddWritten(loaded, x, Quest.ESource.UserDirectory), token);
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogError(e, "Failed to load all quests from user directory (some may have been successfully loaded)");
        }
    }

    private Loaded? ReadBundle(CancellationToken token)
    {
        string bundlePath = PathDataBundle.GetFilePath(_pluginInterface);
        if (!File.Exists(bundlePath))
            return null;

        try
        {
            // Newer paths can't be installed while the file is open.
            using ZipArchive archive = new(new MemoryStream(File.ReadAllBytes(bundlePath)));
            PathDataManifest? manifest = PathDataBundle.ReadManifest(archive);
            if (manifest == null)
            {
                _logger.LogWarning("Downloaded path bundle has no manifest; ignoring it");
                return null;
            }

            if (!manifest.IsCompatibleWith(PathDataFormat.CurrentVersion))
            {
                _logger.LogWarning(
                    "Ignoring downloaded path bundle (data version {DataVersion}): it requires plugin data format {MinFormat}, this plugin supports {CurrentFormat}",
                    manifest.DataVersion, manifest.MinPluginDataFormat, PathDataFormat.CurrentVersion);
                return null;
            }

            Loaded loaded = new();
            AddEventEnds(loaded, () => PathDataBundle.ReadEventEnds(archive));
            if (archive.GetEntry(PathDataBundle.QuestPathPrefix + CheckedQuests.FileName) is { } list)
            {
                using Stream stream = list.Open();
                AddListed(loaded, CheckedQuests.Read(stream), Quest.ESource.DownloadedBundle, token);
            }

            int failed = 0;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (!entry.FullName.StartsWith(PathDataBundle.QuestPathPrefix, StringComparison.Ordinal) ||
                    !entry.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals(CheckedQuests.FileName, StringComparison.Ordinal))
                    continue;

                try
                {
                    using Stream stream = entry.Open();
                    if (ParseQuest(entry.Name, stream) is { } quest)
                        AddWritten(loaded, quest, Quest.ESource.DownloadedBundle);
                }
                catch (Exception e)
                {
                    ++failed;
                    _logger.LogWarning(e, "Failed to load quest '{Entry}' from downloaded bundle (skipped)",
                        entry.FullName);
                }
            }

            _logger.LogInformation("Loaded {Loaded} quests from downloaded path bundle (data version {DataVersion}){Failed}",
                loaded.Quests.Count, manifest.DataVersion, failed > 0 ? string.Create(CultureInfo.InvariantCulture, $", {failed} skipped") : string.Empty);
            return loaded;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            _logger.LogError(e, "Failed to load downloaded path bundle");
            return null;
        }
    }

    private Dictionary<uint, (ElementId QuestId, QuestStep Step)> FindCfcSteps(Dictionary<ElementId, Quest> quests)
    {
        Dictionary<uint, (ElementId QuestId, QuestStep Step)> steps = [];
        foreach (Quest quest in quests.Values)
        {
            foreach ((QuestSequence _, int _, QuestStep step) in quest.AllSteps())
            {
                if (step is { InteractionType: EInteractionType.Duty, DutyOptions: { } dutyOptions })
                {
                    steps[dutyOptions.ContentFinderConditionId] = (quest.Id, step);
                }
                else if (step.InteractionType == EInteractionType.SinglePlayerDuty &&
                         _territoryData.TryGetQuestBattleCfc(quest.Id,
                             step.SinglePlayerDutyIndex, out TerritoryData.CfcData? cfcData))
                {
                    steps[cfcData.Id] = (quest.Id, step);
                }
            }
        }

        return steps;
    }

    private void ValidateQuests() => _questValidator.Validate(_quests.Values
        .Where(x => x.Source is not (Quest.ESource.Assembly or Quest.ESource.DownloadedBundle or Quest.ESource.GameData))
        .ToList());

    internal sealed record ParsedQuest(ElementId QuestId, JsonNode Node, QuestRoot Root);

    internal sealed record QuestSet(Dictionary<ElementId, Quest> Quests, Dictionary<uint, (ElementId QuestId, QuestStep Step)> CfcSteps);

    internal sealed class Loaded
    {
        public Dictionary<ElementId, Quest> Quests { get; } = [];
        public List<ParsedQuest> Written { get; } = [];
        public QuestSet Tested { get; set; } = new([], []);
        public QuestSet WithUntested { get; set; } = new([], []);
        public CheckedQuests? Listed { get; set; }
        public IReadOnlyDictionary<ushort, DateTime> EventEnds { get; set; } = new Dictionary<ushort, DateTime>();
    }

    private static ParsedQuest? ParseQuest(string fileName, Stream stream)
    {
        // Older downloaded bundles still carry custom delivery paths (S*).
        ElementId? questId = ExtractQuestIdFromName(fileName);
        if (questId is null or SatisfactionSupplyNpcId)
            return null;

        JsonNode questNode = JsonNode.Parse(stream)!;
        return new ParsedQuest(questId, questNode, questNode.Deserialize<QuestRoot>()!);
    }

    private void AddWritten(Loaded loaded, ParsedQuest parsed, Quest.ESource source)
    {
        AddQuest(loaded, parsed.QuestId, parsed.Root, _questData.GetQuestInfo(parsed.QuestId), source);
        if (source != Quest.ESource.DownloadedBundle)
            loaded.Written.Add(parsed);
    }

    private void FillSteps(ElementId questId, QuestRoot root, CheckedQuests? listed)
    {
        if (!ImplicitSteps.Place(root, _stageTargets.SpotOf))
            _logger.LogWarning("Quest {QuestId} has a step without a position the game data doesn't know either", questId);
        if (!ImplicitSteps.Fill(root, stage => questId is QuestId quest
                ? listed?.TargetsOf(quest.Value, stage, _stageTargets) ?? _stageTargets.For(quest.Value, stage)
                : []))
            _logger.LogWarning("Quest {QuestId} has an empty sequence the game data can't fill", questId);
    }

    private void AddQuest(Loaded loaded, ElementId questId, QuestRoot root, IQuestInfo info, Quest.ESource source)
    {
        FillSteps(questId, root, loaded.Listed);
        loaded.Quests[questId] = new Quest
        {
            Id = questId,
            Root = root,
            Info = info,
            Source = source,
        };
    }

    private void AddListed(Loaded loaded, CheckedQuests? listed, Quest.ESource source, CancellationToken token)
    {
        loaded.Listed = listed;
        if (listed == null)
            return;

        foreach (ushort id in listed.Quests.Keys)
        {
            token.ThrowIfCancellationRequested();
            QuestId questId = new(id);
            // The list can be newer than this client's game.
            if (_questData.TryGetQuestInfo(questId, out IQuestInfo? info))
                AddQuest(loaded, questId, listed.CreateRoot(id, _stageTargets.Stages(id)), info, source);
        }
    }

    private static ElementId? ExtractQuestIdFromName(string resourceName)
    {
        string name = resourceName.Substring(0, resourceName.Length - ".json".Length);
        name = name.Substring(name.LastIndexOf('.') + 1);

        if (!name.Contains('_', StringComparison.Ordinal))
            return null;

        string[] parts = name.Split('_', 2);
        return ElementId.FromString(parts[0]);
    }

    public bool IsKnownQuest(ElementId questId) => _quests.ContainsKey(questId);

    // While quests are replaced, questing goes on with the old ones.
    public bool IsLoading => _load != null && _quests is not { Count: > 0 };

    public Task Loading { get; private set; } = Task.CompletedTask;

    public bool TryGetQuest(ElementId questId, [NotNullWhen(true)] out Quest? quest) => _quests.TryGetValue(questId, out quest);

    public List<QuestInfo> GetKnownClassJobQuests(Job classJob, bool includeRoleQuests = true)
    {
        List<QuestInfo> allQuests = [.. _questData.GetClassJobQuests(classJob, includeRoleQuests)];
        Job followUp = ClassJobUtils.FollowUpJob(classJob, _configuration.General.ArcanistJob);
        if (followUp != classJob)
            allQuests.AddRange(_questData.GetClassJobQuests(followUp, includeRoleQuests));

        if (classJob.Equals(Job.FSH) && allQuests.Exists(x => x.QuestId.Value.Equals(2898)))
            allQuests.Insert(allQuests.IndexOf(x => x.QuestId.Value.Equals(2898)), (QuestInfo)_questData.GetQuestInfo(new QuestId(2922)));

        return allQuests
            .Where(x => IsKnownQuest(x.QuestId))
            .ToList();
    }

    public bool TryGetDutyByCfcId(uint cfcId, [NotNullWhen(true)] out DutyOptions? dutyOptions)
    {
        if (_cfcSteps.TryGetValue(cfcId, out (ElementId QuestId, QuestStep Step) value))
        {
            dutyOptions = value.Step.DutyOptions;
            return dutyOptions != null;
        }

        dutyOptions = null;
        return false;
    }

    internal static FileInfo AssemblyLocation => Svc.PluginInterface.AssemblyLocation;
    public static string GetFilename(IQuestInfo info) => GetFilename((QuestInfo)info);
    public static string GetFilename(QuestInfo info) => $"{info.QuestId}_{info.SimplifiedName}.json";
    public static QuestRoot CreateQuestRoot(QuestInfo info)
    {
        List<QuestSequence> sequences =
        [
            new()
            {
                Sequence = 0,
                Steps = [CreateStep(EInteractionType.AcceptQuest, info.IssuerDataId, info.IssuerLocation.Position,
                    info.IssuerLocation.Territory.RowId)],
            },
        ];
        for (var i = 0; i <= info.NumSequences; i++)
        {
            if (i == 255 || i >= info.ToDoLocations.Count)
                continue;

            SheetLevel level = info.ToDoLocations[i];
            uint objectId = level.Object.RowId;
            sequences.Add(new QuestSequence
            {
                Sequence = (byte)(i + 1),
                Steps = [CreateStep(objectId != 0 ? EInteractionType.Interact : EInteractionType.WalkTo,
                    objectId != 0 ? objectId : null,
                    level.Position + new System.Numerics.Vector3(0, objectId == 0 ? 30 : 0, 0),
                    level.Territory.RowId)],
            });
        }

        SheetLevel completion = info.ToDoLocations[^1];
        sequences.Add(new QuestSequence
        {
            Sequence = 255,
            Steps = [CreateStep(EInteractionType.CompleteQuest, completion.Object.RowId, completion.Position,
                completion.Territory.RowId)],
        });
        var name = Configuration.Instance().General.DisplayName;
        return new QuestRoot()
        {
            Author = [name],
            QuestSequence = sequences,
        };
    }
    private static QuestStep CreateStep(EInteractionType interactionType, uint? dataId,
        System.Numerics.Vector3? position, uint territoryId) =>
        new(interactionType, dataId, position, territoryId);

    public static string GetQuestPathsDirectory()
    {
        if (Configuration.Instance().Advanced.Debug && Svc.PluginInterface.IsDev)
            return Path.Combine(AssemblyLocation.Directory!.Parent!.Parent!.FullName, "QuestPaths");
        return Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "Quests");
    }
    public static string? GetFullPath(IQuestInfo info, bool withFilename = true) => GetFullPath((QuestInfo)info, withFilename);
    public static string? GetFullPath(QuestInfo info, bool withFilename = true)
    {
        string folder;
        if (Configuration.Instance().Advanced.Debug && Svc.PluginInterface.IsDev)
        {
            DirectoryInfo expansionFolder = new(Path.Combine(AssemblyLocation.Directory!.Parent!.Parent!.FullName,
                "QuestPaths", ExpansionData.ExpansionFolders[info.Expansion]));
            string journalPath = GetJournalPath(info);
            folder = Path.Combine(expansionFolder.FullName, journalPath.Length == 0 ? "Unsorted" : journalPath);
        }
        else
            folder = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "Quests");

        return withFilename ? Path.Combine(folder, GetFilename(info)) : folder;
    }

    private static string GetJournalPath(QuestInfo info)
    {
        if (info.JournalGenre == null || info.JournalGenre == uint.MaxValue)
            return string.Empty;

        var genre = Svc.Data.GetExcelSheet<Sheets.JournalGenre>().GetRow(info.JournalGenre.Value);
        string path = string.Create(CultureInfo.InvariantCulture, $"{genre.Name}");
        if (genre.JournalCategory.ValueNullable is not { } category)
            return path;

        if (category.Name != genre.Name)
            path = Path.Combine(string.Create(CultureInfo.InvariantCulture, $"{category.Name}"), path);
        if (category.JournalSection.ValueNullable is not { } section)
            return path;

        if (section.Name != category.Name)
        {
            var catPath = string.Create(CultureInfo.InvariantCulture, $"{category.Name}").Replace(string.Create(CultureInfo.InvariantCulture, $"{section.Name}"), "", StringComparison.Ordinal).Trim();
            path = Path.Combine(string.Create(CultureInfo.InvariantCulture, $"{section.Name}"), catPath, category.Name != genre.Name ? string.Create(CultureInfo.InvariantCulture, $"{genre.Name}") : "");
        }

        return path;
    }
    public static (bool, FileInfo?, string) CreatePath(IQuestInfo info) => CreatePath((QuestInfo)info);
    public static (bool, FileInfo?, string) CreatePath(QuestInfo info, Quest? quest = null, bool dryRun = false)
    {
        var path = GetFullPath(info);
        if (path == null)
            return (false, null, "No directory path returned");
        if (!dryRun)
        {
            var dirName = Path.GetDirectoryName(path);
            if (dirName == null)
                return (false, null, "GetDirectoryName failed");
            Directory.CreateDirectory(dirName);
        }
        FileInfo file = new(path);
        FileStream? stream = null;
        if (!dryRun)
            if (!file.Exists)
                stream = file.Create();
        stream ??= file.OpenRead();
        if (stream.Length > 0)
            return (true, file, "Path already exists");
        stream.Dispose();
        if (!dryRun)
        {
            JsonObject node = (JsonObject)JsonSerializer.SerializeToNode(quest?.Root ?? CreateQuestRoot(info),
                JsonOptions.Default)!;
            File.WriteAllText(file.FullName, QuestPathJson.Write(node, JsonOptions.Default));
        }
        return (true, file, $"File created{(dryRun ? " (dry run)" : "")}");
    }

    public static int RemoveUserPath(ElementId questId)
    {
        DirectoryInfo directory = new(Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "Quests"));
        if (!directory.Exists)
            return 0;

        int removed = 0;
        foreach (FileInfo file in directory.GetFiles("*.json", SearchOption.AllDirectories))
        {
            if (ExtractQuestIdFromName(file.Name) is { } id && id.Equals(questId))
            {
                file.Delete();
                removed++;
            }
        }

        return removed;
    }

    public static (bool Success, string Message) SaveUserPath(QuestInfo info, QuestRoot root)
    {
        string directory = Path.Combine(Svc.PluginInterface.GetPluginConfigDirectory(), "Quests");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, GetFilename(info));

        JsonObject serialized = (JsonObject)JsonSerializer.SerializeToNode(root, JsonOptions.Default)!;
        File.WriteAllText(path, QuestPathJson.Write(serialized, JsonOptions.Default));

        Svc.Log.Information($"Saved user quest path to {path}");
        return (true, path);
    }

    public static (bool, string) OpenEditor(IQuestInfo info) => OpenEditor((QuestInfo)info);
    public static (bool, string) OpenEditor(QuestInfo info) => OpenEditor(GetFilename(info), info);
    public (bool, string) OpenEditor(ushort questId)
    {
        if (TryGetQuest(new QuestId(questId), out Quest? quest))
            return OpenEditor(GetFilename(quest.Info), (QuestInfo)quest.Info, quest);
        return OpenEditor(_questData.GetQuestInfo(new QuestId(questId)));
    }
    public unsafe (bool, string) OpenEditor()
    {
        QuestManager* questManager = QuestManager.Instance();
        ushort? questId = null;
        if (questManager != null)
        {
            for (int i = questManager->TrackedQuests.Length - 1; i >= 0; --i)
            {
                TrackingWork trackedQuest = questManager->TrackedQuests[i];
                switch (trackedQuest.QuestType)
                {
                    case 1:
                        questId = questManager->NormalQuests[trackedQuest.Index].QuestId;
                        break;
                    case 2:
                        break;
                }

                if (questId != null)
                    break;
            }
        }

        if (questId != null)
            return OpenEditor(questId.Value);
        return (false, "could not get tracked quest");
    }

    public static (bool, string) OpenEditor(string filename, QuestInfo info, Quest? quest = null)
    {
        var parentDirectory = GetQuestPathsDirectory();
        DirectoryInfo targetFolder = Directory.CreateDirectory(parentDirectory);
        FileInfo? file = FindFilenameInDirectory(targetFolder, filename);
        if (file == null)
        {
            (bool success, FileInfo? path, string message) = CreatePath(info, quest);
            if (success && path != null)
                file = path;
            else
                return (false, $"couldn't find {filename}");
        }
        Process.Start(new ProcessStartInfo
        {
            FileName = file.FullName,
            WorkingDirectory = file.DirectoryName,
            UseShellExecute = true,
        });
        return (true, file.FullName);
    }

    public static void OpenFolder()
    {
        var parentDirectory = GetQuestPathsDirectory();
        Directory.CreateDirectory(parentDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = parentDirectory,
            UseShellExecute = true,
            Verb = "open",
        });
    }

    public static FileInfo? FindFilenameInDirectory(DirectoryInfo root, string filename)
    {
        foreach (FileInfo file in root.GetFiles())
        {
            if (file.Name.Equals(filename, StringComparison.OrdinalIgnoreCase) ||
                file.Name.StartsWith(filename[..(filename.IndexOf('_', StringComparison.Ordinal) + 1)], StringComparison.Ordinal))
                return file;
        }

        foreach (DirectoryInfo directory in root.GetDirectories())
        {
            if (FindFilenameInDirectory(directory, filename) is FileInfo result)
                return result;
        }

        return null;
    }
}
