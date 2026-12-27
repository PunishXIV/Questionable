using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Questionable.Model.Questing;
using Xunit;

namespace QuestPaths.JsonValidator;

public sealed class GameFactsTests
{
    private const float MarkerRange = 3f;

    private static readonly EInteractionType[] TargetSteps =
    [
        EInteractionType.Interact, EInteractionType.AcceptQuest, EInteractionType.CompleteQuest,
        EInteractionType.UseItem, EInteractionType.Emote, EInteractionType.Say, EInteractionType.Action,
    ];

    internal readonly record struct Facts(int[] Seq, uint[] Objects, TradeFact[] Trades, ActionFact[] Actions, MarkerFact[] Markers, FilledFact[] Filled);

    internal readonly record struct TradeFact(uint Item, int Count, bool HQ, bool Materia);

    internal readonly record struct ActionFact(byte Seq, uint? Object, uint Action);

    internal readonly record struct MarkerFact(uint Object, uint Territory, float[] Pos);

    internal readonly record struct FilledFact(byte Seq, string? Type, uint? Item, bool? InArea = null);

    internal readonly record struct GameFacts(string Version, Dictionary<string, Facts> Quests);

    internal readonly record struct Allowed(ushort Quest, string Check, int? Seq, string Reason);

    internal sealed record Finding(ushort Quest, string Check, int? Seq, string Detail)
    {
        public bool Matches(Allowed x) => x.Quest == Quest && string.Equals(x.Check, Check, StringComparison.Ordinal) && x.Seq == Seq;

        public override string ToString() =>
            $"{Quest} {Check}{(Seq is { } s ? " seq " + s.ToString(CultureInfo.InvariantCulture) : "")}: {Detail}";
    }

    private static readonly Lazy<List<Finding>> AllFindings = new(Find);

    [Fact]
    public void Paths_MatchGameFacts()
    {
        List<Allowed> allowed = Load<List<Allowed>>("game-facts-allow.json");
        List<Finding> failures = [.. AllFindings.Value.Where(x => !allowed.Exists(x.Matches))];
        Assert.True(failures.Count == 0,
            "Paths disagree with the game (QuestPaths/game-facts.json). Fix the path, or add it to " +
            "QuestPaths/game-facts-allow.json with a reason:" + Environment.NewLine +
            string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Allowlist_HasNoStaleEntries()
    {
        List<Allowed> stale = [.. Load<List<Allowed>>("game-facts-allow.json")
            .Where(x => !AllFindings.Value.Exists(y => y.Matches(x)))];
        Assert.True(stale.Count == 0, "Remove these from QuestPaths/game-facts-allow.json, the paths are fixed:" +
                                      Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    private static List<Finding> Find()
    {
        GameFacts facts = Load<GameFacts>("game-facts.json");
        JsonNode named = Load<JsonNode>("checked-quests.json")["Targets"]!;
        List<Finding> findings = [];
        foreach (QuestWrapper wrapper in new TestQuestLoader().Select(x => (QuestWrapper)x[0]))
        {
            int underscore = wrapper.ShortName.IndexOf('_', StringComparison.Ordinal);
            if (underscore <= 0 ||
                !ushort.TryParse(wrapper.ShortName[..underscore], NumberStyles.None, CultureInfo.InvariantCulture, out ushort questId) ||
                !facts.Quests.TryGetValue(questId.ToString(CultureInfo.InvariantCulture), out Facts quest))
                continue;

            using Stream stream = wrapper.AsStream();
            JsonNode json = JsonNode.Parse(stream)!;
            Check(questId, json.Deserialize<QuestRoot>()!, quest, findings);
            findings.AddRange(json["QuestSequence"]!.AsArray()
                .Where(x => x!["Steps"] is JsonArray { Count: 0 } && named[questId.ToString(CultureInfo.InvariantCulture)]?[x["Sequence"]!.ToString()] == null && quest.Filled.All(y => y.Seq != (int)x["Sequence"]! || (y is { InArea: true, Type: nameof(EInteractionType.WalkTo) } && x["Position"] == null)))
                .Select(x => new Finding(questId, "empty", (int)x!["Sequence"]!, "the game data can't fill this empty sequence; add its steps")));
        }

        return findings;
    }

    internal static void Check(ushort questId, QuestRoot path, Facts quest, List<Finding> findings)
    {
        void Add(string check, int? sequence, string detail) => findings.Add(new(questId, check, sequence, detail));

        foreach (QuestSequence sequence in path.QuestSequence.Where(x => !quest.Seq.Contains(x.Sequence)))
            Add("sequence", sequence.Sequence, "the game has no such sequence");

        List<(byte Sequence, QuestStep Step)> steps =
            [.. path.QuestSequence.SelectMany(x => x.Steps.Select(step => (x.Sequence, step)))];
        bool manual = steps.Exists(x =>
            x.Step.InteractionType is EInteractionType.WaitForManualProgress or EInteractionType.Instruction);

        foreach (TradeFact trade in quest.Trades.Where(_ => !manual))
        {
            if (trade.HQ && !steps.Exists(x => x.Step.InteractionType == EInteractionType.Craft && x.Step.ItemId == trade.Item) &&
                     !quest.Filled.Any(x => string.Equals(x.Type, nameof(EInteractionType.Craft), StringComparison.Ordinal) && x.Item == trade.Item &&
                                            path.QuestSequence.Any(y => y.Sequence == x.Seq && y.Steps.Count == 0)))
                Add("hq", null, $"item {trade.Item} x{trade.Count} must be HQ; craft it or add a manual step");
        }

        foreach ((byte sequence, QuestStep step) in steps.Where(x =>
                     quest.Actions.Length > 0 && x.Step is { InteractionType: EInteractionType.Action, Action: not null }))
        {
            uint action = (uint)step.Action!.Value;
            ActionFact[] same = [.. quest.Actions.Where(x => x.Action == action)];
            if (same.Length == 0)
                Add("action", sequence, $"{step.Action} isn't in the script");
            else if (same.All(x => x.Seq != sequence))
                Add("action", sequence, $"{step.Action} belongs to seq {string.Join(",", same.Select(x => x.Seq))}");
            else if (step.DataId is { } dataId && same.Where(x => x.Seq == sequence).All(x => x.Object is { } o && o != dataId))
                Add("action", sequence, $"{step.Action} on {dataId}; the script wants {string.Join(",", same.Select(x => x.Object))}");
        }

        foreach ((byte sequence, QuestStep step) in steps.Where(x =>
                     x.Step is { DataId: >= 1000000, Position: not null, TerritoryId: > 0, TargetTerritoryId: null } &&
                     TargetSteps.Contains(x.Step.InteractionType) &&
                     !quest.Objects.Contains(x.Step.DataId!.Value)))
        {
            MarkerFact[] near = [.. quest.Markers.Where(x =>
                x.Territory == step.TerritoryId && x.Object != step.DataId &&
                Vector3.Distance(new(x.Pos[0], x.Pos[1], x.Pos[2]), step.Position!.Value) <= MarkerRange)];
            if (near.Length > 0)
                Add("marker", sequence, $"{step.InteractionType} {step.DataId} stands on the marker for {near[0].Object}");
        }
    }

    private static T Load<T>(string name)
    {
        using Stream stream = typeof(GameFactsTests).Assembly.GetManifestResourceStream(name)
                              ?? throw new InvalidOperationException($"{name} isn't embedded.");
        return JsonSerializer.Deserialize<T>(stream)!;
    }
}
