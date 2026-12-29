// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Deckerz

using System.Collections.Concurrent;
using Lumina;
using Lumina.Data;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel;
using Lumina.Excel.Exceptions;
using Lumina.Excel.Sheets;
using Questionable.AutoGen.Lua;
using Quest = Lumina.Excel.Sheets.Quest;

namespace Questionable.AutoGen;

internal sealed class QuestGameData : IDisposable
{
    private const char QuestSyncIcon = (char)0xE0BE;
    private const char QuestRepeatableIcon = (char)0xE0BF;

    private readonly GameData _gameData;
    private readonly bool _disposeGameData;
    private readonly Lazy<ILookup<uint, Level>> _levelsByObject;
    private readonly Lazy<Dictionary<string, EEmote>> _emotesByCommand;

    private readonly ConcurrentDictionary<uint, ZoneLayers> _layers = [];

    private static readonly string[] LayerFiles = ["planevent", "planmap", "planlive", "planner"];

    internal QuestGameData(string sqPackDirectory)
        : this(new GameData(sqPackDirectory, new LuminaOptions
        {
            PanicOnSheetChecksumMismatch = false,
            DefaultExcelLanguage = Language.English,
        }), disposeGameData: true)
    {
    }

    // Borrows Dalamud's GameData, so it must not be disposed here.
    internal QuestGameData(GameData gameData)
        : this(gameData, disposeGameData: false)
    {
    }

    private QuestGameData(GameData gameData, bool disposeGameData)
    {
        _gameData = gameData;
        _disposeGameData = disposeGameData;

        _levelsByObject = new Lazy<ILookup<uint, Level>>(BuildLevelIndex);
        _emotesByCommand = new Lazy<Dictionary<string, EEmote>>(BuildEmoteIndex);
    }

    internal GameData GameData => _gameData;

    internal ExcelSheet<Quest> Quests => _gameData.GetExcelSheet<Quest>()
                                       ?? throw new InvalidOperationException("Quest sheet unavailable.");

    internal Quest? FindByQuestId(ushort questId) =>
        Quests.GetRowOrDefault(questId + 0x10000u) is { Name.IsEmpty: false } quest ? quest : null;

    public void Dispose()
    {
        if (_disposeGameData)
            _gameData.Dispose();
    }

    internal static string QuestName(Quest quest) => TrimJournalIcons(quest.Name.ExtractText());

    private static string TrimJournalIcons(string name) =>
        name.TrimStart(QuestSyncIcon, QuestRepeatableIcon, ' ');

    private static string? QuestFolder(Quest quest, out string id)
    {
        id = quest.Id.ExtractText();
        int underscore = id.LastIndexOf('_');
        return underscore < 0 || underscore + 4 > id.Length ? null : id.Substring(underscore + 1, 3);
    }

    internal LuaProto? LoadScript(Quest quest, out bool unreadable)
    {
        unreadable = false;
        if (QuestFolder(quest, out string id) is not { } folder)
            return null;

        var file = _gameData.GetFile($"game_script/quest/{folder}/{id}.luab");
        if (file == null)
            return null;

        try
        {
            return LuaBytecode.Parse(file.Data);
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            unreadable = true;
            return null;
        }
    }

    private sealed record ZoneLayers(Dictionary<uint, List<Vector3>> Placements, Dictionary<uint, Vector3> PathPoints,
        Dictionary<uint, (Vector3 Center, float Radius)> Areas);

    internal IEnumerable<Level> LevelsForObject(uint dataId) => _levelsByObject.Value[dataId];

    internal IReadOnlyList<Vector3> LayerPositions(uint dataId, uint territoryId) =>
        Layers(territoryId).Placements.TryGetValue(dataId, out List<Vector3>? positions) ? positions : [];

    internal Vector3? PathPoint(uint instanceId, uint territoryId) =>
        Layers(territoryId).PathPoints.TryGetValue(instanceId, out Vector3 point) ? point : null;

    internal (Vector3 Center, float Radius)? RoundArea(uint instanceId, uint territoryId) =>
        Layers(territoryId).Areas.TryGetValue(instanceId, out (Vector3, float) area) ? area : null;

    internal Vector3? LevelSpot(uint dataId, uint territoryId) =>
        LevelsForObject(dataId).Where(x => x.Territory.RowId == territoryId).Select(x => new Vector3(x.X, x.Y, x.Z)).Distinct().Take(2).ToArray()
            is [var spot] ? spot : null;

    private ZoneLayers Layers(uint territoryId) => _layers.GetOrAdd(territoryId, ReadLayers);

    private ZoneLayers ReadLayers(uint territoryId)
    {
        Dictionary<uint, List<Vector3>> placements = [];
        Dictionary<uint, Vector3> pathPoints = [];
        Dictionary<uint, (Vector3, float)> areas = [];

        TerritoryType? territory = _gameData.GetExcelSheet<TerritoryType>()?.GetRowOrDefault(territoryId);
        string bg = territory?.Bg.ExtractText() ?? string.Empty;
        int lastSlash = bg.LastIndexOf('/');
        if (lastSlash < 0)
            return new(placements, pathPoints, areas);

        foreach (string name in LayerFiles)
        {
            LgbFile? lgb;
            try
            {
                string path = $"bg/{bg[..lastSlash]}/{name}.lgb";
                // Lumina misreads the 17 files with an older header and asks Windows for 87 GB of memory (w1t1).
                if (_gameData.GetFile(path) is not { } raw || !raw.Data.AsSpan(12).StartsWith("LGP1"u8))
                    continue;

                lgb = _gameData.GetFile<LgbFile>(path);
            }
            catch (Exception)
            {
                // Not every zone has every layer file, and a few fail to parse.
                continue;
            }

            if (lgb == null)
                continue;

            foreach (LayerCommon.Layer layer in lgb.Layers)
            {
                foreach (LayerCommon.InstanceObject instance in layer.InstanceObjects)
                {
                    uint baseId = instance.Object switch
                    {
                        LayerCommon.ENPCInstanceObject enpc => enpc.ParentData.ParentData.BaseId,
                        LayerCommon.EventInstanceObject eobj => eobj.ParentData.BaseId,
                        _ => 0u,
                    };

                    bool pathPoint = instance.AssetType is LayerEntryType.ClientPath or LayerEntryType.TargetMarker;
                    bool area = instance.AssetType == LayerEntryType.EventRange &&
                        ((LayerCommon.EventRangeInstanceObject)instance.Object).ParentData.TriggerBoxShape == TriggerBoxShape.TriggerBoxShapeCylinder;
                    if (baseId == 0 && !pathPoint && !area)
                        continue;

                    Vector3 position = new(instance.Transform.Translation.X, instance.Transform.Translation.Y,
                        instance.Transform.Translation.Z);
                    if (area)
                    {
                        areas[instance.InstanceId] = (position, MathF.Min(instance.Transform.Scale.X, instance.Transform.Scale.Z));
                        continue;
                    }

                    if (pathPoint)
                    {
                        pathPoints[instance.InstanceId] = position;
                        continue;
                    }

                    if (placements.TryGetValue(baseId, out List<Vector3>? existing))
                    {
                        if (!existing.Contains(position))
                            existing.Add(position);
                    }
                    else
                        placements[baseId] = [position];
                }
            }
        }

        return new(placements, pathPoints, areas);
    }

    internal Level? FindLevel(uint levelRowId)
    {
        if (levelRowId == 0)
            return null;

        Level? level = _gameData.GetExcelSheet<Level>()?.GetRowOrDefault(levelRowId);
        return level is { Territory.RowId: > 0 } ? level : null;
    }

    internal string JournalText(ushort questId, byte sequence)
    {
        if (FindByQuestId(questId) is not { } quest)
            return string.Empty;

        IReadOnlyList<string> texts = TodoTexts(quest, playerLanguage: true);
        return string.Join('\n', Enumerable.Range(0, Math.Min(texts.Count, quest.TodoParams.Count))
            .Where(x => quest.TodoParams[x].ToDoCompleteSeq == sequence)
            .Select(x => texts[x].Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.Ordinal));
    }

    internal IReadOnlyList<string> TodoTexts(Quest quest, bool playerLanguage = false)
    {
        if (QuestFolder(quest, out string id) is not { } folder)
            return [];

        ExcelSheet<QuestDialogueText>? sheet;
        try
        {
            string name = $"quest/{folder}/{id}";
            sheet = playerLanguage ? _gameData.Excel.GetSheet<QuestDialogueText>(name: name) : TextSheet<QuestDialogueText>(name);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return [];
        }

        if (sheet == null)
            return [];

        SortedDictionary<int, string> byIndex = [];
        foreach (QuestDialogueText row in sheet)
        {
            string key = row.Key.ExtractText();
            int marker = key.IndexOf("_TODO_", StringComparison.Ordinal);
            if (marker < 0 || !int.TryParse(key[(marker + "_TODO_".Length)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                continue;

            byIndex[index] = row.Value.ExtractText();
        }

        return byIndex.Count == 0 ? [] : [.. Enumerable.Range(0, byIndex.Keys.Max() + 1)
            .Select(x => byIndex.TryGetValue(x, out string? text) ? text : string.Empty)];
    }

    internal EEmote? EmoteFromCommand(string command)
    {
        if (_emotesByCommand.Value.TryGetValue(command, out EEmote emote))
            return emote;

        return null;
    }

    private Dictionary<string, EEmote> BuildEmoteIndex()
    {
        ExcelSheet<Emote>? emotes = TextSheet<Emote>();
        if (emotes == null)
            return [];

        Dictionary<string, EEmote> byCommand = new(StringComparer.OrdinalIgnoreCase);
        foreach (Emote emote in emotes)
        {
            if (emote.RowId == 0 || !Enum.IsDefined((EEmote)emote.RowId))
                continue;

            if (emote.TextCommand.ValueNullable is not { } textCommand)
                continue;

            foreach (var candidate in new[] { textCommand.Command, textCommand.ShortCommand, textCommand.Alias })
            {
                string text = candidate.ExtractText();
                if (text.Length > 1)
                    byCommand[text] = (EEmote)emote.RowId;
            }
        }

        return byCommand;
    }

    internal string EventItemName(uint itemId) =>
        TextSheet<EventItem>()?.GetRowOrDefault(itemId)?.Singular.ExtractText() ?? string.Empty;

    // The generator matches English words; Chinese and Korean clients have no English text.
    private ExcelSheet<T>? TextSheet<T>(string? name = null) where T : struct, IExcelRow<T>
    {
        try
        {
            return _gameData.Excel.GetSheet<T>(Language.English, name);
        }
        catch (UnsupportedLanguageException)
        {
            return _gameData.Excel.GetSheet<T>(name: name);
        }
    }

    internal int EventItemStackSize(uint itemId) =>
        _gameData.GetExcelSheet<EventItem>()?.GetRowOrDefault(itemId)?.StackSize is { } size and > 0
            ? (int)size
            : 0;

    internal string ObjectName(uint dataId)
    {
        if (dataId == 0)
            return string.Empty;

        if (dataId >= 2_000_000)
            return _gameData.GetExcelSheet<EObjName>()?.GetRowOrDefault(dataId)?.Singular.ExtractText() ?? string.Empty;

        return _gameData.GetExcelSheet<ENpcResident>()?.GetRowOrDefault(dataId)?.Singular.ExtractText() ?? string.Empty;
    }

    private ILookup<uint, Level> BuildLevelIndex()
    {
        ExcelSheet<Level>? levels = _gameData.GetExcelSheet<Level>();
        if (levels == null)
            return Enumerable.Empty<Level>().ToLookup(_ => 0u);

        return levels
            .Where(x => x.Object.RowId != 0 && x.Territory.RowId != 0)
            .ToLookup(x => x.Object.RowId);
    }
}
