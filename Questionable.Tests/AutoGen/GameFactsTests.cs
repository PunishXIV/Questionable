using System.Globalization;
using System.Text;
using System.Text.Json;
using Lumina.Excel.Sheets;
using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Xunit;
using Xunit.Abstractions;

namespace Questionable.Tests.AutoGen;

public sealed class GameFactsFactAttribute : FactAttribute
{
    public GameFactsFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameFactsTests.WriteEnvVar)))
            Skip = $"Set {GameFactsTests.WriteEnvVar} to the path of QuestPaths/game-facts.json to rewrite it.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar)) &&
                 GameDataFixture.FindInstalledSqPackDirectory() == null)
            Skip = $"No FFXIV installation found; set {GameDataFixture.GamePathEnvVar} to run this test.";
    }
}

public sealed class GameFactsTests(GameDataFixture fixture, ITestOutputHelper output)
    : IClassFixture<GameDataFixture>
{
    internal const string WriteEnvVar = "QUESTIONABLE_GAME_FACTS";

    private sealed record Facts(
        int[] Seq, uint[] Objects, TradeFact[] Trades, ActionFact[] Actions, MarkerFact[] Markers);

    private sealed record TradeFact(uint Item, int Count, bool HQ, bool Materia);

    private sealed record ActionFact(byte Seq, uint? Object, uint Action);

    private sealed record MarkerFact(uint Object, uint Territory, float[] Pos);

    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    [GameFactsFact]
    public void GameFacts_WrittenFromGame()
    {
        Assert.True(fixture.Available, "Game data became unavailable after test discovery.");
        string version = InstalledVersion() ?? throw new InvalidOperationException("ffxivgame.ver not found.");

        StringBuilder json = new();
        json.Append("{\n  \"Version\": ").Append(JsonSerializer.Serialize(version)).Append(",\n  \"Quests\": {");
        int written = 0;
        foreach (Quest quest in fixture.GameData!.Quests)
        {
            if (quest.RowId < 0x10000 || quest.Name.IsEmpty ||
                fixture.GameData.LoadScript(quest, out _) is not { } script)
                continue;

            json.Append(written++ == 0 ? "\n    " : ",\n    ")
                .Append('"').Append((quest.RowId - 0x10000).ToString(CultureInfo.InvariantCulture)).Append("\": ")
                .Append(JsonSerializer.Serialize(Read(quest, script), Options));
        }

        json.Append("\n  }\n}\n");
        File.WriteAllText(Environment.GetEnvironmentVariable(WriteEnvVar)!, json.ToString());
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{written} quests written for game {version}"));
    }

    [GameDataFact]
    public void GameFacts_NotOlderThanGame()
    {
        string installed = InstalledVersion() ?? throw new InvalidOperationException("ffxivgame.ver not found.");
        using Stream stream = typeof(GameFactsTests).Assembly.GetManifestResourceStream("game-facts.json")!;
        string stored = JsonDocument.Parse(stream).RootElement.GetProperty("Version").GetString()!;
        Assert.True(string.CompareOrdinal(installed, stored) <= 0,
            $"The game is {installed} but QuestPaths/game-facts.json is from {stored}; rewrite it with {WriteEnvVar}.");
    }

    private Facts Read(Quest quest, LuaProto script)
    {
        QuestSymbols symbols = QuestSymbols.From(quest);
        SortedSet<int> sequences = [0, 255, .. Strings(script).Select(symbols.SequenceValue).OfType<byte>().Select(x => (int)x)];
        SortedSet<uint> objects = [quest.IssuerStart.RowId, quest.TargetEnd.RowId,
            .. symbols.All.Keys.Select(symbols.DataId).OfType<uint>()];
        objects.Remove(0);

        TradeFact[] trades = [.. QuestPathCheckTests.Trades(script)
            .Select(x => symbols.Value(x.Item) is { } item
                ? new TradeFact(item, x.Count, x.HighQuality, x.AnyMateria || x.Materia.Count > 0)
                : null)
            .OfType<TradeFact>()
            .Distinct()];
        ActionFact[] actions = [.. QuestPathCheckTests.ActionTargets(script, symbols)
            .Select(x => new ActionFact(x.Sequence, x.Object, x.Action))];
        MarkerFact[] markers = [.. quest.TodoParams.SelectMany(x => x.ToDoLocation)
            .Select(x => fixture.GameData!.FindLevel(x.RowId))
            .OfType<Level>()
            .Where(x => x.Object.RowId != 0)
            .Select(x => new MarkerFact(x.Object.RowId, x.Territory.RowId,
                [MathF.Round(x.X, 2), MathF.Round(x.Y, 2), MathF.Round(x.Z, 2)]))
            .DistinctBy(x => (x.Object, x.Territory, x.Pos[0], x.Pos[1], x.Pos[2]))];
        return new([.. sequences], [.. objects], trades, actions, markers);
    }

    private static IEnumerable<string> Strings(LuaProto proto) =>
        proto.Constants.OfType<string>().Concat(proto.Protos.SelectMany(Strings));

    private static string? InstalledVersion()
    {
        string? sqPack = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        string? file = sqPack == null ? null : Path.Combine(Path.GetDirectoryName(sqPack)!, "ffxivgame.ver");
        return file != null && File.Exists(file) ? File.ReadAllText(file).Trim() : null;
    }
}
