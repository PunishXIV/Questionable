using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Lumina.Text.ReadOnly;
using Sheets = Lumina.Excel.Sheets;
namespace Questionable.Windows.Utils;

[RegisterSingleton]
internal unsafe sealed class RedoUtil
{
    internal readonly Dictionary<Sheets.QuestRedoChapterUI, RedoCache> Chapters = [];
    private readonly GameGuiAdapter _gameGui;
    private readonly QuestFunctions _questFunctions;
    private readonly QuestRegistry _questRegistry;
    private readonly ILogger<RedoUtil> _logger;
    private Domain.Quest? _unlockQuest;
    private bool _warned;
    internal Domain.Quest? UnlockQuest
    {
        get
        {
            if (_unlockQuest == null && !_questRegistry.TryGetQuest(new QuestId(3759), out _unlockQuest))
            {
                if (EzThrottler.Throttle("RedoUtil.UnlockQuest"))
                {
                    _logger.LogWarning("UnlockQuest could not be set, retrying on next frame");
                }
                _warned = true;
                return null;
            }
            if (_warned)
            {
                _logger.LogDebug("UnlockQuest is now set");
                _warned = false;
            }
            return _unlockQuest;
        }
    }
    internal bool IsLocked
    {
        get
        {
            var quest = UnlockQuest;
            return quest == null || !_questFunctions.IsQuestComplete(quest.Id);
        }
    }

    public RedoUtil(GameGuiAdapter gameGui, QuestRegistry questRegistry, QuestFunctions questFunctions, ILogger<RedoUtil> logger)
    {
        _gameGui = gameGui;
        _questFunctions = questFunctions;
        _questRegistry = questRegistry;
        _logger = logger;
        Chapters = [];
        Generate();
    }

    private Stopwatch Generate()
    {
        Stopwatch watch = Stopwatch.StartNew();
        var chapterUi = GenericHelpers.GetSheet<Sheets.QuestRedoChapterUI>();
        foreach (Sheets.QuestRedo redo in GenericHelpers.GetSheet<Sheets.QuestRedo>())
        {
            if (redo.Chapter.RowId == 0)
                continue;
            var chapter = chapterUi.GetRow(redo.Chapter.RowId);
            if (!Chapters.TryGetValue(chapter, out RedoCache? cache))
                cache = new(chapter, new());
            foreach (Sheets.QuestRedo.QuestRedoParamStruct quest in redo.QuestRedoParam)
            {
                if (quest.Quest.RowId != 0)
                    cache.Quests.Add(quest.Quest.Value);
            }
            Chapters[chapter] = cache;
        }

        watch.Stop();
        return watch;
    }

    public RedoIndex GetChapter(ushort questId)
    {
        ReadOnlySeString name = (ReadOnlySeString)"";
        int index = -1;
        (QuestRedoChapterUI chapter, RedoCache cache) = Chapters.FirstOrDefault(entry => entry.Value.Quests.Any(q => (ushort)q.RowId == questId));
        if (cache != null)
        {
            name = cache.Chapter.ChapterName;
            index = cache.Quests.FindIndex(q => (ushort)q.RowId == questId);
            if (name.ByteLength == 0 || index == -1)
                return new(cache.Chapter, -1);
        }
        return new(chapter, index);
    }

    // While NG+ is active this sends 0, which turns it off; callers then send the chapter again.
    internal void SendCommand(QuestRedoChapterUI? questRedoChapter = null)
    {
        int chapterIndex = IsActive() ? 0 : (int)(questRedoChapter?.RowId ?? 0);
        if (!IsLocked)
            GameMain.ExecuteCommand((int)GameCommand.QuestRedo, chapterIndex);
        else
            _logger.LogWarning("Cowardly refusing to execute QuestRedo, UnlockQuest may not be complete");
    }

    internal bool IsActive() => TryGetActiveChapter(out var _);

    internal bool TryGetActiveChapter(out QuestRedoChapterUI? chapter)
    {
        if (GameQuestState.ReadRedoHud(_gameGui, 44) is { } chapterId)
        {
            chapter = Chapters.Where(kvp => kvp.Key.RowId == chapterId).Select(kvp => kvp.Value.Chapter).FirstOrDefault();
            return true;
        }
        chapter = null;
        return false;
    }
}

internal sealed record RedoCache(Sheets.QuestRedoChapterUI Chapter, List<Sheets.Quest> Quests);
