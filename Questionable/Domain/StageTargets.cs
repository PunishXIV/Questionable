using System.Collections.Concurrent;
using ECommons.ExcelServices;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;
using Questionable.Controller.Steps.Interactions;
using ExcelAetheryte = Lumina.Excel.Sheets.Aetheryte;
using ExcelQuest = Lumina.Excel.Sheets.Quest;

namespace Questionable.Domain;

[RegisterSingleton]
internal sealed class StageTargets(QuestGameData gameData, QuestUses uses)
{
    internal const uint FirstTrigger = 5_000_000;
    private const uint FirstNpc = 1_000_000;
    private const uint FirstObject = 2_000_000;
    private const uint FirstLevel = 3_000_000;
    private const byte Bystander = 255;
    private const byte EnterArea = 10;
    private const byte Kill = 5;
    private const byte KillAny = 9;
    private const byte ItemOn = 8;
    internal const int WeakHealth = 50;
    private const float AmbushSize = 15;
    internal const uint NoTarget = 5_010_000;
    private const uint ZoneEntered = 5_020_000;
    private const uint JobItem = 100;
    private const int MaxFlags = 8;
    private const uint RaidContent = 5;
    private const int DeliveryCount = 6;
    private const uint AnyZone = 1;
    private const uint AllClasses = 1;
    private const uint AllCrafters = 33;
    private const uint CosmicExploration = 60; // TerritoryIntendedUse
    private const float WalkStart = 5;
    private const float MarkerRange = 10;
    // Another floor lies above or below the marker, and any height would lead there.
    private static readonly HashSet<ushort> OtherLevelFights = [958, 1033, 2130];
    private const float ObjectReach = 2;

    private readonly LedWalks _walks = new(gameData);
    private readonly ConcurrentDictionary<ushort, QuestScriptAnalysis> _scripts = [];
    private readonly ConcurrentDictionary<ushort, ProgressBits?> _bits = [];
    private readonly ConcurrentDictionary<ushort, RandomTargets?> _random = [];
    private readonly ConcurrentDictionary<ushort, IReadOnlyList<StageItem>> _handIns = [];
    private readonly ConcurrentDictionary<ushort, IReadOnlyList<UsableItems.Pair>> _worn = [];
    private readonly Lazy<HashSet<uint>> _craftable = new(() =>
        [.. gameData.GameData.GetExcelSheet<Recipe>()!.Select(x => x.ItemResult.RowId).Where(x => x != 0)]);
    private readonly Lazy<HashSet<uint>> _fish = new(() =>
        [.. gameData.GameData.GetExcelSheet<FishParameter>()!.Select(x => x.Item.RowId),
            .. gameData.GameData.GetExcelSheet<SpearfishingItem>()!.Select(x => x.Item.RowId)]);
    private readonly Lazy<HashSet<uint>> _gathered = new(() =>
        [.. gameData.GameData.GetExcelSheet<GatheringItem>()!.Select(x => x.Item.RowId)]);

    internal readonly record struct Listener(byte Stage, byte Todo, uint Id, byte Use);

    internal readonly record struct StageItem(byte Stage, uint NpcId, uint ItemId, int Count, bool HighQuality)
    {
        // Empty means any materia.
        public IReadOnlyList<(uint Row, byte Grade)>? Materia { get; init; }
        public EExtendedClassJob? Job { get; init; }
        public bool Gather { get; init; }
        public ushort Collectability { get; init; }
        public bool Delivery { get; init; }
    }

    internal readonly record struct Marker(byte Stage, uint Id, uint TerritoryId, Vector3 Position);

    private readonly Lazy<Dictionary<uint, (uint Duty, uint TerritoryId)>> _duties = new(() => gameData.GameData.GetExcelSheet<ContentFinderCondition>()!
        .Where(x => x is { ContentLinkType: 1, Content.RowId: not 0 })
        .GroupBy(x => x.Content.RowId)
        .ToDictionary(x => x.Key, x => (x.First().RowId, x.First().TerritoryType.RowId)));

    private readonly Lazy<ILookup<uint, SpecialShop>> _shops = new(() =>
        gameData.GameData.GetExcelSheet<SpecialShop>()!
            .SelectMany(x => x.Item.SelectMany(y => y.ReceiveItems).Select(y => y.Item.RowId).Where(y => y != 0).Distinct().Select(y => (Item: y, Shop: x)))
            .ToLookup(x => x.Item, x => x.Shop));
    private readonly Lazy<HashSet<uint>> _tomestones = new(() =>
        [.. gameData.GameData.GetExcelSheet<TomestonesItem>()!.Select(x => x.Tomestones.RowId).Where(x => x != 0)]);

    private readonly Lazy<HashSet<uint>> _dutySupport = new(() =>
        [.. gameData.GameData.GetExcelSheet<DawnContent>()!.Where(x => x.RowId > 0 && x.Content.RowId != 0).Select(x => x.Content.RowId)]);

    // Written paths leave higher duties to the player unless Duty Support can do them.
    internal bool Automatic(uint duty) => _dutySupport.Value.Contains(duty) ||
        gameData.GameData.GetExcelSheet<ContentFinderCondition>()!.GetRowOrDefault(duty) is { } row &&
        row.ClassJobLevelRequired <= (row.ContentType.RowId == RaidContent ? 50 : 60);

    // A quest that is done on accept has no later stage.
    internal IReadOnlyList<byte> Stages(ushort questId)
    {
        if (gameData.Quests.GetRowOrDefault(0x10000u + questId) is not { } quest)
            return [];

        byte[] later = [.. quest.QuestListenerParams.Where(x => x.Listener != 0).Select(x => x.ActorSpawnSeq)
            .Concat(quest.TodoParams.Select(x => x.ToDoCompleteSeq)).Where(x => x != 0).Distinct().Order()];
        return later.Length == 0 ? [0] : [0, .. later.Where(x => x != 255), 255];
    }

    // Duties, battles and items to bring that QST can't get need a path.
    internal bool NeedsPath(ushort questId)
    {
        if (gameData.Quests.GetRowOrDefault(0x10000u + questId) is not { } quest)
            return true;

        IReadOnlyDictionary<string, uint> symbols = QuestSymbols.From(quest).All;
        if (symbols.Keys.Any(x => x.StartsWith("QUESTBATTLE", StringComparison.Ordinal) || x.StartsWith("INSTANCEDUNGEON", StringComparison.Ordinal)))
            return true;

        IReadOnlyList<StageItem> handIns = HandInsOf(questId, quest);
        return handIns.Any(x => SourceOf(x) == null) || SupplyOf(quest).Any(x => handIns.All(y => y.ItemId != x.Item.RowId)) ||
            symbols.Any(x => x.Key.StartsWith("RITEM", StringComparison.Ordinal) && handIns.All(y => y.ItemId != x.Value));
    }

    internal IEnumerable<StageItem> MeldsFor(ushort questId, byte stage) =>
        gameData.Quests.GetRowOrDefault(0x10000u + questId) is { } quest ? HandInsOf(questId, quest).Where(x => x.Stage == stage && x.Materia != null) : [];

    internal Vector3? SpotOf(uint dataId, uint territoryId) => gameData.LevelSpot(dataId, territoryId);

    internal bool HasAmbush(ushort questId, byte stage) =>
        gameData.Quests.GetRowOrDefault(0x10000u + questId) is { } quest && HasAmbush(quest, stage);

    private static bool HasAmbush(ExcelQuest quest, byte stage) => IsAmbush([.. ListenersOf(quest).Where(x => x.Stage == stage && x.Id != 0)]);

    internal IReadOnlyList<StageTarget> For(ushort questId, byte stage)
    {
        if (gameData.Quests.GetRowOrDefault(0x10000u + questId) is not { } quest)
            return [];

        IReadOnlyList<StageTarget> found = [.. StageOf(questId, quest, stage).Select(x => x.Spawn == EEnemySpawnType.AutoOnEnterArea
            ? x with { Position = AreaSpot(x.Position, AreasOf(quest, stage, x.TerritoryId)) } : x)];
        if (found.Count == 0)
            return found;
        if (!OtherLevelFights.Contains(questId))
            found = [.. found.Select(x => x.Spawn == EEnemySpawnType.OverworldEnemies ? x with { Range = MarkerRange } : x)];
        if (quest.ClassJobCategory0.RowId != AllCrafters)
            return IsBackAtBase(questId, quest, stage, found[0]) ? [StellarReturn(found[0].TerritoryId), .. found] : found;
        if (found.Any(x => x.Type == EInteractionType.Combat))
            return [CombatJob(found[0].TerritoryId), .. found];
        // Crafting right after the fight gets the crafter killed by the enemies there (1503).
        return found.Any(x => x.Type == EInteractionType.Craft) && found[^1] is { Type: EInteractionType.CompleteQuest } handIn &&
               Stages(questId).Any(x => x < stage && StageOf(questId, quest, x).Any(y => y.Type == EInteractionType.Combat))
            ? [Approach(handIn), .. found] : found;
    }

    // Stellar Return goes to the base, where these quests start; 5484 is handed in far away from it.
    private bool IsBackAtBase(ushort questId, ExcelQuest quest, byte stage, StageTarget target) =>
        quest.IssuerLocation.ValueNullable is { } start && start.Territory.RowId == target.TerritoryId &&
        start.Territory.ValueNullable?.TerritoryIntendedUse.RowId == CosmicExploration &&
        Stages(questId).Where(x => x < stage).Select(x => StageOf(questId, quest, x)).LastOrDefault() is [.., var last] &&
        last.TerritoryId == target.TerritoryId &&
        Vector3.Distance(last.Position, target.Position) - Vector3.Distance(new(start.X, start.Y, start.Z), target.Position) > (stage == 255 ? 300 : 500);

    private static StageTarget StellarReturn(uint territoryId) => new(EInteractionType.Action, 0, territoryId, default)
    {
        Setup = new(EInteractionType.Action, null, null, territoryId) { Action = EAction.DutyAction1 },
    };

    private static StageTarget CombatJob(uint territoryId) => new(EInteractionType.SwitchClass, 0, territoryId, default)
    {
        Setup = new(EInteractionType.SwitchClass, null, null, territoryId) { TargetClass = EExtendedClassJob.ConfiguredCombatJob },
    };

    private static StageTarget Approach(StageTarget target) => new(EInteractionType.WalkTo, 0, target.TerritoryId, default)
    {
        Setup = new(EInteractionType.WalkTo, null, target.Position, target.TerritoryId) { StopDistance = 4 },
    };

    private IReadOnlyList<StageTarget> StageOf(ushort questId, ExcelQuest quest, byte stage)
    {
        if (HasTrialLeve(quest) && quest.TodoParams.Where(x => x.ToDoCompleteSeq == stage).SelectMany(x => x.ToDoLocation).Select(x => x.ValueNullable)
                .FirstOrDefault(x => x is { Territory.RowId: > 0, Object.RowId: 0 }) is { } leve)
            return [new(EInteractionType.Instruction, 0, leve.Territory.RowId, new(leve.X, leve.Y, leve.Z))];

        if (stage is not (0 or 255) && LedStage(questId, quest, stage) is { Count: > 0 } led)
            return [.. Setup(questId, quest, stage, led[0].TerritoryId), .. led];

        IReadOnlyList<StageItem> items = ToGet(stage, HandInsOf(questId, quest), x => SourceOf(x) != null);
        if (stage is not (0 or 255) && items.Count == 0 && RandomOf(questId, quest)?.Covers(stage) != true &&
            Ambushes(stage, ListenersOf(quest), SpawnsOf(quest)) is [var first, ..] ambushes)
            return [.. Setup(questId, quest, stage, first.TerritoryId), .. ambushes];
        IReadOnlyList<StageTarget> hunts = stage is not (0 or 255) && items.Count == 0 && RandomOf(questId, quest)?.Covers(stage) != true
            ? Hunts(stage, ListenersOf(quest), todo => PlacesOf(quest, stage, todo), x => BitsOf(questId, quest)?.KillsOf(stage, x)) : [];
        if (hunts.Count > 0 && OnlyKills(stage, ListenersOf(quest)))
            return [.. Setup(questId, quest, stage, hunts[0].TerritoryId), .. hunts];

        IReadOnlyList<StageTarget> found = hunts.Count == 0 ? Targets(questId, quest, stage, items)
            : Listed(questId, quest, stage, [], KillTodos(stage, ListenersOf(quest))) is { Count: > 0 } others ? [.. hunts, .. others] : [];
        if (AreaTodo(stage, ListenersOf(quest)) is { } todo)
        {
            if (found is [{ Type: EInteractionType.Interact } person])
                found = [person with { InArea = true }];
            else if (found.Count == 0 && PlacesOf(quest, stage, todo).Where(x => x.Id == 0).ToArray() is [var area])
            {
                (Vector3 Center, float Radius)[] areas = AreasOf(quest, stage, area.TerritoryId);
                return [new(EInteractionType.WalkTo, 0, area.TerritoryId, AreaSpot(area.Position, areas)) { Todo = todo, InArea = areas.Length == 0 }];
            }
        }

        if (found.Count == 0)
            return found;

        found = Counted(Receivers(found, items), todo => todo < quest.TodoParams.Count ? quest.TodoParams[todo].ToDoQty : 0,
            target => BitsOf(questId, quest)?.Of(stage, target));
        if (RandomOf(questId, quest) is { } random)
            found = Rolled([.. found.Select(x => x with { Rolls = random.Of(stage, x.DataId), Spare = x.Spare && random.PicksIn(stage) == 0 })], random.PicksIn(stage),
                todo => todo < quest.TodoParams.Count ? quest.TodoParams[todo].ToDoQty : 0);
        // Crafters get their materials from the stage's other NPC first (3103, 3105).
        IEnumerable<StageTarget> suppliers = items.Any(x => x.Job == EExtendedClassJob.DoH)
            ? Listed(questId, quest, stage, []).Where(x => found.All(y => y.DataId != x.DataId)).Select(Supplier) : [];
        uint zone = found[0].TerritoryId;
        return
        [
            .. Setup(questId, quest, stage, zone), .. stage == 0 ? FirstGear(quest, zone) : [], .. suppliers, .. GatheringGear(quest, items, zone),
            .. items.Select(x => Get(x, SourceOf(x)!.Value, zone, ShopOf(x))),
            .. AmbushesBy(questId, quest, stage, found),
            .. HasAmbush(quest, stage) ? found.Select(x => x with { Ambush = true }) : found,
        ];
    }

    private IEnumerable<StageTarget> AmbushesBy(ushort questId, ExcelQuest quest, byte stage, IReadOnlyList<StageTarget> targets)
    {
        Listener[] here = [.. ListenersOf(quest).Where(x => x.Stage == stage && x.Id != 0)];
        IReadOnlyList<uint> enemies = IsAmbush(here) ? uses.Enemies(questId, here.Select(x => x.Id)) : [];
        if (enemies.Count == 0)
            return [];

        uint zone = targets[0].TerritoryId;
        return AreasOf(quest, stage, zone)
            .Select(x => (Area: x, Near: targets.MinBy(y => FlatDistance(x.Center, y.Position))))
            .Where(x => CanMiss(x.Area.Center, x.Area.Radius, x.Near))
            .Select(x => new StageTarget(EInteractionType.Combat, 0, zone, x.Area.Center) { Spawn = EEnemySpawnType.AutoOnEnterArea, Enemies = enemies, Rolls = x.Near.Rolls })
            .Select(x => x with { Setup = x.ToStep() });
    }

    private (Vector3 Center, float Radius)[] AreasOf(ExcelQuest quest, byte stage, uint zone) =>
        [.. quest.QuestListenerParams.Where(x => x.ActorSpawnSeq == stage && x.Listener == FirstTrigger && x.QuestUInt8A == EnterArea).Select(x => x.ConditionValue).Distinct()
            .Select(x => gameData.RoundArea(x, zone)).OfType<(Vector3 Center, float Radius)>()];

    // The quest marker is often outside the area, and then the enemies never come (5049).
    internal static Vector3 AreaSpot(Vector3 marker, (Vector3 Center, float Radius)[] areas) =>
        areas.Length == 0 ? marker : areas.MinBy(x => FlatDistance(x.Center, marker)).Center;

    // The enemies only come while you stand in their area, and the target can be used from outside it (886).
    internal static bool CanMiss(Vector3 center, float radius, StageTarget target)
    {
        float away = FlatDistance(center, target.Position);
        float reach = target.DataId < FirstObject ? StandingSpot.Farthest : ObjectReach;
        return away + reach > radius && away - reach < radius;
    }

    private static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    private IReadOnlyList<StageTarget> LedStage(ushort questId, ExcelQuest quest, byte stage)
    {
        Marker[] markers = [.. Enumerable.Range(0, quest.TodoParams.Count).SelectMany(x => PlacesOf(quest, stage, (byte)x))];
        return markers.Select(x => x.TerritoryId).Distinct().ToArray() is [var zone]
            ? Led(stage, ListenersOf(quest), markers, [.. _walks.Of(questId, quest, zone)], x => gameData.LevelSpot(x, zone)) : [];
    }

    internal static IReadOnlyList<StageTarget> Led(byte stage, IReadOnlyList<Listener> listeners, IReadOnlyList<Marker> markers,
        IReadOnlyList<LedWalks.Walk> walks, Func<uint, Vector3?> spotOf)
    {
        // Whoever stands in the goal area can lead the next stage's walk (4885).
        Marker[] areas = [.. markers.Where(x => x.Id is 0 or FirstTrigger)];
        var starts = markers.Where(x => x.Id is >= FirstNpc and < FirstObject && !areas.Any(y => Vector2.Distance(new(x.Position.X, x.Position.Z), new(y.Position.X, y.Position.Z)) < WalkStart))
            .SelectMany(x => walks.Select(y => (Leader: x, Walk: y, Gap: Vector3.Distance(x.Position, y.Start)))).Where(x => x.Gap < WalkStart).OrderBy(x => x.Gap);
        if (starts.Take(1).ToArray() is not [var (leader, walk, _)])
            return [];

        Listener[] wanted = [.. listeners.Where(x => x.Stage == stage && x.Todo != Bystander)];
        StageTarget[] ends =
        [
            .. wanted.Where(x => x is { Id: >= FirstNpc and < FirstLevel, Use: 1 }).Select(x => x.Id).Distinct()
                .Select(x => (Id: x, Spot: markers.Where(y => y.Id == x).Select(y => (Vector3?)y.Position).FirstOrDefault() ?? spotOf(x)))
                .Where(x => x.Spot is { } spot && Vector3.Distance(spot, walk.Start) >= WalkStart)
                .Select(x => new StageTarget(EInteractionType.Interact, x.Id, leader.TerritoryId, x.Spot!.Value)),
        ];
        // The goal area can be smaller than the distance QST talks from (4110).
        if (ends.Length <= 1 && wanted.Any(x => x is { Id: FirstTrigger, Use: EnterArea }) && (ends is [var person] ? person.Position : walk.Goal) is { } goal)
        {
            // Whoever walks along has no marker at the goal (4387).
            if (ends.Length == 0)
                ends = [.. walk.Companions.Where(x => wanted.Any(y => y.Id == x)).Take(1).Select(x => new StageTarget(EInteractionType.Interact, x, leader.TerritoryId, goal))];
            ends = [new(EInteractionType.WalkTo, 0, leader.TerritoryId, goal), .. ends];
        }

        if (ends.Length == 0 || ends.Count(x => x.DataId != 0) > 1)
            return [];

        return
        [
            new(EInteractionType.Interact, 0, leader.TerritoryId, default) { Setup = new(EInteractionType.Interact, leader.Id, leader.Position, leader.TerritoryId) },
            new(EInteractionType.WalkTo, 0, leader.TerritoryId, default)
            {
                Setup = new(EInteractionType.WalkTo, leader.Id, walk.End, leader.TerritoryId) { StopDistance = 5, Mount = false },
            },
            .. ends,
        ];
    }

    private IReadOnlyList<StageTarget> Targets(ushort questId, ExcelQuest quest, byte stage, IReadOnlyList<StageItem> items)
    {
        if (stage == 0 || (stage == 255 && quest.TargetEnd.RowId == quest.IssuerStart.RowId))
        {
            if (quest.IssuerStart.RowId == 0 || quest.IssuerLocation.ValueNullable is not { Territory.RowId: > 0 } start)
                return [];

            StageTarget giver = new(stage == 0 ? EInteractionType.AcceptQuest : EInteractionType.CompleteQuest, quest.IssuerStart.RowId,
                start.Territory.RowId, new(start.X, start.Y, start.Z));
            Use use = stage == 0 ? default : UseOf(questId, stage, giver.DataId);
            return [use.Known && ListenersOf(quest).Any(x => x.Stage == stage && x.Id == giver.DataId && x.Todo != Bystander) ? giver.With(use) : giver];
        }

        IReadOnlyList<StageTarget> found = Listed(questId, quest, stage, []);
        // Someone listed next to the NPC who takes the items can stand in several places (4607).
        return found.Count > 0 || items.Count == 0 ? found : Listed(questId, quest, stage, items);
    }

    private IReadOnlyList<StageTarget> Listed(ushort questId, ExcelQuest quest, byte stage, IReadOnlyList<StageItem> items, byte[]? without = null)
    {
        Marker[] markers =
        [
            .. quest.TodoParams.Where((x, i) => x.ToDoCompleteSeq == stage && without?.Contains((byte)i) != true).SelectMany(x => x.ToDoLocation).Select(x => x.ValueNullable)
                .Where(x => x is { Territory.RowId: > 0 }).Select(x => ToMarker(stage, x!.Value)),
        ];
        // The markers without an object show where to gather (4607).
        if (markers.Any(x => items.Any(y => y.NpcId == x.Id)))
            markers = [.. markers.Where(x => x.Id != 0)];

        // Lumina names these columns wrong: ActorSpawnSeq is the stage, ActorDespawnSeq the to-do, QuestUInt8A what to do.
        if (quest.QuestListenerParams.Any(x => x.ActorSpawnSeq == stage && x.ActorDespawnSeq != Bystander && x.Listener == NoTarget))
        {
            if (UseOf(questId, stage, NoTarget) is { Kind: not EUse.Talk } use)
                return AtSpot(stage, ListenersOf(quest), markers, use) is { } spot ? [spot] : [];
            return DutyOf(quest, markers) is { } duty ? [new(EInteractionType.Duty, 0, 0, default) { Duty = duty, Manual = !Automatic(duty) }] : [];
        }

        IReadOnlyList<Listener> listeners = FromObjects(stage,
            [.. Takers(stage, items, ListenersOf(quest)).Where(x => x.Stage != stage || without?.Contains(x.Todo) != true)], x => BitsOf(questId, quest)?.Of(stage, x));
        uint[] zones = [.. markers.Select(x => x.TerritoryId).Distinct()];
        Func<uint, IReadOnlyList<Marker>> placements = id =>
        {
            Marker[] levels = [.. gameData.LevelsForObject(id).Take(2).Select(x => ToMarker(stage, x))];
            // Objects placed only in the zone's layout have no Level row (1486).
            return levels.Length > 0 || zones is not [var zone] ? levels
                : [.. gameData.LayerPositions(id, zone).Take(2).Select(x => new Marker(stage, id, zone, x))];
        };
        Func<uint, Use> useOf = id => UseOf(questId, stage, id);
        IReadOnlyList<StageTarget> found = Read(stage, quest.TargetEnd.RowId, listeners, markers, placements, useOf,
            x => uses.Enemies(questId, x));
        // One companion without a clear spot would leave the whole stage unread (111).
        if (found.Count == 0 && WithoutCompanions(stage, listeners, id => BitsOf(questId, quest)?.Of(stage, id),
                todo => todo < quest.TodoParams.Count ? quest.TodoParams[todo].ToDoQty : 0) is { Count: > 0 } counted)
            found = Read(stage, quest.TargetEnd.RowId, counted, markers, placements, useOf, x => uses.Enemies(questId, x));

        // For some stages the sheet lists no target, but the quest's script names one.
        return found.Count == 0 && ScriptTarget(questId, quest, stage) is { } target
            ? Read(stage, quest.TargetEnd.RowId, ScriptListeners(stage, target, listeners, useOf(target)), markers, placements, useOf, _ => [])
            : found;
    }

    internal static StageTarget? AtSpot(byte stage, IReadOnlyList<Listener> listeners, IReadOnlyList<Marker> markers, Use use)
    {
        Listener[] here = [.. listeners.Where(x => x.Stage == stage && x.Id != 0)];
        Listener[] wanted = [.. here.Where(x => x.Todo != Bystander)];
        return use.Known && !here.Any(x => IsEnemy(x.Id)) && markers.Distinct().ToArray() is [var spot] &&
               wanted.FirstOrDefault(x => x.Id == NoTarget) is { Id: not 0 } own &&
               // The item goes to someone who also has something to say about it (4322).
               wanted.All(x => x.Id == NoTarget || (use.Kind == EUse.Item && x is { Id: >= FirstNpc and < FirstObject, Use: 1 } && x.Id == spot.Id && x.Todo == own.Todo))
            ? new StageTarget(EInteractionType.Interact, 0, spot.TerritoryId, spot.Position) { Todo = own.Todo }.With(use) : null;
    }

    private Use UseOf(ushort questId, byte stage, uint id) => uses.For(questId).FirstOrDefault(x => x.Sequence == stage && x.DataId == id);

    private static Listener[] ListenersOf(ExcelQuest quest) =>
        [.. quest.QuestListenerParams.Select(x => new Listener(x.ActorSpawnSeq, x.ActorDespawnSeq, x.Listener, x.QuestUInt8A))];

    private Marker[] SpawnsOf(ExcelQuest quest) =>
    [
        .. QuestSymbols.From(quest).All.Where(x => QuestSymbols.IsEnemySymbol(x.Key))
            .OrderBy(x => x.Key.Length).ThenBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => gameData.FindLevel(x.Value)).Where(x => x is { Type: 9 }).Select(x => ToMarker(0, x!.Value)),
    ];

    internal static byte? AreaTodo(byte stage, IReadOnlyList<Listener> listeners) => stage != 255 &&
        listeners.FirstOrDefault(x => x.Stage == stage && x.Id != 0 && x.Todo != Bystander) is { Id: FirstTrigger, Use: EnterArea } area ? area.Todo : null;

    private EInteractionType? SourceOf(StageItem item)
    {
        if (item.Job is null or EExtendedClassJob.DoH && _craftable.Value.Contains(item.ItemId))
            return EInteractionType.Craft;
        if (ShopOf(item) != null)
            return EInteractionType.PurchaseItem;
        // Outside deliveries the game data doesn't say how good a collectable has to be.
        if (!item.Gather || item.HighQuality ||
            (item.Collectability == 0 && gameData.GameData.GetExcelSheet<Item>()!.GetRowOrDefault(item.ItemId) is not { IsCollectable: false }))
            return null;
        return _fish.Value.Contains(item.ItemId) ? EInteractionType.Fish
            : _gathered.Value.Contains(item.ItemId) ? EInteractionType.Gather : null;
    }

    private uint? ShopOf(StageItem item) =>
        item is { Job: null, HighQuality: false } && _shops.Value[item.ItemId].ToArray() is [var shop] &&
        shop.Item.Any(x => x.ReceiveItems.Any(y => y.Item.RowId == item.ItemId) &&
            x.ItemCosts.Any(y => TomestoneShopData.IsTomestoneCost(y.ItemCost.RowId, shop.UseCurrencyType, _tomestones.Value)))
            ? shop.RowId : null;

    internal static StageTarget Get(StageItem item, EInteractionType source, uint territoryId, uint? shop = null)
    {
        QuestStep step = new(source, null, null, territoryId);
        if (item.Job is { } job)
            step.RequiredQuestAcceptedJob = [job];
        if (source == EInteractionType.Craft)
        {
            step.ItemId = item.ItemId;
            step.ItemCount = item.Count;
            step.ItemQuality = item.HighQuality ? EItemQuality.HQ : EItemQuality.Any;
        }
        else if (source == EInteractionType.PurchaseItem)
        {
            step.ItemId = item.ItemId;
            step.ItemCount = item.Count;
            step.PurchaseMenu = new() { ExcelSheet = nameof(SpecialShop), Key = ExcelRef.FromRowId(shop!.Value) };
        }
        else
            step.ItemsToGather = [new GatheredItem { ItemId = item.ItemId, ItemCount = item.Count, Collectability = item.Collectability }];
        if (item.Delivery)
            step.SkipConditions = NotInNewGamePlus();
        return new(source, 0, territoryId, default) { Setup = step };
    }

    // The list can be newer than this client's game.
    internal StageTarget? PickUp(ushort questId)
    {
        if (gameData.Quests.GetRowOrDefault(0x10000u + questId) is not { IssuerLocation.ValueNullable: { } start } quest)
            return null;

        QuestStep step = new(EInteractionType.AcceptQuest, quest.IssuerStart.RowId, new(start.X, start.Y, start.Z), start.Territory.RowId)
        {
            PickUpQuestId = new QuestId(questId),
        };
        return new(EInteractionType.AcceptQuest, 0, start.Territory.RowId, default) { Setup = step };
    }

    internal IEnumerable<StageTarget> Attune(ushort id, bool favored)
    {
        EAetheryteLocation place = (EAetheryteLocation)id;
        if (!Enum.IsDefined(place) || gameData.GameData.GetExcelSheet<ExcelAetheryte>()!.GetRowOrDefault(id) is not { } row)
            return [];

        uint zone = row.Territory.RowId;
        QuestStep[] steps = !row.IsAetheryte ? [new(EInteractionType.AttuneAethernetShard, null, null, zone) { AethernetShard = place }]
            : favored ? [At(EInteractionType.AttuneAetheryte), At(EInteractionType.RegisterFreeOrFavoredAetheryte)]
            : [At(EInteractionType.AttuneAetheryte)];
        return steps.Select(x => new StageTarget(x.InteractionType, 0, zone, default) { Setup = x });

        QuestStep At(EInteractionType type) => new(type, null, null, zone) { Aetheryte = place };
    }

    internal StageTarget? Person(uint dataId) =>
        gameData.LevelsForObject(dataId).Select(x => (Zone: x.Territory.RowId, Spot: new Vector3(x.X, x.Y, x.Z))).Distinct().Take(2).ToArray() is [var only]
            ? new(EInteractionType.Interact, dataId, only.Zone, only.Spot) : null;

    // Someone the game doesn't name never sets a bit of the quest, so waiting for one would never end (1650).
    internal static IReadOnlyList<StageTarget> Named(IReadOnlyList<StageTarget> found, uint[] ids, Func<uint, StageTarget?> person)
    {
        List<StageTarget> named = [.. found.Where(x => x.Setup != null)];
        for (int i = 0; i < ids.Length; i++)
        {
            if (found.FirstOrDefault(x => x.Setup == null && x.DataId == ids[i]) is { DataId: not 0 } target)
                named.Add(target with { Todo = (byte)i });
            else if (!named.Exists(x => x.Setup == null) && person(ids[i]) is { } extra)
                named.Add(i == ids.Length - 1 ? extra : extra with { Setup = extra.ToStep() });
            else
                return [];
        }

        return named;
    }

    internal static StageTarget Supplier(StageTarget target)
    {
        QuestStep step = target.ToStep();
        step.RequiredQuestAcceptedJob = [EExtendedClassJob.DoH];
        return target with { Setup = step };
    }

    // Others listed for the same to-do only comment on the item (1491).
    internal static IReadOnlyList<StageTarget> Receivers(IReadOnlyList<StageTarget> targets, IReadOnlyList<StageItem> items) =>
        items.Count == 0 || targets.Where(x => items.Any(y => y.NpcId == x.DataId)).ToList() is not { Count: > 0 } takers ? targets
            : [.. targets.Where(x => takers.Contains(x) || takers.TrueForAll(y => y.Todo != x.Todo))];

    // Empty when the script doesn't tell companions and targets apart, or only some of the targets are needed (5468).
    internal static IReadOnlyList<Listener> WithoutCompanions(byte stage, IReadOnlyList<Listener> listeners,
        Func<uint, ProgressBits.Tick?> tickOf, Func<byte, int> neededIn)
    {
        Listener[] wanted = [.. listeners.Where(x => x.Stage == stage && x.Todo != Bystander && x.Id is >= FirstNpc and < FirstLevel)];
        Listener[] companions = [.. wanted.Where(x => tickOf(x.Id) is { Mask: 0 })];
        bool choice = wanted.Except(companions).GroupBy(x => x.Todo).Any(x => neededIn(x.Key) > 0 && x.DistinctBy(y => y.Id).Count() > neededIn(x.Key));
        return choice || companions.Length == 0 || companions.Length == wanted.Length ? [] : [.. listeners.Where(x => !companions.Contains(x))];
    }

    internal static IReadOnlyList<Listener> Takers(byte stage, IReadOnlyList<StageItem> items, IReadOnlyList<Listener> listeners)
    {
        Listener[] takers = [.. listeners.Where(x => x.Stage == stage && items.Any(y => y.NpcId == x.Id))];
        return [.. listeners.Where(x => x.Stage != stage || takers.Contains(x) || takers.All(y => y.Todo != x.Todo))];
    }

    // An item an earlier stage already asked for is still in the bags (1487).
    internal static IReadOnlyList<StageItem> ToGet(byte stage, IReadOnlyList<StageItem> handIns, Func<StageItem, bool> canGet)
    {
        StageItem[] here = [.. handIns.Where(x => x.Stage == stage && !handIns.Any(y => y.Stage < stage && y.ItemId == x.ItemId))];
        return !here.All(canGet) ? []
            : [.. here.GroupBy(x => x.ItemId).Select(x => x.First() with { Count = x.Sum(y => y.Count), HighQuality = x.Any(y => y.HighQuality) })];
    }

    private IReadOnlyList<StageItem> HandInsOf(ushort questId, ExcelQuest quest)
    {
        if (_handIns.TryGetValue(questId, out IReadOnlyList<StageItem>? handIns))
            return handIns;
        if (DeliveryOf(quest) is { } delivery)
            return _handIns[questId] = [delivery];

        QuestSymbols symbols = QuestSymbols.From(quest);
        HashSet<uint> wanted = [.. symbols.All.Where(x => x.Key.StartsWith("RITEM", StringComparison.Ordinal)).Select(x => x.Value)];
        bool gatherer = quest.ClassJobCategory0.ValueNullable is { GLA: false, CRP: false } jobs && (jobs.MIN || jobs.BTN || jobs.FSH);
        return _handIns[questId] = wanted.Count == 0 || gameData.LoadScript(quest, out _) is not { } script ? []
            :
            [
                .. HandIn.Read(script)
                    .Select(x => (HandIn: x, Stage: x.Sequence == null ? null : symbols.SequenceValue(x.Sequence), ItemId: symbols.Value(x.Item) ?? 0))
                    .Where(x => x.Stage != null && wanted.Contains(x.ItemId))
                    .Select(x => new StageItem(x.Stage!.Value, x.HandIn.Npc == null ? 0 : symbols.DataId(x.HandIn.Npc) ?? 0, x.ItemId, x.HandIn.Count, x.HandIn.HighQuality)
                    {
                        Gather = gatherer,
                        Materia = x.HandIn.NeedsMateria ? x.HandIn.Materia : null,
                    })
                    .SelectMany(x => x.ItemId == JobItem ? PerJob(x, quest) : [x]),
            ];
    }

    // A quest with more stages is story, even at a delivery NPC (4136).
    private StageItem? DeliveryOf(ExcelQuest quest)
    {
        if (quest.TodoParams.Any(x => x.ToDoCompleteSeq is not (0 or 255)))
            return null;

        uint npc = quest.TargetEnd.RowId;
        int level = quest.ClassJobLevel[0];
        foreach (var shop in gameData.GameData.GetExcelSheet<SharlayanCraftWorks>()!.Where(x => x.Questgiver.RowId == npc))
            foreach (var item in gameData.GameData.GetExcelSheet<SharlayanCraftWorksSupply>()!.GetRow(shop.RowId).Item.Where(x => x.Level == level))
                return Delivery(npc, item.ItemId.RowId, item.CollectabilityMid, item.CollectabilityHigh);
        foreach (var shop in gameData.GameData.GetExcelSheet<BankaCraftWorks>()!.Where(x => x.Questgiver.RowId == npc))
            foreach (var item in gameData.GameData.GetExcelSheet<BankaCraftWorksSupply>()!.GetRow(shop.RowId).Item.Where(x => x.Level == level))
                return Delivery(npc, item.ItemId.RowId, item.Collectability.Value.CollectabilityLow, item.Collectability.Value.CollectabilityMid);
        return null;
    }

    private StageItem Delivery(uint npc, uint itemId, ushort lowest, ushort best) => new(255, npc, itemId, DeliveryCount, false)
    {
        Delivery = true,
        Gather = !_craftable.Value.Contains(itemId),
        Collectability = _fish.Value.Contains(itemId) ? lowest : best,
    };

    private static IEnumerable<QuestClassJobSupply> SupplyOf(ExcelQuest quest) =>
        quest.QuestClassJobSupply.RowId != 0 && quest.QuestClassJobSupply.ValueNullable is { } rows ? rows.Where(x => x.Item.RowId != 0) : [];

    // The script only holds a stand-in item; the sheet lists the real one for each job (3806).
    private static IEnumerable<StageItem> PerJob(StageItem item, ExcelQuest quest) => SupplyOf(quest).Select(x => item with
    {
        ItemId = x.Item.RowId,
        Count = x.AmountRequired,
        HighQuality = x.ItemHQ,
        Gather = x.ClassJobCategory.RowId is 17 or 18 or 19, // Miner, Botanist, Fisher
        Job = x.ClassJobCategory.RowId switch
        {
            17 => EExtendedClassJob.Miner,
            18 => EExtendedClassJob.Botanist,
            19 => EExtendedClassJob.Fisher,
            33 => EExtendedClassJob.DoH,
            _ => EExtendedClassJob.None,
        },
    });

    // A class unlock quest sets up the new class's gear right after it is accepted (345).
    private StageTarget[] Setup(ushort questId, ExcelQuest quest, byte stage, uint territoryId) =>
        territoryId is FieldZone.Bozja or FieldZone.Zadnor ? [EnterField(territoryId)]
        : stage == 1 && quest.ClassJobUnlock.RowId != 0
            ? [.. new[] { EInteractionType.CreateGearset, EInteractionType.EquipRecommended, EInteractionType.UpdateGearset }
                .Select(x => Gear(x, territoryId))]
            : stage == 0 && HasTrialLeve(quest)
                ? [CombatJob(territoryId)]
                : Outfit(questId, quest, stage);

    private StageTarget[] Outfit(ushort questId, ExcelQuest quest, byte stage)
    {
        IReadOnlyList<UsableItems.Pair> worn = WornOf(questId, quest);
        if (worn.Any(x => x.Stage == stage))
            return [.. worn.Where(x => x.Stage == stage).Select(x => Owned(EInteractionType.EquipItem, x.ItemId, AnyZone, skipMissing: false))];

        // An unfinished relic or a job's own armor has to stay on (1119, 1052).
        ExcelSheet<Item> items = gameData.GameData.GetExcelSheet<Item>()!;
        return worn.Count > 0 && Stages(questId).LastOrDefault(x => x < stage) == worn.Max(x => x.Stage) &&
               worn.All(x => items.GetRow(x.ItemId).ClassJobCategory.RowId == AllClasses)
            ? [new(EInteractionType.EquipRecommended, 0, AnyZone, default) { Setup = new(EInteractionType.EquipRecommended, null, null, AnyZone) }]
            : [];
    }

    private IReadOnlyList<UsableItems.Pair> WornOf(ushort questId, ExcelQuest quest)
    {
        if (!_worn.TryGetValue(questId, out IReadOnlyList<UsableItems.Pair>? worn))
            _worn[questId] = worn = quest.QuestParams.Any(x => x.ScriptInstruction.Data.Span.StartsWith("RITEM"u8)) &&
                gameData.LoadScript(quest, out _) is { } script ? UsableItems.Worn(script, QuestSymbols.From(quest)) : [];
        return worn;
    }

    private static bool HasTrialLeve(ExcelQuest quest) => quest.QuestParams.Any(x => x.ScriptInstruction.Data.Span.SequenceEqual("LEVE"u8));

    private StageTarget EnterField(uint territoryId) => new(EInteractionType.Interact, 0, territoryId, default)
    {
        Setup = new(EInteractionType.Interact, FieldZone.Sjeros, SpotOf(FieldZone.Sjeros, FieldZone.Gangos), FieldZone.Gangos)
        {
            TargetTerritoryId = (ushort)territoryId,
            SkipConditions = new() { StepIf = new() { InTerritory = [territoryId] } },
        },
    };

    // The quest before hands out the first weapon of a class, or the crystal of a job, that nobody had until then (205, 1050).
    private StageTarget[] FirstGear(ExcelQuest quest, uint territoryId)
    {
        if (QuestInfoUtils.AsList(quest.ClassJobCategory0.ValueNullable) is not [var job] ||
            quest.PreviousQuest.Where(x => x.RowId != 0).Select(x => x.ValueNullable).FirstOrDefault() is not { } previous)
            return [];

        IReadOnlyList<Job> before = QuestInfoUtils.AsList(previous.ClassJobCategory0.ValueNullable);
        if (before is [var same] && same == job)
            return [];

        ExcelSheet<Item> items = gameData.GameData.GetExcelSheet<Item>()!;
        Item[] rewards = [.. previous.Reward.Where(x => x.RowId != 0).Select(x => items.GetRowOrDefault(x.RowId)).OfType<Item>()];
        uint weapon = rewards.Cast<Item?>()
            .FirstOrDefault(x => x is { EquipSlotCategory.RowId: 1 or 13, ClassJobCategory.ValueNullable: { } wearers } && wearers.IsJobInCategory(job))?.RowId ?? 0;
        if (weapon != 0)
            return NewGear(weapon, territoryId, newSet: true, [.. rewards.Where(ItemReward.IsValidCoffer).Select(x => x.RowId)]);

        // Any other quest for the job can also be taken much later, on another job (3019).
        if (quest.ClassJobRequired.RowId != (uint)job)
            return [];

        ExcelSheet<ClassJob> jobs = gameData.GameData.GetExcelSheet<ClassJob>()!;
        ClassJob own = jobs.GetRow((uint)job);
        uint parent = own.ClassJobParent.RowId;
        return own.ItemSoulCrystal.RowId != 0 && before is [var from] && (uint)from == parent
            ? NewGear(own.ItemSoulCrystal.RowId, territoryId, newSet: jobs.Any(x => x.ClassJobParent.RowId == parent && x.RowId != parent && x.RowId < own.RowId))
            : [];
    }

    // The first job of a class takes over its gearset, so that one is only saved again.
    private static StageTarget[] NewGear(uint itemId, uint territoryId, bool newSet, IReadOnlyList<uint>? coffers = null) => newSet
        ?
        [
            Owned(EInteractionType.EquipItem, itemId, territoryId, skipMissing: true), Gear(EInteractionType.CreateGearset, territoryId),
            .. (coffers ?? []).Select(x => Owned(EInteractionType.UseItem, x, territoryId, skipMissing: true)),
            Gear(EInteractionType.EquipRecommended, territoryId), Gear(EInteractionType.UpdateGearset, territoryId),
        ]
        :
        [
            Owned(EInteractionType.EquipItem, itemId, territoryId, skipMissing: false),
            new(EInteractionType.UpdateGearset, 0, territoryId, default) { Setup = new QuestStep(EInteractionType.UpdateGearset, null, null, territoryId) },
        ];

    internal static StageTarget Owned(EInteractionType type, uint itemId, uint territoryId, bool skipMissing) => new(type, 0, territoryId, default)
    {
        Setup = new QuestStep(type, null, null, territoryId)
        {
            ItemId = itemId,
            SkipConditions = skipMissing ? new() { StepIf = new() { Item = new() { NotInInventory = true } } } : null,
        },
    };

    private static StageTarget[] GatheringGear(ExcelQuest quest, IReadOnlyList<StageItem> items, uint territoryId) =>
        items.Any(x => x.Gather) && quest.ClassJobCategory0.RowId is 17 or 18 // Miner, Botanist
            ? [Gear(EInteractionType.EquipRecommended, territoryId)] : [];

    internal static StageTarget Gear(EInteractionType type, uint territoryId) => new(type, 0, territoryId, default)
    {
        Setup = new QuestStep(type, null, null, territoryId)
        {
            SkipConditions = NotInNewGamePlus(),
        },
    };

    private static SkipConditions NotInNewGamePlus() => new() { StepIf = new() { ExtraCondition = EExtraSkipCondition.NewGamePlus } };

    // 1224 lists an object that no roll picks; 2984 needs one more than its roll picks.
    internal static IReadOnlyList<StageTarget> Rolled(IReadOnlyList<StageTarget> targets, int picks, Func<byte, int> neededIn) =>
        [.. targets.Where(x => x.Rolls is [_, ..] || neededIn(x.Todo) > picks || !targets.Any(y => y.Todo == x.Todo && y.Rolls is [_, ..]))];

    // Companions and lifts are listed like the targets that count (4360).
    internal static IReadOnlyList<StageTarget> Counted(IReadOnlyList<StageTarget> targets, Func<byte, int> neededIn, Func<uint, ProgressBits.Tick?> tickOf)
    {
        if (targets.Count < 2)
            return targets;

        List<StageTarget> counted = [];
        foreach (var todo in targets.GroupBy(x => x.Todo))
        {
            // Kills are counted without a bit.
            StageTarget[] all = [.. todo.Select(x => x with { Progress = tickOf(x.DataId) is { } tick && (tick.Mask > 0 || x.Type != EInteractionType.Combat) ? tick : null })];
            // The door or guard on the way there is listed too (4383).
            if (neededIn(todo.Key) == 1 && all.Where(x => x.Type == EInteractionType.CompleteQuest).ToArray() is [var turnIn])
            {
                counted.Add(turnIn);
                continue;
            }

            StageTarget[] ticked = [.. all.Where(x => x.Progress is { Mask: > 0 })];
            StageTarget[] kept = ticked.Length > 0 && ticked.Length >= neededIn(todo.Key) && Array.TrueForAll(all, x => x.Progress != null) ? ticked : all;
            int needed = neededIn(todo.Key);
            bool spare = needed > 0 && needed < kept.Length;
            EnoughDone? enough = spare ? new(needed, [.. kept.Select(x => x.Progress).OfType<ProgressBits.Tick>().Where(x => x.Mask > 0).Select(x => (x.Variable, x.Mask)).Distinct()]) : null;
            counted.AddRange(kept.Select(x => x with { Spare = spare, Enough = enough }));
        }

        return counted;
    }

    private ProgressBits? BitsOf(ushort questId, ExcelQuest quest)
    {
        if (!_bits.TryGetValue(questId, out ProgressBits? bits))
            _bits[questId] = bits = gameData.LoadScript(quest, out _) is { } script ? ProgressBits.From(script, QuestSymbols.From(quest)) : null;
        return bits;
    }

    private RandomTargets? RandomOf(ushort questId, ExcelQuest quest)
    {
        if (!_random.TryGetValue(questId, out RandomTargets? random))
            _random[questId] = random = gameData.LoadScript(quest, out _) is { } script ? RandomTargets.From(script, QuestSymbols.From(quest)) : null;
        return random;
    }

    private uint? ScriptTarget(ushort questId, ExcelQuest quest, byte stage)
    {
        QuestSymbols symbols = QuestSymbols.From(quest);
        if (!_scripts.TryGetValue(questId, out QuestScriptAnalysis? script))
        {
            _scripts[questId] = script = gameData.LoadScript(quest, out _) is { } lua
                ? QuestScriptAnalysis.Analyze(lua, symbols)
                : QuestScriptAnalysis.Empty();
        }

        return script.Hints.GetValueOrDefault(stage) is { } hint
            ? QuestUses.Only(hint.TargetSymbols.Select(symbols.DataId).OfType<uint>().Where(x => x is >= FirstNpc and < FirstLevel))
            : null;
    }

    internal static Listener[] ScriptListeners(byte stage, uint target, IReadOnlyList<Listener> listeners, Use use)
    {
        Listener[] own = [.. listeners.Where(x => x.Stage == stage && x.Id == target).Select(x => x with { Todo = 0 })];
        byte code = use.Kind switch
        {
            EUse.Item => 8,
            EUse.Emote => 2,
            EUse.Action => 18,
            EUse.Say => 23,
            _ => 1,
        };
        return [.. listeners.Where(x => x.Stage != stage), .. own.Length > 0 ? own : [new Listener(stage, 0, target, code)]];
    }

    private uint? DutyOf(ExcelQuest quest, Marker[] markers)
    {
        (uint Duty, uint TerritoryId)[] duties =
        [
            .. QuestSymbols.From(quest).All.Where(x => x.Key.StartsWith("INSTANCEDUNGEON", StringComparison.Ordinal))
                .Select(x => _duties.Value.TryGetValue(x.Value, out var duty) ? duty : default).Where(x => x.Duty != 0).Distinct(),
        ];
        return PickDuty(duties, markers);
    }

    // With several duties in a quest, the stage's objective lies inside its own one (4522).
    internal static uint? PickDuty(IReadOnlyList<(uint Duty, uint TerritoryId)> duties, IReadOnlyList<Marker> markers) =>
        duties.Count == 1 ? duties[0].Duty
            : duties.Where(x => markers.Any(m => m.TerritoryId == x.TerritoryId)).ToList() is [var one] ? one.Duty : null;

    private static Marker ToMarker(byte stage, Level level) =>
        new(stage, level.Object.RowId, level.Territory.RowId, new(level.X, level.Y, level.Z));

    internal static IReadOnlyList<StageTarget> Read(byte stage, uint turnIn, IReadOnlyList<Listener> listeners,
        IReadOnlyList<Marker> markers, Func<uint, IReadOnlyList<Marker>> placements, Func<uint, Use> useOf,
        Func<IEnumerable<uint>, IReadOnlyList<uint>> enemiesOf)
    {
        Listener[] here = [.. listeners.Where(x => x.Stage == stage && x.Id != 0)];
        Marker[] stageMarkers = [.. markers.Where(x => x.Stage == stage).Distinct()];
        IReadOnlyList<uint> enemies = stage != 255 && here.Any(x => IsEnemy(x.Id)) && !IsAmbush(here) ? enemiesOf(here.Select(x => x.Id)) : [];
        Listener[] wanted = [.. here.Where(x => x.Todo != Bystander)];
        Listener[] objects = [.. wanted.Where(x => enemies.Count == 0 || !IsEnemy(x.Id))];
        // Whoever is listed for the same to-do as the kills only talks about them (1376).
        Listener[] kills = [.. wanted.Where(x => x is { Id: < FirstNpc, Use: Kill or KillAny })];
        if (stage != 255 && kills.Length > 0 && enemies.Count > 0 && (objects.Length > 0 || stageMarkers.Length > 1) && stageMarkers.Where(x => x.Id == 0).ToArray() is [var fight, ..] &&
            wanted.All(x => x.Todo == kills[0].Todo) && wanted.Except(kills).All(x => x is { Id: >= FirstNpc and < FirstObject, Use: 1 }))
            return [new(EInteractionType.Combat, 0, fight.TerritoryId, fight.Position)
            {
                Todo = kills[0].Todo, Spawn = EEnemySpawnType.OverworldEnemies, Enemies = enemiesOf(kills.Select(x => x.Id)),
            }];

        if (objects.Any(x => x.Id == ZoneEntered))
        {
            // Whoever is listed next to the zone takes the player there (3160).
            objects = [.. objects.Where(x => x.Id != ZoneEntered)];
            if (objects.Length == 0)
                return enemies.Count == 0 && stageMarkers is [{ Id: 0 } entry]
                    ? [new(EInteractionType.WalkTo, 0, entry.TerritoryId, entry.Position) { EntersZone = true }] : [];
            // Any one of several is enough, and each would wait for a flag of its own (3015).
            if (objects.DistinctBy(x => x.Id).Count() > 1)
                return [];
            stageMarkers = [.. stageMarkers.Where(x => x.Id != 0)];
        }

        // This person walks with the player, so their own marker is where they stood before (4411).
        if (objects is [{ Id: >= FirstNpc and < FirstObject, Use: 1 } person, _, ..] && objects.Skip(1).All(x => x is { Id: FirstTrigger, Use: EnterArea }))
        {
            if (stageMarkers.Where(x => x.Id == 0).ToArray() is not [var area])
                return [];
            objects = [person];
            stageMarkers = [area with { Id = person.Id }];
        }

        if (wanted.Length > 0 && objects.All(x => x.Id >= FirstTrigger))
            return Area(objects, stageMarkers, enemies) is { } area ? [area with { WeakenItem = WeakenItem(wanted, useOf) }] : [];

        List<StageTarget> targets = [];
        ILookup<uint, uint> spotEnemies = EnemiesBySpot(here);
        bool sameForAll = enemies.Count == 0 || !objects.DistinctBy(x => x.Id).Skip(1).Any() ||
            enemiesOf(objects.SelectMany(x => spotEnemies[x.Id])).Count < enemies.Count;
        foreach (var target in objects.GroupBy(x => x.Id))
        {
            if (target.Key is < FirstNpc or >= FirstLevel || PlaceOf(target.Key, stageMarkers, placements) is not { } place)
                return [];

            StageTarget found = new(target.Key == turnIn && stage == 255 ? EInteractionType.CompleteQuest : EInteractionType.Interact,
                target.Key, place.TerritoryId, place.Position) { Todo = target.First().Todo };
            if (QuestUses.Kind(target.Select(x => x.Use)) != EUse.Talk)
            {
                if (useOf(target.Key) is not { DataId: not 0, Known: true } use || (found.Type == EInteractionType.CompleteQuest && use.Kind == EUse.Action))
                    return [];
                found = found.With(use);
            }

            IReadOnlyList<uint> own = sameForAll ? enemies : enemiesOf(spotEnemies[target.Key]);
            targets.Add(own.Count > 0 ? found.Fight(own) : found);
        }

        // The game never shows an unmarked object that shares its spot with a marked one (3588).
        StageTarget[] marked = [.. targets.Where(x => stageMarkers.Any(y => y.Id == x.DataId))];
        targets = [.. targets.Where(x => x.DataId < FirstObject || marked.Contains(x) || !marked.Any(y => y.Todo == x.Todo && Vector3.Distance(y.Position, x.Position) < 1))];

        if (targets.Count > MaxFlags || (stage == 255 && targets.TrueForAll(x => x.Type != EInteractionType.CompleteQuest)))
            return [];
        return targets;
    }

    // Every trigger is followed by its own enemies, in the order of the quest's enemy symbols (1866).
    internal static IReadOnlyList<StageTarget> Ambushes(byte stage, IReadOnlyList<Listener> listeners, IReadOnlyList<Marker> spawns)
    {
        List<(byte Todo, List<uint> Enemies)> groups = [];
        bool open = false;
        bool followed = false;
        foreach (Listener listener in listeners.Where(x => x.Stage == stage && x.Id != 0))
        {
            bool enemy = IsEnemy(listener.Id);
            // The quest's NPC is listed for the same to-do, but only the fight counts (2639).
            if (listener is { Use: 1, Todo: not Bystander, Id: >= FirstNpc and < FirstLevel } && groups.Count == 1 && groups[0].Todo == listener.Todo)
            {
                followed = true;
                open = false;
                continue;
            }

            if ((listener.Todo != Bystander && listener is not { Id: FirstTrigger, Use: EnterArea }) || (enemy && listener.Use is not (Kill or KillAny)))
                return [];

            if (listener.Todo != Bystander)
                groups.Add((listener.Todo, []));
            else if (enemy && open)
                groups[^1].Enemies.Add(listener.Id);
            open = listener.Todo != Bystander || (enemy && open);
        }

        // With spawns for another stage in between, it isn't clear which ones belong here.
        if (groups.Count is 0 or > MaxFlags || (groups.Count == 1 && !followed) || groups.Exists(x => x.Enemies.Count == 0) ||
            groups.SelectMany(x => x.Enemies).GroupBy(x => x).Any(x => spawns.Count(y => y.Id == x.Key) != x.Count()))
            return [];

        List<Marker> left = [.. spawns];
        List<StageTarget> found = [];
        foreach ((byte todo, List<uint> enemies) in groups)
        {
            List<Marker> own = [];
            foreach (uint enemy in enemies)
            {
                own.Add(left.Find(x => x.Id == enemy));
                left.Remove(own[^1]);
            }

            if (own.Exists(x => x.TerritoryId != own[0].TerritoryId || Vector3.Distance(x.Position, own[0].Position) > AmbushSize))
                return [];
            found.Add(new(EInteractionType.Combat, 0, own[0].TerritoryId, own[0].Position)
            {
                Todo = todo,
                Spawn = EEnemySpawnType.AutoOnEnterArea,
                Enemies = [.. enemies.Distinct()],
                Progress = new(5, (byte)(128 >> found.Count)),
            });
        }

        return found;
    }

    private static Marker[] PlacesOf(ExcelQuest quest, byte stage, byte todo) =>
        todo >= quest.TodoParams.Count || quest.TodoParams[todo].ToDoCompleteSeq != stage ? []
            : [.. quest.TodoParams[todo].ToDoLocation.Select(x => x.ValueNullable).Where(x => x is { Territory.RowId: > 0 }).Select(x => ToMarker(stage, x!.Value)).Distinct()];

    internal static byte[] KillTodos(byte stage, IReadOnlyList<Listener> listeners) =>
    [
        .. listeners.Where(x => x.Stage == stage && x.Id != 0 && x.Todo != Bystander).GroupBy(x => x.Todo)
            .Where(x => x.All(y => y is { Id: < FirstNpc, Use: Kill or KillAny })).Select(x => x.Key),
    ];

    private static bool OnlyKills(byte stage, IReadOnlyList<Listener> listeners) =>
        listeners.All(x => x.Stage != stage || x.Id == 0 || x.Todo == Bystander || KillTodos(stage, listeners).Contains(x.Todo));

    // The enemies come out of the objects, but only the kills have a to-do (2187, 1383).
    internal static IReadOnlyList<Listener> FromObjects(byte stage, IReadOnlyList<Listener> listeners, Func<uint, ProgressBits.Tick?> tickOf)
    {
        Listener[] here = [.. listeners.Where(x => x.Stage == stage && x.Id != 0)];
        if (stage == 255 || here.Where(x => x is { Todo: not Bystander, Id: < FirstNpc, Use: Kill or KillAny }).ToArray() is not [var kill, ..])
            return listeners;

        ILookup<uint, uint> enemies = EnemiesBySpot(here);
        uint[] spots = [.. here.Where(x => x is { Todo: Bystander, Id: >= FirstNpc and < FirstLevel } && enemies.Contains(x.Id)).Select(x => x.Id).Distinct()];
        // One person in front of the enemy only talks about it (1405).
        if (spots.Length == 0 || (spots.Length == 1 ? here.SkipWhile(x => x.Id != spots[0]).Any(x => x.Todo != Bystander) : !Array.TrueForAll(spots, x => tickOf(x) is { Mask: > 0 })))
            return listeners;

        return [.. listeners.Select(x => x.Stage != stage ? x : spots.Contains(x.Id) ? x with { Todo = kill.Todo } : IsEnemy(x.Id) ? x with { Todo = Bystander } : x)];
    }

    // Each kind of enemy has a to-do of its own, often in another place (533).
    internal static IReadOnlyList<StageTarget> Hunts(byte stage, IReadOnlyList<Listener> listeners, Func<byte, IReadOnlyList<Marker>> placesOf,
        Func<uint, ProgressBits.Count?> countOf)
    {
        Listener[] here = [.. listeners.Where(x => x.Stage == stage && x.Id != 0)];
        byte[] todos = KillTodos(stage, listeners);
        Listener[] kills = [.. here.Where(x => todos.Contains(x.Todo))];
        bool alone = OnlyKills(stage, listeners);
        if (todos.Length < (alone ? 2 : 1) || here.Except(kills).Any(x => IsEnemy(x.Id) || x.Id >= FirstTrigger))
            return [];

        List<(Listener Kill, Marker Place, ProgressBits.Count Count)> found = [];
        foreach (Listener kill in kills)
        {
            if (placesOf(kill.Todo) is not [{ Id: 0 } place] || countOf(kill.Id) is not { } count)
                return [];
            found.Add((kill, place, count));
        }

        StageTarget[] hunts =
        [
            .. found.Select(x => new StageTarget(EInteractionType.Combat, 0, x.Place.TerritoryId, x.Place.Position)
            {
                Todo = kills[0].Todo, Spawn = EEnemySpawnType.OverworldEnemies, Enemies = [x.Kill.Id], Counts = [x.Count],
            }),
        ];
        return !alone || hunts.DistinctBy(x => (x.TerritoryId, x.Position)).Count() > 1 ? hunts
            : [hunts[0] with { Enemies = [.. found.Select(x => x.Kill.Id)], Counts = [.. found.Select(x => x.Count)] }];
    }

    // Enemies that jump out on the way to the stage's target aren't part of it; the interaction fights them off (939).
    private static bool IsAmbush(Listener[] here) =>
        here.Any(x => x.Id >= FirstTrigger) &&
        here.Where(x => IsEnemy(x.Id) || x.Id >= FirstTrigger).All(x => x.Todo == Bystander) &&
        here.Any(x => x is { Todo: not Bystander, Id: >= FirstNpc and < FirstLevel });

    // Each enemy is listed after the target it guards (1709).
    private static ILookup<uint, uint> EnemiesBySpot(Listener[] here)
    {
        List<(uint Spot, uint Enemy)> found = [];
        uint spot = 0;
        foreach (uint id in here.Select(x => x.Id))
        {
            if (IsEnemy(id))
                found.Add((spot, id));
            else
                spot = id;
        }

        return found.ToLookup(x => x.Spot, x => x.Enemy);
    }

    private static bool IsEnemy(uint id) => id is < FirstNpc or (>= FirstLevel and < FirstTrigger);

    // Killing the enemy doesn't count, the item has to be used on it while it is weak (1838).
    private static uint? WeakenItem(Listener[] wanted, Func<uint, Use> useOf) =>
        Array.TrueForAll(wanted, x => IsEnemy(x.Id) && x.Use == ItemOn) ? QuestUses.Only(wanted.Select(x => useOf(x.Id).ItemId)) : null;

    private static StageTarget? Area(Listener[] triggers, Marker[] markers, IReadOnlyList<uint> enemies)
    {
        if (markers is not [var place] || triggers.DistinctBy(x => x.Id).Count() > 1 || (enemies.Count == 0 && triggers.Any(x => x.Use != EnterArea)))
            return null;

        StageTarget area = new(EInteractionType.WalkTo, 0, place.TerritoryId, place.Position);
        return enemies.Count == 0 ? area : area with
        {
            Type = EInteractionType.Combat,
            Spawn = triggers.Length > 0 ? EEnemySpawnType.AutoOnEnterArea : EEnemySpawnType.OverworldEnemies,
            Enemies = enemies,
        };
    }

    private static Marker? PlaceOf(uint id, Marker[] markers, Func<uint, IReadOnlyList<Marker>> placements)
    {
        Marker[] own = [.. markers.Where(x => x.Id == id)];
        if (own.Length > 0)
        {
            // A marker without an object next to it means the NPC has moved there (5410).
            return own.Length == 1 && markers.All(x => x.Id != 0) ? own[0] : null;
        }

        return placements(id) is [var only] && (markers.Length == 0 || markers.Any(x => x.TerritoryId == only.TerritoryId)) ? only : null;
    }
}

internal readonly record struct StageTarget(EInteractionType Type, uint DataId, uint TerritoryId, Vector3 Position)
{
    public byte Todo { get; init; }
    public uint? ItemId { get; init; }
    public bool? Ground { get; init; }
    public EEmote? Emote { get; init; }
    public EAction? Action { get; init; }
    public string? SayKey { get; init; }
    public EEnemySpawnType? Spawn { get; init; }
    public IReadOnlyList<uint>? Enemies { get; init; }
    public uint? WeakenItem { get; init; }
    public uint? Duty { get; init; }
    public bool Manual { get; init; }
    public bool EntersZone { get; init; }
    public bool InArea { get; init; }
    public bool Ambush { get; init; }
    public bool Spare { get; init; }
    public EnoughDone? Enough { get; init; }
    public float? Range { get; init; }
    public QuestStep? Setup { get; init; }
    public ProgressBits.Tick? Progress { get; init; }
    public IReadOnlyList<ProgressBits.Count>? Counts { get; init; }
    public IList<IList<QuestWorkValue>?>? Rolls { get; init; }

    internal StageTarget With(Use use) => use.Kind switch
    {
        EUse.Item => this with { Type = Using(EInteractionType.UseItem), ItemId = use.ItemId, Ground = use.Ground ? true : null },
        EUse.Emote => this with { Type = Using(EInteractionType.Emote), Emote = use.Emote },
        EUse.Action => this with { Type = Using(EInteractionType.Action), Action = use.Action },
        EUse.Say => this with { Type = Using(EInteractionType.Say), SayKey = use.SayKey },
        _ => this,
    };

    private static QuestWorkValue?[] Flag(ProgressBits.Count count)
    {
        QuestWorkValue?[] flags = new QuestWorkValue?[6];
        flags[count.Variable] = count.High ? new(count.Needed, null, EQuestWorkMode.Bitwise) : new(null, count.Needed, EQuestWorkMode.Bitwise);
        return flags;
    }

    private EInteractionType Using(EInteractionType type) => Type == EInteractionType.CompleteQuest ? Type : type;

    internal StageTarget Fight(IReadOnlyList<uint> enemies) => this with
    {
        Type = EInteractionType.Combat,
        Spawn = Type switch
        {
            EInteractionType.UseItem => EEnemySpawnType.AfterItemUse,
            EInteractionType.Emote => EEnemySpawnType.AfterEmote,
            EInteractionType.Action => EEnemySpawnType.AfterAction,
            _ => EEnemySpawnType.AfterInteraction,
        },
        Enemies = enemies,
    };

    internal QuestStep ToStep() => new(Type, DataId == 0 ? null : DataId, Duty == null ? Position : null, TerritoryId)
    {
        Comment = Type == EInteractionType.Instruction ? "Complete the trial levequest, by hand or with Battlevest." : null,
        Ambush = Ambush,
        StopDistance = Range,
        ItemId = ItemId,
        GroundTarget = Ground,
        Emote = Emote,
        Action = Action,
        ChatMessage = SayKey == null ? null : new ChatMessage { Key = SayKey },
        EnemySpawnType = Spawn,
        CombatItemUse = WeakenItem is { } item ? new() { ItemId = item, Condition = ECombatItemUseCondition.HealthPercent, Value = StageTargets.WeakHealth } : null,
        KillEnemyDataIds = Counts is [_] ? [] : [.. Enemies ?? []],
        ComplexCombatData = Counts is [var own] ? [new() { DataId = Enemies![0], CompletionQuestVariablesFlags = Flag(own) }] : [],
        CompletionQuestVariablesFlags = Counts is [var all] ? Flag(all) : [],
        RequiredQuestVariables = Rolls ?? [],
        DutyOptions = Duty is { } duty ? new DutyOptions { ContentFinderConditionId = duty, Enabled = !Manual } : null,
    };
}
