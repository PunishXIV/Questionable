using System.Globalization;
using System.Text;
using System.Text.Json;
using Lumina.Excel.Sheets;
using Questionable.AutoGen.Analysis;
using Questionable.AutoGen.Lua;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;
using Xunit.Abstractions;

namespace Questionable.Tests.AutoGen;

public sealed class GameFactsTests(GameDataFixture fixture, ITestOutputHelper output)
    : IClassFixture<GameDataFixture>
{
    internal const string WriteEnvVar = "QUESTIONABLE_GAME_FACTS";

    private sealed record Facts(
        int[] Seq, uint[] Objects, TradeFact[] Trades, ActionFact[] Actions, MarkerFact[] Markers, FilledFact[] Filled);

    private sealed record TradeFact(uint Item, int Count, bool HQ, bool Materia);

    private sealed record ActionFact(byte Seq, uint? Object, uint Action);

    private sealed record MarkerFact(uint Object, uint Territory, float[] Pos);

    private sealed record FilledFact(byte Seq, byte Todo, EInteractionType Type, uint Object, uint Territory, float[] Pos,
        uint? Item, bool? Ground, EEmote? Emote, EAction? Action, string? Say, EEnemySpawnType? Spawn, IReadOnlyList<uint>? Enemies, uint? Duty,
        int? Count, bool? HQ, EExtendedClassJob? Job, int[]? Progress, bool? Manual = null, bool? EntersZone = null, uint? Shop = null, bool? InArea = null,
        float? Stop = null, EExtendedClassJob? Class = null, bool? Setup = null);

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

        TradeFact[] trades = [.. HandIn.Read(script)
            .Select(x => symbols.Value(x.Item) is { } item
                ? new TradeFact(item, x.Count, x.HighQuality, x.NeedsMateria)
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
        return new([.. sequences], [.. objects], trades, actions, markers, Filled(quest));
    }

    private FilledFact[] Filled(Quest quest)
    {
        _stages ??= GameStages.Create(fixture.GameData!);
        ushort id = (ushort)(quest.RowId - 0x10000);
        return [.. quest.QuestListenerParams.Select(x => x.ActorSpawnSeq).Append((byte)0).Append((byte)255).Distinct().Order()
            .SelectMany(x => _stages.For(id, x), (stage, x) => new FilledFact(stage, x.Todo, x.Type, x.Setup?.DataId ?? x.DataId, x.TerritoryId, Rounded(x.Setup?.Position ?? x.Position),
                x.ItemId ?? x.Setup?.ItemId ?? x.Setup?.ItemsToGather.FirstOrDefault()?.ItemId, x.Ground, x.Emote, x.Action ?? x.Setup?.Action, x.SayKey, x.Spawn, x.Enemies, x.Duty,
                x.Setup?.ItemCount ?? x.Setup?.ItemsToGather.FirstOrDefault()?.ItemCount, x.Setup?.ItemQuality == EItemQuality.HQ ? true : null,
                x.Setup?.RequiredQuestAcceptedJob.Select(y => (EExtendedClassJob?)y).FirstOrDefault(),
                x.Progress is { } tick ? [tick.Variable, tick.Mask] : null, x.Manual ? true : null, x.EntersZone ? true : null, x.Setup?.PurchaseMenu?.Key?.AsRowId(), x.InArea ? true : null,
                x.Setup?.StopDistance, x.Setup?.TargetClass is { } job and not EExtendedClassJob.None ? job : null,
                x.Setup is { InteractionType: EInteractionType.Interact or EInteractionType.WalkTo or EInteractionType.SwitchClass or EInteractionType.Action or EInteractionType.Combat, RequiredQuestAcceptedJob.Count: 0 } ? true : null))];
    }

    private static float[] Rounded(System.Numerics.Vector3 spot) => [MathF.Round(spot.X, 2), MathF.Round(spot.Y, 2), MathF.Round(spot.Z, 2)];

    private Domain.StageTargets? _stages;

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
