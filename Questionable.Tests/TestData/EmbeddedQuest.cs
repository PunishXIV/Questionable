// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @alydevs

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Questing;

namespace Questionable.Tests.TestData;

public sealed class EmbeddedQuest
{
    public EmbeddedQuest(string manifestName)
    {
        ArgumentNullException.ThrowIfNull(manifestName);
        ManifestName = manifestName;
        ShortName = manifestName[(manifestName.LastIndexOf('/') + 1)..]
            .Replace(".json", "", System.StringComparison.Ordinal);
    }

    public string ManifestName { get; }

    public string ShortName { get; }

    public Stream OpenStream() =>
        typeof(EmbeddedQuest).Assembly.GetManifestResourceStream(ManifestName)
        ?? throw new InvalidDataException($"Embedded resource '{ManifestName}' not found");

    internal QuestRoot ReadFilled()
    {
        using Stream stream = OpenStream();
        QuestRoot root = JsonSerializer.Deserialize<QuestRoot>(stream)
                         ?? throw new InvalidDataException($"'{ManifestName}' deserialized to a null quest");
        return Fill(root, ShortName.Split('_', 2)[0]);
    }

    // A quest on the checked list has no file; its stages are the ones the game data fills.
    internal static QuestRoot ReadListed(ushort id)
    {
        using Stream stream = typeof(EmbeddedQuest).Assembly.GetManifestResourceStream(CheckedQuests.FileName)!;
        CheckedQuests listed = CheckedQuests.Read(stream);
        string key = id.ToString(CultureInfo.InvariantCulture);
        if (!listed.Quests.ContainsKey(id) || !Facts.Value.Quests.TryGetValue(key, out Quest quest))
            throw new InvalidDataException($"Quest {id} has no file and isn't on the checked list");

        return Fill(listed.CreateRoot(id, [.. quest.Filled.Select(x => x.Seq).Append((byte)0).Append((byte)255).Distinct().Order()]), key);
    }

    private static QuestRoot Fill(QuestRoot root, string id)
    {
        if (!Facts.Value.Quests.TryGetValue(id, out Quest quest))
            return root;

        ImplicitSteps.Place(root, (target, zone) => quest.Filled.Where(x => x.Object == target && x.Territory == zone)
            .Select(x => (Vector3?)new Vector3(x.Pos[0], x.Pos[1], x.Pos[2])).FirstOrDefault());
        ImplicitSteps.Fill(root, stage => [.. quest.Filled.Where(x => x.Seq == stage)
            .Select(x => x.Type switch
            {
                _ when x.Setup == true => OnTheWay(x),
                EInteractionType.Craft or EInteractionType.Gather or EInteractionType.Fish or EInteractionType.PurchaseItem =>
                    StageTargets.Get(new(x.Seq, 0, x.Item!.Value, x.Count!.Value, x.HQ == true) { Job = x.Job }, x.Type, x.Territory, x.Shop),
                EInteractionType.CreateGearset or EInteractionType.EquipRecommended or EInteractionType.UpdateGearset =>
                    StageTargets.Gear(x.Type, x.Territory),
                EInteractionType.EquipItem =>
                    StageTargets.Owned(x.Type, x.Item!.Value, x.Territory, quest.Filled.Any(y => y.Seq == stage && y.Type == EInteractionType.CreateGearset)),
                EInteractionType.UseItem when stage == 0 => StageTargets.Owned(x.Type, x.Item!.Value, x.Territory, skipMissing: true),
                _ => Target(x),
            })]);
        return root;
    }

    private static StageTarget OnTheWay(Filled x)
    {
        Vector3 spot = new(x.Pos[0], x.Pos[1], x.Pos[2]);
        QuestStep step = new(x.Type, x.Object == 0 ? null : x.Object, spot == default ? null : spot, x.Territory)
        {
            Action = x.Action, StopDistance = x.Stop, Mount = x is { Type: EInteractionType.WalkTo, Object: not 0 } ? false : null,
            EnemySpawnType = x.Spawn, KillEnemyDataIds = [.. x.Enemies ?? []],
        };
        if (x.Class is { } job)
            step.TargetClass = job;
        return new(x.Type, 0, x.Territory, default) { Setup = step };
    }

    private static StageTarget Target(Filled x)
    {
        StageTarget target = new(x.Type, x.Object, x.Territory, new(x.Pos[0], x.Pos[1], x.Pos[2]))
        {
            Todo = x.Todo, ItemId = x.Item, Ground = x.Ground, Emote = x.Emote, Action = x.Action, SayKey = x.Say, Spawn = x.Spawn, Enemies = x.Enemies, Duty = x.Duty, Manual = x.Manual == true, EntersZone = x.EntersZone == true, InArea = x.InArea == true,
            Progress = x.Progress is [var variable, var mask] ? new(variable, (byte)mask) : null,
        };
        return x.Job == null ? target : StageTargets.Supplier(target);
    }

    private static readonly Lazy<GameFacts> Facts = new(() =>
    {
        using Stream stream = typeof(EmbeddedQuest).Assembly.GetManifestResourceStream("game-facts.json")!;
        return JsonSerializer.Deserialize<GameFacts>(stream)!;
    });

    private readonly record struct GameFacts(Dictionary<string, Quest> Quests);

    private readonly record struct Quest(Filled[] Filled);

    private readonly record struct Filled(byte Seq, byte Todo, EInteractionType Type, uint Object, uint Territory, float[] Pos,
        uint? Item, bool? Ground, EEmote? Emote, EAction? Action, string? Say, EEnemySpawnType? Spawn, IReadOnlyList<uint>? Enemies, uint? Duty,
        int? Count, bool? HQ, EExtendedClassJob? Job, int[]? Progress, bool? Manual, bool? EntersZone, uint? Shop, bool? InArea,
        float? Stop, EExtendedClassJob? Class, bool? Setup);

    public override string ToString() => ShortName;
}
