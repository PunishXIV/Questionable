using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;
using Xunit.Abstractions;

namespace Questionable.Tests.AutoGen;

public sealed class PathReportFactAttribute : FactAttribute
{
    public PathReportFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(QuestPathCheckTests.ReportEnvVar)))
            Skip = $"Set {QuestPathCheckTests.ReportEnvVar} to a file path to write the path check report.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar)) &&
                 GameDataFixture.FindInstalledSqPackDirectory() == null)
            Skip = $"No FFXIV installation found; set {GameDataFixture.GamePathEnvVar} to run this test.";
    }
}

public sealed class QuestPathCheckTests(GameDataFixture fixture, ITestOutputHelper output)
    : IClassFixture<GameDataFixture>
{
    internal const string ReportEnvVar = "QUESTIONABLE_PATH_REPORT";
    private const float FarFromPlacement = 10f;

    private static readonly EInteractionType[] TargetSteps =
    [
        EInteractionType.Interact, EInteractionType.AcceptQuest, EInteractionType.CompleteQuest,
        EInteractionType.UseItem, EInteractionType.Emote, EInteractionType.Say,
    ];

    internal sealed record Finding(string Category, ushort Quest, string Name, byte? Sequence, string Detail);

    internal sealed record Trade(string Item, int Count, bool HighQuality, IReadOnlyList<uint> Materia, bool AnyMateria);

    internal sealed record ActionTarget(byte Sequence, uint? Object, uint Action);


    [PathReportFact]
    public void ShippedPaths_MatchGameData()
    {
        Assert.True(fixture.Available, "Game data became unavailable after test discovery.");
        string reportPath = Environment.GetEnvironmentVariable(ReportEnvVar)!;

        List<Finding> findings = [];
        int checkedQuests = 0;
        foreach (EmbeddedQuest embedded in AllQuests())
        {
            if (!TryReadQuestId(embedded, out ushort questId) ||
                fixture.GameData!.FindByQuestId(questId) is not { } quest ||
                fixture.GameData.LoadScript(quest, out _) is not { } script)
                continue;

            checkedQuests++;
            QuestSymbols symbols = QuestSymbols.From(quest);
            List<Level> questLevels =
            [
                .. quest.TodoParams.SelectMany(x => x.ToDoLocation).Select(x => fixture.GameData.FindLevel(x.RowId)).OfType<Level>(),
                .. symbols.All.Where(x => x.Key.StartsWith("LOC_", StringComparison.Ordinal))
                    .Select(x => fixture.GameData.FindLevel(x.Value)).OfType<Level>(),
            ];
            Check(questId, QuestGameData.QuestName(quest), Read(embedded), script, symbols,
                [quest.IssuerStart.RowId, quest.TargetEnd.RowId],
                (dataId, territoryId) => [.. Placements(dataId, territoryId), .. questLevels
                    .Where(x => x.Object.RowId is 0 || x.Object.RowId == dataId)
                    .Where(x => x.Territory.RowId == territoryId)
                    .Select(x => new Vector3(x.X, x.Y, x.Z))],
                findings);
        }

        Assert.True(checkedQuests > 0, "No quests were checked; the embedded QuestPaths resources are missing.");

        findings = [.. findings.Distinct()];
        List<string> lines = [$"# Path check: {checkedQuests} quests, {findings.Count} findings"];
        foreach (var group in findings.GroupBy(x => x.Category).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            lines.Add("");
            lines.Add($"## {group.Key} ({group.Count()})");
            lines.AddRange(group.OrderBy(x => x.Quest).Select(x =>
                string.Create(CultureInfo.InvariantCulture,
                    $"{x.Quest}\t{x.Name}\t{(x.Sequence is { } s ? "seq " + s : "")}\t{x.Detail}")));
            output.WriteLine($"{group.Key}: {group.Count()}");
        }

        File.WriteAllLines(reportPath, lines);
        output.WriteLine($"{checkedQuests} quests checked, report: {reportPath}");
    }

    private IReadOnlyList<Vector3> Placements(uint dataId, uint territoryId) =>
    [
        .. fixture.GameData!.LayerPositions(dataId, territoryId),
        .. fixture.GameData.LevelsForObject(dataId).Where(x => x.Territory.RowId == territoryId)
            .Select(x => new Vector3(x.X, x.Y, x.Z)),
    ];

    internal static void Check(ushort questId, string name, QuestRoot path, LuaProto script, QuestSymbols symbols,
        IEnumerable<uint> questNpcs, Func<uint, uint, IReadOnlyList<Vector3>> layerPositions, List<Finding> findings)
    {
        void Add(string category, byte? sequence, string detail) =>
            findings.Add(new(category, questId, name, sequence, detail));

        List<(byte Sequence, QuestStep Step)> steps =
            [.. path.QuestSequence.SelectMany(x => x.Steps.Select(step => (x.Sequence, step)))];
        bool hasManualStep = steps.Any(x =>
            x.Step.InteractionType is EInteractionType.WaitForManualProgress or EInteractionType.Instruction);

        foreach (Trade trade in Trades(script))
        {
            if (symbols.Value(trade.Item) is not { } itemId)
                continue;

            List<EItemQuality> crafts = [.. steps.Select(x => x.Step)
                .Where(x => x.InteractionType == EInteractionType.Craft && x.ItemId == itemId)
                .Select(x => QuestCraftingRequirements.ResolveItem(new QuestId(questId),
                    new CraftingItem(itemId, trade.Count, x.ItemQuality)).Quality)];
            if (trade.HighQuality && crafts.Any(x => x != EItemQuality.HQ))
                Add("Hand-in wants HQ, QST crafts any quality", null, $"item {itemId}");
            else if (trade.HighQuality && crafts.Count == 0)
                Add("Hand-in wants HQ, path doesn't craft it", null, $"item {itemId} x{trade.Count}");
            else if (!trade.HighQuality && crafts.Any(x => x == EItemQuality.HQ))
                Add("QST crafts HQ, hand-in doesn't need it", null, $"item {itemId}");

            if (QuestCraftingRequirements.GetItems(new QuestId(questId)).FirstOrDefault(x => x.ItemId == itemId) is { } listed &&
                (listed.Quality == EItemQuality.HQ) != trade.HighQuality)
                Add("Requirements table disagrees with game", null,
                    $"item {itemId}: table {listed.Quality}, game {(trade.HighQuality ? "HQ" : "any")}");

            if ((trade.AnyMateria || trade.Materia.Count > 0) && !hasManualStep)
                Add("Hand-in wants materia, no manual step", null,
                    $"item {itemId}" + (trade.Materia.Count > 0 ? $", materia {string.Join("/", trade.Materia)}" : ", any materia"));
        }

        List<ActionTarget> actionTargets = ActionTargets(script, symbols);
        foreach ((byte sequence, QuestStep step) in steps.Where(x =>
                     x.Step is { InteractionType: EInteractionType.Action, Action: not null }))
        {
            if (actionTargets.Count == 0)
                break;

            uint actionId = (uint)step.Action!.Value;
            List<ActionTarget> same = [.. actionTargets.Where(x => x.Action == actionId)];
            if (same.Count == 0)
                Add("Action not in script", sequence,
                    $"{step.Action} ({actionId}); script: {Describe(actionTargets)}");
            else if (same.All(x => x.Sequence != sequence))
                Add("Action in another sequence", sequence, $"{step.Action}; script: {Describe(same)}");
            else if (step.DataId is { } dataId && same.Where(x => x.Sequence == sequence)
                         .All(x => x.Object is { } target && target != dataId))
                Add("Action on another object", sequence, $"{step.Action} on {dataId}; script: {Describe(same)}");
        }

        foreach ((string item, uint count) in CollectGoal.Read(script))
        {
            if (symbols.Value(item) is not { } itemId || count < 2 ||
                steps.Any(x => x.Step.InteractionType != EInteractionType.CompleteQuest &&
                               (x.Step.ItemId == itemId || x.Step.ItemsToGather.Any(y => y.ItemId == itemId))))
                continue;

            Add("Player collects items the path doesn't get", null, $"{count}x item {itemId}");
        }

        HashSet<uint> questObjects =
            [.. symbols.All.Keys.Select(symbols.DataId).OfType<uint>(), .. questNpcs];
        QuestScriptAnalysis analysis = QuestScriptAnalysis.Analyze(script, symbols);
        foreach ((byte sequence, QuestStep step) in steps.Where(x =>
                     x.Step.DataId is > 0 && TargetSteps.Contains(x.Step.InteractionType) &&
                     x.Step.TurnInQuestId == null && x.Step.PickUpQuestId == null))
        {
            uint dataId = step.DataId!.Value;
            if (!questObjects.Contains(dataId))
            {
                Add("Target isn't one of the quest's NPCs/objects", sequence, $"{step.InteractionType} {dataId}");
                continue;
            }

            if (!analysis.Hints.TryGetValue(sequence, out SequenceHint? hint))
                continue;

            HashSet<uint> expected =
                [.. hint.TargetSymbols.Concat(hint.CandidateSymbols).Select(symbols.DataId).OfType<uint>()];
            if (expected.Count > 0 && !expected.Contains(dataId))
                Add("Target belongs to another sequence", sequence,
                    $"{step.InteractionType} {dataId}; script: {string.Join(",", expected)}");
        }

        foreach ((byte sequence, QuestStep step) in steps.Where(x =>
                     x.Step is { DataId: > 0, Position: not null, TerritoryId: > 0 } &&
                     (TargetSteps.Contains(x.Step.InteractionType) || x.Step.InteractionType == EInteractionType.Action)))
        {
            IReadOnlyList<Vector3> placed = layerPositions(step.DataId!.Value, step.TerritoryId);
            if (placed.Count == 0)
            {
                Add("Target has no placement in this zone", sequence, $"{step.InteractionType} {step.DataId} in {step.TerritoryId}");
                continue;
            }

            Vector3 nearest = placed.MinBy(x => Vector3.Distance(x, step.Position!.Value));
            float distance = Vector3.Distance(nearest, step.Position!.Value);
            if (distance > FarFromPlacement)
                Add("Position far from where the game places it", sequence, string.Create(CultureInfo.InvariantCulture,
                    $"{step.InteractionType} {step.DataId} in {step.TerritoryId}: path {Format(step.Position.Value)}, game {Format(nearest)}, {distance:0.#} y"));
        }
    }

    private static string Format(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"<{v.X:0.##}, {v.Y:0.##}, {v.Z:0.##}>");

    // Each hand-in entry is a 14-value table: item, count, HQ, 5 materia/grade pairs, any materia.
    internal static IEnumerable<Trade> Trades(LuaProto proto)
    {
        if (string.Equals(proto.Name, "GetNpcTradeItemInfo", StringComparison.OrdinalIgnoreCase))
        {
            for (int i = 0; i < proto.Code.Count; i++)
            {
                if (LuaInstruction.Op(proto.Code[i]) != LuaOp.NewTable)
                    continue;

                List<object?> values = [];
                for (int j = i + 1; j < proto.Code.Count && LuaInstruction.Op(proto.Code[j]) != LuaOp.SetList; j++)
                    values.Add(Value(proto, proto.Code[j]));

                if (values.Count == 14 && values[0] is string item)
                {
                    List<uint> materia = [];
                    for (int m = 3; m < 13; m += 2)
                        if (Number(values[m]) is > 0 and var id)
                            materia.Add(id);
                    yield return new(item, (int)Number(values[1]), values[2] is true, materia, Number(values[13]) > 0);
                }
            }
        }

        foreach (LuaProto child in proto.Protos)
            foreach (Trade trade in Trades(child))
                yield return trade;
    }

    internal static List<ActionTarget> ActionTargets(LuaProto script, QuestSymbols symbols)
    {
        List<ActionTarget> result = [];
        foreach (LuaProto proto in Functions(script).Where(x =>
                     string.Equals(x.Name, "IsActionTarget", StringComparison.OrdinalIgnoreCase)))
        {
            byte? sequence = null;
            uint? target = null;
            foreach (string symbol in LuaSymbolWalk.Deep(proto))
            {
                if (symbols.SequenceValue(symbol) is { } value)
                {
                    sequence = value;
                    target = null;
                }
                else if (symbols.DataId(symbol) is { } dataId)
                    target = dataId;
                else if (symbol.StartsWith("ACTION", StringComparison.Ordinal) && sequence != null &&
                         symbols.Value(symbol) is { } action)
                {
                    ActionTarget found = new(sequence.Value, target, action);
                    if (!result.Contains(found))
                        result.Add(found);
                }
            }
        }

        return result;
    }

    private static IEnumerable<LuaProto> Functions(LuaProto proto) =>
        proto.Protos.SelectMany(x => Functions(x).Prepend(x));

    private static object? Value(LuaProto proto, uint instruction) => LuaInstruction.Op(instruction) switch
    {
        LuaOp.LoadK => proto.Constants[LuaInstruction.Bx(instruction)],
        LuaOp.LoadBool => LuaInstruction.B(instruction) != 0,
        LuaOp.GetTable when LuaInstruction.IsConstant(LuaInstruction.C(instruction)) =>
            proto.ConstantString(LuaInstruction.ConstantIndex(LuaInstruction.C(instruction))),
        _ => null,
    };

    private static uint Number(object? value) => value is double d && d > 0 ? (uint)d : 0;

    private static string Describe(IEnumerable<ActionTarget> targets) =>
        string.Join("; ", targets.Select(x => $"seq {x.Sequence} action {x.Action} on {x.Object?.ToString(CultureInfo.InvariantCulture) ?? "-"}"));

    private static IEnumerable<EmbeddedQuest> AllQuests() =>
        typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
            .Where(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal) &&
                        x.EndsWith(".json", StringComparison.Ordinal))
            .OrderBy(x => x, StringComparer.Ordinal)
            .Select(x => new EmbeddedQuest(x));

    private static bool TryReadQuestId(EmbeddedQuest embedded, out ushort questId)
    {
        questId = 0;
        int underscore = embedded.ShortName.IndexOf('_', StringComparison.Ordinal);
        return underscore > 0 &&
               ushort.TryParse(embedded.ShortName[..underscore], NumberStyles.None, CultureInfo.InvariantCulture,
                   out questId);
    }

    private static QuestRoot Read(EmbeddedQuest embedded)
    {
        using Stream stream = embedded.OpenStream();
        return JsonSerializer.Deserialize<QuestRoot>(stream)
               ?? throw new InvalidOperationException($"'{embedded.ManifestName}' deserialized to a null quest.");
    }
}
