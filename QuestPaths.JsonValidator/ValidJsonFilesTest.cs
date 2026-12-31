using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;
using Questionable.Model;
using Questionable.QuestPaths;
using Xunit;

namespace QuestPaths.JsonValidator;

public sealed partial class ValidJsonFilesTest
{
    private static readonly JsonSchema QuestSchema = JsonSchema.FromStream(AssemblyQuestLoader.QuestSchemaStream).AsTask().Result;
    private static readonly JsonSerializerOptions WithComments = new() { ReadCommentHandling = JsonCommentHandling.Skip };

    static ValidJsonFilesTest()
    {
        SchemaRegistry.Global.Register(
            new Uri("https://qstxiv.github.io/schema/common-aethernetshard.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonAethernetShardStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new Uri("https://qstxiv.github.io/schema/common-aetheryte.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonAetheryteStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new Uri("https://qstxiv.github.io/schema/common-classjob.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonClassJobStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new Uri("https://qstxiv.github.io/schema/common-completionflags.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonCompletionFlagsStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new Uri("https://qstxiv.github.io/schema/common-vector3-v2.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonVector3Stream).AsTask().Result);
    }

    [Theory]
    [ClassData(typeof(TestQuestLoader))]
    public void QuestShouldValidateAsJson(QuestWrapper quest)
    {
        ArgumentNullException.ThrowIfNull(quest);
        JsonNode questNode = JsonNode.Parse(quest.AsStream()) ?? throw new InvalidDataException("no quest stream");

        EvaluationResults evaluationResult = QuestSchema.Evaluate(questNode, new EvaluationOptions
        {
            Culture = CultureInfo.InvariantCulture,
            OutputFormat = OutputFormat.List,
        });

        if (!evaluationResult.IsValid)
        {
            IEnumerable<string> failures = evaluationResult.Details
                .Where(detail => detail is { IsValid: false, HasErrors: true } &&
                    !detail.EvaluationPath.ToString().Contains("/if/", StringComparison.Ordinal))
                .SelectMany(detail => detail.Errors!.Select(error =>
                    $"  instance '{detail.InstanceLocation}' (schema '{detail.EvaluationPath}'): {error.Key} - {Unescape(error.Value)}")
                );

            Assert.Fail($"Quest '{quest.ManifestName}' validation failed:{Environment.NewLine}"
                        + string.Join(Environment.NewLine, failures));
        }
    }

    [Fact]
    public void EventEnds_AreUtcDates()
    {
        using Stream stream = typeof(ValidJsonFilesTest).Assembly.GetManifestResourceStream("event-ends.json")!;
        var ends = JsonSerializer.Deserialize<Dictionary<ushort, DateTime>>(stream, WithComments)!;

        Assert.NotEmpty(ends);
        Assert.All(ends, x => Assert.Equal(DateTimeKind.Utc, x.Value.Kind));
    }

    private static string Unescape(string value) =>
        UnicodeEscapeRegex.Replace(value, match => ((char)Convert.ToInt32(match.Groups[1].Value, 16)).ToString());
    [GeneratedRegex(@"\\u([0-9a-fA-F]{4})", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex UnicodeEscapeRegex { get; }
}
