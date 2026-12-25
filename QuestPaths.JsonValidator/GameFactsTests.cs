using System.Globalization;
using System.Numerics;
using System.Text.Json;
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

    internal sealed record Facts(int[] Seq, uint[] Objects, TradeFact[] Trades, ActionFact[] Actions, MarkerFact[] Markers);

    internal sealed record TradeFact(uint Item, int Count, bool HQ, bool Materia);

    internal sealed record ActionFact(byte Seq, uint? Object, uint Action);

    internal sealed record MarkerFact(uint Object, uint Territory, float[] Pos);

    internal sealed record GameFacts(string Version, Dictionary<string, Facts> Quests);

    internal sealed record Allowed(ushort Quest, string Check, int? Seq, string Reason);

    internal sealed record Finding(ushort Quest, string Check, int? Seq, string Detail)
    {
        public bool Matches(Allowed x) => x.Quest == Quest && x.Check == Check && x.Seq == Seq;

        public override string ToString() =>
            $"{Quest} {Check}{(Seq is { } s ? " seq " + s.ToString(CultureInfo.InvariantCulture) : "")}: {Detail}";
    }

    private static readonly Lazy<List<Finding>> AllFindings = new(Find);

    [Fact]
    public void Paths_MatchGameFacts()
    {
        List<Allowed> allowed = Load<List<Allowed>>("game-facts-allow.json");
        List<Finding> failures = [.. AllFindings.Value.Where(x => !allowed.Any(x.Matches))];
        Assert.True(failures.Count == 0,
            "Paths disagree with the game (QuestPaths/game-facts.json). Fix the path, or add it to " +
            "QuestPaths/game-facts-allow.json with a reason:" + Environment.NewLine +
            string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Allowlist_HasNoStaleEntries()
    {
        List<Allowed> stale = [.. Load<List<Allowed>>("game-facts-allow.json")
            .Where(x => !AllFindings.Value.Any(y => y.Matches(x)))];
        Assert.True(stale.Count == 0, "Remove these from QuestPaths/game-facts-allow.json, the paths are fixed:" +
                                      Environment.NewLine + string.Join(Environment.NewLine, stale));
    }

    private static List<Finding> Find()
    {
        GameFacts facts = Load<GameFacts>("game-facts.json");
        List<Finding> findings = [];
        foreach (QuestWrapper wrapper in new TestQuestLoader().Select(x => (QuestWrapper)x[0]))
        {
            int underscore = wrapper.ShortName.IndexOf('_', StringComparison.Ordinal);
            if (underscore <= 0 ||
                !ushort.TryParse(wrapper.ShortName[..underscore], NumberStyles.None, CultureInfo.InvariantCulture, out ushort questId) ||
                !facts.Quests.TryGetValue(questId.ToString(CultureInfo.InvariantCulture), out Facts? quest))
                continue;

            using Stream stream = wrapper.AsStream();
            QuestRoot path = JsonSerializer.Deserialize<QuestRoot>(stream)!;
            Check(questId, path, quest, findings);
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
        bool manual = steps.Any(x =>
            x.Step.InteractionType is EInteractionType.WaitForManualProgress or EInteractionType.Instruction);

        foreach (TradeFact trade in quest.Trades.Where(_ => !manual))
        {
            if (trade.Materia)
                Add("materia", null, $"item {trade.Item} needs materia; add a manual step");
            else if (trade.HQ && !steps.Any(x => x.Step.InteractionType == EInteractionType.Craft && x.Step.ItemId == trade.Item))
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
            MarkerFact? marker = quest.Markers.FirstOrDefault(x =>
                x.Territory == step.TerritoryId && x.Object != step.DataId &&
                Vector3.Distance(new(x.Pos[0], x.Pos[1], x.Pos[2]), step.Position!.Value) <= MarkerRange);
            if (marker != null)
                Add("marker", sequence, $"{step.InteractionType} {step.DataId} stands on the marker for {marker.Object}");
        }
    }

    private static T Load<T>(string name)
    {
        using Stream stream = typeof(GameFactsTests).Assembly.GetManifestResourceStream(name)
                              ?? throw new InvalidOperationException($"{name} isn't embedded.");
        return JsonSerializer.Deserialize<T>(stream)!;
    }
}
