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
    private readonly Dictionary<uint, (ElementId QuestId, QuestStep Step)> _cfcSteps = [];
    private readonly JsonSchemaValidator _jsonSchemaValidator;
    private readonly ILogger<QuestRegistry> _logger;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly QuestData _questData;
    private readonly Dictionary<ElementId, Quest> _quests = [];
    private readonly QuestValidator _questValidator;
    private readonly Configuration _configuration;

    private readonly ICallGateProvider<object> _reloadDataIpc;
    private readonly StageTargets _stageTargets;
    private readonly AetherCurrentData _aetherCurrents;
    private readonly TerritoryData _territoryData;
    private CancellationTokenSource? _projectLoad;
    private List<Ready>? _untested;
    private CheckedQuests? _listed;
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

    public event EventHandler? Reloaded;

    public void Reload() => Reload(projectInBackground: false);

    // Reading the project folder can take longer than Dalamud waits for a plugin.
    public void Reload(bool projectInBackground)
    {
        _projectLoad?.Cancel();
        _projectLoad = null;
        _untested = null;
        _listed = null;
        _questValidator.Reset();
        _quests.Clear();
        _cfcSteps.Clear();

        if (!LoadFromBundle())
            _logger.LogWarning("Bundled quests were not loaded, we have no quests!");
        bool withProject = _configuration.Advanced.Debug || Svc.PluginInterface.IsDev
#if DEBUG
        || true
#endif
        ;
        if (withProject && projectInBackground && GetProjectDirectory() is { } projectDirectory)
            StartProjectLoad(projectDirectory);
        else
        {
            if (withProject)
                LoadFromProject();
            LoadFromUserDirectory();
        }

        FinishReload();
    }

    public void Dispose()
    {
        _projectLoad?.Cancel();
        _projectLoad?.Dispose();
        _projectLoad = null;
    }

    private void LoadFromUserDirectory()
    {
        try
        {
            var _ = LoadFromDirectory(new(Path.Combine(_pluginInterface.ConfigDirectory.FullName, "Quests")),
                Quest.ESource.UserDirectory);
        }
        catch (InvalidDataException e)
        {
            LogUserDirectoryFailure(e);
        }
        catch (IOException e)
        {
            LogUserDirectoryFailure(e);
        }
        catch (UnauthorizedAccessException e)
        {
            LogUserDirectoryFailure(e);
        }
    }

    private void LogUserDirectoryFailure(Exception e) =>
        _logger.LogError(e, "Failed to load all quests from user directory (some may have been successfully loaded)");

    // Written paths and the checked list always win.
    private void AddUntested()
    {
        _showsUntested = _configuration.General.TryQuestsWithoutPath;
        if (!_showsUntested || _projectLoad != null ||
            _quests.Values.All(x => x.Source is Quest.ESource.UserDirectory or Quest.ESource.Assembly))
            return;

        int count = 0;
        foreach (Ready quest in _untested ??= Untested(_quests.ContainsKey))
        {
            if (_quests.ContainsKey(quest.Id))
                continue;

            _quests[quest.Id] = new Quest { Id = quest.Id, Root = quest.Root, Info = quest.Info, Source = Quest.ESource.GameData };
            ++count;
        }

        _logger.LogInformation("Added {Count} untested quests without a path", count);
    }

    private List<Ready> Untested(Func<ElementId, bool> skip, CancellationToken token = default)
    {
        List<Ready> found = [];
        foreach (IQuestInfo info in _questData.GetAll())
        {
            token.ThrowIfCancellationRequested();
            if (info.QuestId is not QuestId { Value: var id } || skip(info.QuestId) ||
                QuestFunctions.IsQuestRemoved(info.QuestId) || _stageTargets.NeedsPath(id))
                continue;

            QuestRoot root = ImplicitSteps.EmptyRoot(_stageTargets.Stages(id));
            if (ImplicitSteps.Fill(root, stage => _stageTargets.For(id, stage)))
                found.Add(new(info.QuestId, root, info));
        }

        return found;
    }

    private void AddCurrentZones()
    {
        if (_quests.Count == 0)
            return;

        foreach (AetherCurrentZoneInfo zone in _questData.GetAll().OfType<AetherCurrentZoneInfo>())
        {
            uint territoryId = zone.QuestId.Value;
            _quests.TryAdd(zone.QuestId, new Quest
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
        if (_projectLoad == null && _showsUntested != _configuration.General.TryQuestsWithoutPath)
            UpdateUntested();
    }

    private void UpdateUntested()
    {
        foreach (ElementId id in _quests.Values.Where(x => x.Source == Quest.ESource.GameData).Select(x => x.Id).ToList())
            _quests.Remove(id);
        AddUntested();
        _cfcSteps.Clear();
        LoadCfcIds();
        Reloaded?.Invoke(this, EventArgs.Empty);
    }

    private void FinishReload()
    {
        AddUntested();
        AddCurrentZones();
        LoadCfcIds();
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
    }

    private void LoadFromProject()
    {
        DirectoryInfo? solutionDirectory = _pluginInterface.AssemblyLocation.Directory?.Parent?.Parent;
        if (solutionDirectory != null)
        {
            DirectoryInfo pathProjectDirectory = new(Path.Combine(solutionDirectory.FullName, "QuestPaths"));
            if (pathProjectDirectory.Exists)
            {
                try
                {
                    uint files = 0, listed = AddChecked(CheckedQuests.ReadFrom(pathProjectDirectory), Quest.ESource.ProjectDirectory);
                    foreach (string expansionFolder in ExpansionData.ExpansionFolders.Values)
                    {
                        files += LoadFromDirectory(
                            new(Path.Combine(pathProjectDirectory.FullName, expansionFolder)),
                            Quest.ESource.ProjectDirectory,
                            LogLevel.Trace);
                    }
                    _logger.LogInformation("Loaded {Count} quests from project directory ({Files} path files, {Listed} from game data)",
                        listed + files, files, listed);
                }
                catch (Exception e)
                {
                    _quests.Clear();

                    _chatGui.PrintError(_LF("Unable to load quests - {0}: {1}", e.GetType().Name, e.Message), CommandHandler.MessageTag, CommandHandler.TagColor);
                    _logger.LogError(e, "Failed to load quests from project directory");
                }
            }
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

    private void StartProjectLoad(DirectoryInfo projectDirectory)
    {
        CancellationTokenSource load = new();
        CancellationToken token = load.Token;
        _projectLoad = load;
        _ = Task.Run(async () =>
        {
            try
            {
                CheckedQuests? list = CheckedQuests.ReadFrom(projectDirectory);
                List<Ready> listed = Checked(list);
                List<ParsedQuest> quests = ReadProject(projectDirectory, token);
                // Filling takes seconds; on the game's thread the game freezes meanwhile.
                foreach (Ready quest in listed)
                {
                    token.ThrowIfCancellationRequested();
                    FillSteps(quest.Id, quest.Root, list);
                }

                foreach (ParsedQuest quest in quests)
                {
                    token.ThrowIfCancellationRequested();
                    FillSteps(quest.QuestId, quest.Root, list);
                }

                HashSet<ElementId> known = [.. listed.Select(x => x.Id), .. quests.Select(x => x.QuestId)];
                List<Ready> untested = Untested(known.Contains, token);
                await _framework.RunOnFrameworkThread(() => ApplyProject(list, listed, quests, untested, load)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                _logger.LogError(e, "Failed to load quests from project directory");
                _ = _framework.RunOnFrameworkThread(() => _chatGui.PrintError(
                    _LF("Unable to load quests from the project folder - {0}: {1}", e.GetType().Name, e.Message),
                    CommandHandler.MessageTag, CommandHandler.TagColor));
            }
        }, token);
    }

    internal static List<ParsedQuest> ReadProject(DirectoryInfo projectDirectory, CancellationToken token)
    {
        List<ParsedQuest> quests = [];
        foreach (string expansionFolder in ExpansionData.ExpansionFolders.Values)
        {
            DirectoryInfo directory = new(Path.Combine(projectDirectory.FullName, expansionFolder));
            if (directory.Exists)
                ReadDirectory(directory, quests, token);
        }

        return quests;
    }

    private static void ReadDirectory(DirectoryInfo directory, List<ParsedQuest> quests, CancellationToken token)
    {
        foreach (FileInfo fileInfo in directory.GetFiles("*.json"))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using FileStream stream = new(fileInfo.FullName, FileMode.Open, FileAccess.Read);
                if (ParseQuest(fileInfo.Name, stream) is { } quest)
                    quests.Add(quest);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                throw new InvalidDataException($"Unable to load file {fileInfo.FullName}", e);
            }
        }

        foreach (DirectoryInfo childDirectory in directory.GetDirectories())
            ReadDirectory(childDirectory, quests, token);
    }

    private void ApplyProject(CheckedQuests? list, List<Ready> listed, List<ParsedQuest> quests, List<Ready> untested, CancellationTokenSource load)
    {
        if (_projectLoad != load || load.IsCancellationRequested)
            return;

        _projectLoad = null;
        load.Dispose();
        _listed = list;
        foreach (Ready quest in listed)
            AddQuest(quest.Id, quest.Root, quest.Info, Quest.ESource.ProjectDirectory, filled: true);
        foreach (ParsedQuest quest in quests)
            AddQuest(quest, Quest.ESource.ProjectDirectory, filled: true);
        _logger.LogInformation("Loaded {Count} quests from project directory ({Files} path files, {Listed} from game data)",
            listed.Count + quests.Count, quests.Count, listed.Count);
        LoadFromUserDirectory();
        _untested = untested;
        FinishReload();
    }

    private bool LoadFromBundle()
    {
        string bundlePath = PathDataBundle.GetFilePath(_pluginInterface);
        if (!File.Exists(bundlePath))
            return false;

        try
        {
            using ZipArchive archive = ZipFile.OpenRead(bundlePath);
            PathDataManifest? manifest = PathDataBundle.ReadManifest(archive);
            if (manifest == null)
            {
                _logger.LogWarning("Downloaded path bundle has no manifest; ignoring it");
                return false;
            }

            if (!manifest.IsCompatibleWith(PathDataFormat.CurrentVersion))
            {
                _logger.LogWarning(
                    "Ignoring downloaded path bundle (data version {DataVersion}): it requires plugin data format {MinFormat}, this plugin supports {CurrentFormat}",
                    manifest.DataVersion, manifest.MinPluginDataFormat, PathDataFormat.CurrentVersion);
                return false;
            }

            uint loaded = 0, failed = 0;
            if (archive.GetEntry(PathDataBundle.QuestPathPrefix + CheckedQuests.FileName) is { } list)
            {
                using Stream stream = list.Open();
                loaded = AddChecked(CheckedQuests.Read(stream), Quest.ESource.DownloadedBundle);
            }

            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith(PathDataBundle.QuestPathPrefix, StringComparison.Ordinal) ||
                    !entry.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals(CheckedQuests.FileName, StringComparison.Ordinal))
                    continue;

                try
                {
                    using Stream stream = entry.Open();
                    LoadQuestFromStream(entry.Name, stream, Quest.ESource.DownloadedBundle);
                    ++loaded;
                }
                catch (Exception e)
                {
                    ++failed;
                    _logger.LogWarning(e, "Failed to load quest '{Entry}' from downloaded bundle (skipped)",
                        entry.FullName);
                }
            }

            _logger.LogInformation("Loaded {Loaded} quests from downloaded path bundle (data version {DataVersion}){Failed}",
                loaded, manifest.DataVersion, failed > 0 ? string.Create(CultureInfo.InvariantCulture, $", {failed} skipped") : string.Empty);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to load downloaded path bundle; falling back to the compiled baseline");
            return false;
        }
        return true;
    }

    private void LoadCfcIds()
    {
        foreach (Quest quest in _quests.Values)
        {
            foreach ((QuestSequence _, int _, QuestStep step) in quest.AllSteps())
            {
                if (step is { InteractionType: EInteractionType.Duty, DutyOptions: { } dutyOptions })
                {
                    _cfcSteps[dutyOptions.ContentFinderConditionId] = (quest.Id, step);
                }
                else if (step.InteractionType == EInteractionType.SinglePlayerDuty &&
                         _territoryData.TryGetQuestBattleCfc(quest.Id,
                             step.SinglePlayerDutyIndex, out TerritoryData.CfcData? cfcData))
                {
                    _cfcSteps[cfcData.Id] = (quest.Id, step);
                }
            }
        }
    }

    private void ValidateQuests() => _questValidator.Validate(_quests.Values
        .Where(x => x.Source is not (Quest.ESource.Assembly or Quest.ESource.DownloadedBundle or Quest.ESource.GameData))
        .ToList());

    private void LoadQuestFromStream(string fileName, Stream stream, Quest.ESource source)
    {
        if (ParseQuest(fileName, stream) is { } quest)
            AddQuest(quest, source);
    }

    internal sealed record ParsedQuest(ElementId QuestId, JsonNode Node, QuestRoot Root);

    internal sealed record Ready(ElementId Id, QuestRoot Root, IQuestInfo Info);

    private static ParsedQuest? ParseQuest(string fileName, Stream stream)
    {
        // Older downloaded bundles still carry custom delivery paths (S*).
        ElementId? questId = ExtractQuestIdFromName(fileName);
        if (questId is null or SatisfactionSupplyNpcId)
            return null;

        JsonNode questNode = JsonNode.Parse(stream)!;
        return new ParsedQuest(questId, questNode, questNode.Deserialize<QuestRoot>()!);
    }

    private void AddQuest(ParsedQuest parsed, Quest.ESource source, bool filled = false)
    {
        if (source != Quest.ESource.DownloadedBundle)
            _jsonSchemaValidator.Enqueue(parsed.QuestId, parsed.Node);
        AddQuest(parsed.QuestId, parsed.Root, _questData.GetQuestInfo(parsed.QuestId), source, filled);
    }

    private void FillSteps(ElementId questId, QuestRoot root, CheckedQuests? listed)
    {
        if (!ImplicitSteps.Place(root, _stageTargets.SpotOf))
            _logger.LogWarning("Quest {QuestId} has a step without a position the game data doesn't know either", questId);
        if (!ImplicitSteps.Fill(root, stage => questId is QuestId quest
                ? [.. (listed?.PickUpsOf(quest.Value, stage) ?? []).Select(_stageTargets.PickUp).OfType<StageTarget>(), .. _stageTargets.For(quest.Value, stage)]
                : []))
            _logger.LogWarning("Quest {QuestId} has an empty sequence the game data can't fill", questId);
    }

    private void AddQuest(ElementId questId, QuestRoot root, IQuestInfo info, Quest.ESource source, bool filled = false)
    {
        if (!filled)
            FillSteps(questId, root, _listed);

        _quests[questId] = new Quest
        {
            Id = questId,
            Root = root,
            Info = info,
            Source = source,
        };
    }

    private uint AddChecked(CheckedQuests? listed, Quest.ESource source)
    {
        _listed = listed;
        List<Ready> quests = Checked(listed);
        foreach (Ready quest in quests)
        {
            FillSteps(quest.Id, quest.Root, listed);
            AddQuest(quest.Id, quest.Root, quest.Info, source, filled: true);
        }
        return (uint)quests.Count;
    }

    private List<Ready> Checked(CheckedQuests? listed)
    {
        List<Ready> quests = [];
        if (listed == null)
            return quests;

        foreach (ushort id in listed.Quests.Keys)
        {
            QuestId questId = new(id);
            // The list can be newer than this client's game.
            if (_questData.TryGetQuestInfo(questId, out IQuestInfo? info))
                quests.Add(new(questId, listed.CreateRoot(id, _stageTargets.Stages(id)), info));
        }

        return quests;
    }

    private uint LoadFromDirectory(DirectoryInfo directory, Quest.ESource source,
        LogLevel logLevel = LogLevel.Information)
    {
        uint count = 0;
        if (!directory.Exists)
        {
            _logger.LogDebug("Not loading quests from {DirectoryName} (doesn't exist)", directory);
            return count;
        }

        if (source == Quest.ESource.UserDirectory || source == Quest.ESource.ProjectDirectory)
            _logger.Log(logLevel, "Loading quests from {DirectoryName}", directory);
        foreach (FileInfo fileInfo in directory.GetFiles("*.json"))
        {
            try
            {
                using FileStream stream = new(fileInfo.FullName, FileMode.Open, FileAccess.Read);
                LoadQuestFromStream(fileInfo.Name, stream, source);
                count += 1;
            }
            catch (Exception e)
            {
                throw new InvalidDataException($"Unable to load file {fileInfo.FullName}", e);
            }
        }

        foreach (DirectoryInfo childDirectory in directory.GetDirectories())
            count += LoadFromDirectory(childDirectory, source, logLevel);
        return count;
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

    public bool IsLoading => _projectLoad != null;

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
