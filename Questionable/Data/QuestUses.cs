using Lumina.Data;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Quest = Lumina.Excel.Sheets.Quest;

namespace Questionable.Data;

[RegisterSingleton]
internal sealed class QuestUses(QuestGameData gameData)
{
    private const uint FirstKeyItem = 2_000_000;

    private static readonly string[] TargetNames = ["ACTOR", "EOBJECT", "ENEMY", "BNPC", "EOBJ"];
    private static readonly string[] ItemNames = ["ITEM", "EVENTITEM", "RITEM"];

    private readonly Dictionary<ushort, IReadOnlyList<Use>> _cache = [];
    private readonly Lock _lock = new();
    private Dictionary<string, EEmote>? _emotes;

    internal IReadOnlyList<Use> For(ushort questId)
    {
        using Lock.Scope scope = _lock.EnterScope();
        if (_cache.TryGetValue(questId, out IReadOnlyList<Use>? known))
            return known;

        Quest? quest = gameData.GameData.GetExcelSheet<Quest>()?.GetRowOrDefault(0x10000u + questId);
        return _cache[questId] = quest is { } row ? Read(row) : [];
    }

    internal IReadOnlyList<uint> Enemies(ushort questId, IEnumerable<uint> listeners)
    {
        if (gameData.Quests.GetRowOrDefault(0x10000u + questId) is not { } quest)
            return [];

        Dictionary<uint, uint> enemies = [];
        foreach ((string name, uint value) in QuestSymbols.From(quest).All)
        {
            if (QuestSymbols.IsEnemySymbol(name) && value != 0)
                enemies[value] = gameData.FindLevel(value) is { Type: 9, Object.RowId: > 0 } level ? level.Object.RowId : value;
        }

        return Enemies(listeners, enemies);
    }

    // The sheet lists an enemy by its Level row or by its own id, whichever the quest's symbol holds.
    internal static IReadOnlyList<uint> Enemies(IEnumerable<uint> listeners, IReadOnlyDictionary<uint, uint> known)
    {
        HashSet<uint> ids = [.. known.Values];
        return [.. listeners.Where(x => known.ContainsKey(x) || ids.Contains(x)).Select(x => known.GetValueOrDefault(x, x)).Distinct()];
    }

    private IReadOnlyList<Use> Read(Quest quest)
    {
        IReadOnlyDictionary<string, uint> symbols = QuestSymbols.From(quest).All;
        Dictionary<string, string> texts = Texts(quest);
        LuaProto? script = gameData.LoadScript(quest, out _);
        QuestFacts facts = new(
            [.. quest.QuestListenerParams.Select(x => (x.Listener, x.ActorSpawnSeq, x.QuestUInt8A))],
            symbols,
            Todos(quest, texts),
            texts,
            Functions(script, symbols, texts),
            script == null ? [] : UsableItems.Read(script, QuestSymbols.From(quest)));

        return Read(facts, FindEmote, IsGroundItem);
    }

    internal static IReadOnlyList<Use> Read(QuestFacts facts, Func<string, EEmote?> emote, Func<uint, bool> ground)
    {
        List<Use> uses = [];
        foreach (var target in facts.Listeners
                     .Where(x => x.Listener is > 0 and < StageTargets.FirstTrigger or StageTargets.NoTarget)
                     .GroupBy(x => (x.Sequence, x.Listener)))
        {
            EUse kind = Kind(target.Select(x => x.Code));
            if (kind == EUse.Talk)
                continue;

            (byte sequence, uint dataId) = target.Key;
            HashSet<string> names =
            [
                .. facts.Symbols.Where(x => x.Value == dataId && TargetNames.Any(y => x.Key.StartsWith(y, StringComparison.Ordinal)))
                    .Select(x => x.Key),
            ];
            HashSet<string> near = [.. facts.Functions.Where(x => x.Overlaps(names)).SelectMany(x => x)];
            List<string> todos = [.. facts.Todos.Where(x => x.Sequence == sequence).Select(x => x.Text)];

            Use use = new(sequence, dataId, kind);
            switch (kind)
            {
                case EUse.Item:
                    uint item = Only(Values(facts.Symbols, near, IsItem)) ?? Only(Values(facts.Symbols, facts.Symbols.Keys, IsItem)) ??
                                Usable(facts, sequence, dataId) ?? 0;
                    use = use with { ItemId = item, Ground = item != 0 && ground(item) };
                    break;

                case EUse.Action:
                    uint? action = Only(Values(facts.Symbols, near, IsAction)) ?? Only(Values(facts.Symbols, facts.Symbols.Keys, IsAction));
                    if (action is { } id && Enum.IsDefined((EAction)id))
                        use = use with { Action = (EAction)id };
                    break;

                case EUse.Emote when dataId == StageTargets.NoTarget:
                    if (Only(Values(facts.Symbols, facts.Symbols.Keys, IsEmote)) is { } own && Enum.IsDefined((EEmote)own))
                        use = use with { Emote = (EEmote)own };
                    break;

                case EUse.Emote:
                    List<EEmote> emotes = [.. todos.SelectMany(x => EmotesIn(x, emote)).Distinct().Take(2)];
                    if (emotes.Count == 1)
                        use = use with { Emote = emotes[0] };
                    break;

                case EUse.Say:
                    use = use with { SayKey = SayKey(todos, facts.Texts, near) };
                    break;
            }

            uses.Add(use);
        }

        return uses;
    }

    // Lumina calls the column QuestUInt8A; it is what the player does with the target (1 = talk).
    internal static EUse Kind(IEnumerable<byte> codes)
    {
        HashSet<byte> all = [.. codes];
        return all.Contains(8) ? EUse.Item
            : all.Contains(2) ? EUse.Emote
            : all.Contains(18) ? EUse.Action
            : all.Contains(23) ? EUse.Say
            : EUse.Talk;
    }

    internal static uint? Only(IEnumerable<uint> values)
    {
        List<uint> distinct = [.. values.Where(x => x != 0).Distinct().Take(2)];
        return distinct.Count == 1 ? distinct[0] : null;
    }

    internal static IEnumerable<string> Quoted(string text)
    {
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (start < 0 && c is '“' or '"')
                start = i + 1;
            else if (start >= 0 && c is '”' or '"')
            {
                yield return text[start..i];
                start = -1;
            }
        }
    }

    private static IEnumerable<uint> Values(IReadOnlyDictionary<string, uint> symbols, IEnumerable<string> names,
        Func<string, uint, bool> wanted) =>
        names.Where(x => symbols.TryGetValue(x, out uint value) && wanted(x, value)).Select(x => symbols[x]);

    private static bool IsItem(string name, uint value) =>
        value >= FirstKeyItem && ItemNames.Any(x => name.StartsWith(x, StringComparison.Ordinal));

    private static uint? Usable(QuestFacts facts, byte stage, uint target)
    {
        UsableItems.Pair[] here = [.. facts.Usable.Where(x => x.Stage == stage)];
        return Only(here.Where(x => x.Target == target).Select(x => x.ItemId)) ?? Only(here.Select(x => x.ItemId));
    }

    private static bool IsEmote(string name, uint _) =>
        name.StartsWith("EMOTE", StringComparison.Ordinal) && name.AsSpan(5).IndexOfAnyExceptInRange('0', '9') < 0;

    // ACTION_TIMELINE_... symbols are animations, not actions.
    private static bool IsAction(string name, uint _) =>
        name.StartsWith("ACTION", StringComparison.Ordinal) && name.AsSpan(6).TrimStart('_').IndexOfAnyExceptInRange('0', '9') < 0;

    private static IEnumerable<EEmote> EmotesIn(string todo, Func<string, EEmote?> emote)
    {
        foreach (string word in todo.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length >= 2 && word[0] == '/' && emote(word.TrimEnd('.', ',', '!', '?')) is { } found)
                yield return found;
        }
    }

    // The line is typed in the client's language, so only a key will do; two keys can share their English text.
    private static string? SayKey(List<string> todos, IReadOnlyDictionary<string, string> texts, HashSet<string> near)
    {
        List<string> phrases = [.. todos.SelectMany(Quoted).Select(x => x.Trim())];
        List<string> keys =
        [
            .. texts.Where(x => !x.Key.Contains("_TODO_", StringComparison.Ordinal) &&
                                phrases.Exists(y => y.Length > 0 && string.Equals(x.Value.Trim(), y, StringComparison.OrdinalIgnoreCase)))
                .Select(x => x.Key),
        ];
        if (keys.Count > 1)
            keys = [.. keys.Where(near.Contains)];
        return keys.Count == 1 ? keys[0] : null;
    }

    private Dictionary<string, string> Texts(Quest quest)
    {
        string id = quest.Id.ExtractText();
        int underscore = id.LastIndexOf('_');
        if (underscore < 0 || underscore + 4 > id.Length)
            return [];

        ExcelSheet<QuestDialogueText>? sheet;
        try
        {
            // English whatever the client: the emote commands and quoted lines are matched as text.
            sheet = gameData.GameData.Excel.GetSheet<QuestDialogueText>(Language.English,
                $"quest/{id.Substring(underscore + 1, 3)}/{id}");
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return [];
        }

        Dictionary<string, string> texts = new(StringComparer.Ordinal);
        if (sheet != null)
        {
            foreach (QuestDialogueText row in sheet)
                texts[row.Key.ExtractText()] = row.Value.ExtractText();
        }

        return texts;
    }

    private static List<(byte Sequence, string Text)> Todos(Quest quest, Dictionary<string, string> texts)
    {
        Dictionary<int, string> byIndex = [];
        foreach ((string key, string value) in texts)
        {
            int marker = key.IndexOf("_TODO_", StringComparison.Ordinal);
            if (marker >= 0 && int.TryParse(key[(marker + "_TODO_".Length)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                byIndex[index] = value;
        }

        List<(byte, string)> todos = [];
        for (int i = 0; i < quest.TodoParams.Count; i++)
        {
            if (byIndex.TryGetValue(i, out string? text))
                todos.Add((quest.TodoParams[i].ToDoCompleteSeq, text));
        }

        return todos;
    }

    private static List<IReadOnlySet<string>> Functions(LuaProto? script, IReadOnlyDictionary<string, uint> symbols,
        Dictionary<string, string> texts)
    {
        List<IReadOnlySet<string>> functions = [];
        if (script == null)
            return functions;

        Stack<LuaProto> open = new([script]);
        while (open.TryPop(out LuaProto? function))
        {
            HashSet<string> named = [.. function.Constants.OfType<string>().Where(x => symbols.ContainsKey(x) || texts.ContainsKey(x))];
            if (named.Count > 0)
                functions.Add(named);
            foreach (LuaProto inner in function.Protos)
                open.Push(inner);
        }

        return functions;
    }

    private EEmote? FindEmote(string command)
    {
        if (_emotes == null)
        {
            _emotes = new Dictionary<string, EEmote>(StringComparer.OrdinalIgnoreCase);
            ExcelSheet<TextCommand>? commands = gameData.GameData.GetExcelSheet<TextCommand>(Language.English);
            ExcelSheet<Emote>? emotes = gameData.GameData.GetExcelSheet<Emote>(Language.English);
            foreach (Emote emote in emotes?.AsEnumerable() ?? [])
            {
                if (emote.RowId == 0 || !Enum.IsDefined((EEmote)emote.RowId) ||
                    commands?.GetRowOrDefault(emote.TextCommand.RowId) is not { } row)
                    continue;

                foreach (string text in new[] { row.Command, row.ShortCommand, row.Alias, row.ShortAlias }
                             .Select(x => x.ExtractText()).Where(x => x.Length > 1))
                    _emotes[text] = (EEmote)emote.RowId;
            }
        }

        return _emotes.TryGetValue(command, out EEmote found) ? found : null;
    }

    private bool IsGroundItem(uint itemId) =>
        gameData.GameData.GetExcelSheet<EventItem>()?.GetRowOrDefault(itemId)?.Action.ValueNullable?.TargetArea == true;
}

internal enum EUse
{
    Talk,
    Item,
    Emote,
    Action,
    Say,
}

internal readonly record struct Use(byte Sequence, uint DataId, EUse Kind)
{
    public uint ItemId { get; init; }
    public bool Ground { get; init; }
    public EEmote? Emote { get; init; }
    public EAction? Action { get; init; }
    public string? SayKey { get; init; }

    public bool Known => Kind switch
    {
        EUse.Item => ItemId != 0,
        EUse.Emote => Emote != null,
        EUse.Action => Action != null,
        EUse.Say => SayKey != null,
        _ => true,
    };
}

internal sealed record QuestFacts(
    IReadOnlyList<(uint Listener, byte Sequence, byte Code)> Listeners,
    IReadOnlyDictionary<string, uint> Symbols,
    IReadOnlyList<(byte Sequence, string Text)> Todos,
    IReadOnlyDictionary<string, string> Texts,
    IReadOnlyList<IReadOnlySet<string>> Functions,
    IReadOnlyList<UsableItems.Pair> Usable);
