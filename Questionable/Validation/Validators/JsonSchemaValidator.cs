using System.Text.Json.Nodes;
using Json.Schema;
using Questionable.QuestPaths;
namespace Questionable.Validation.Validators;

// Also the IQuestValidator singleton through a factory forward in QuestionablePlugin.
[RegisterSingleton]
internal sealed class JsonSchemaValidator : IQuestValidator
{
    private readonly Dictionary<ElementId, JsonNode> _questNodes = [];
    private JsonSchema? _questSchema;

    public JsonSchemaValidator()
    {
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-aethernetshard.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonAethernetShardStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-aetheryte.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonAetheryteStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-classjob.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonClassJobStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-completionflags.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonCompletionFlagsStream).AsTask().Result);
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-vector3-v2.json"),
            JsonSchema.FromStream(AssemblyModelLoader.CommonVector3Stream).AsTask().Result);
    }

    public IEnumerable<ValidationIssue> Validate(Quest quest)
    {
        _questSchema ??= JsonSchema.FromStream(AssemblyQuestLoader.QuestSchemaStream).AsTask().Result;

        if (_questNodes.TryGetValue(quest.Id, out JsonNode? questNode))
        {
            EvaluationResults evaluationResult = _questSchema.Evaluate(questNode, new()
            {
                Culture = CultureInfo.InvariantCulture,
                OutputFormat = OutputFormat.List
            });
            if (!evaluationResult.IsValid)
            {
                yield return new()
                {
                    ElementId = quest.Id,
                    Sequence = null,
                    Step = null,
                    Type = EIssueType.InvalidJsonSchema,
                    Severity = EIssueSeverity.Error,
                    Description = _L("JSON Validation failed")
                };
            }
        }
    }

    // The schema describes whole quest files, so the step is checked inside a minimal one.
    internal List<string> CheckStep(JsonNode step)
    {
        _questSchema ??= JsonSchema.FromStream(AssemblyQuestLoader.QuestSchemaStream).AsTask().Result;
        JsonObject quest = new()
        {
            ["$schema"] = QuestPathJson.SchemaUrl,
            ["Author"] = "-",
            ["QuestSequence"] = new JsonArray(new JsonObject { ["Sequence"] = 0, ["Steps"] = new JsonArray(step.DeepClone()) }),
        };
        EvaluationResults result = _questSchema.Evaluate(quest, new()
        {
            Culture = CultureInfo.InvariantCulture,
            OutputFormat = OutputFormat.List
        });
        if (result.IsValid)
            return [];

        List<string> errors = [.. result.Details
            .Where(x => x is { IsValid: false, HasErrors: true } &&
                        !x.EvaluationPath.ToString().Contains("/if/", StringComparison.Ordinal))
            .SelectMany(x => x.Errors!.Select(e => StepLocation(x.InstanceLocation.ToString()) + e.Value))
            .Distinct()];
        return errors.Count > 0 ? errors : [_L("The step doesn't match the path schema.")];
    }

    private static string StepLocation(string location)
    {
        string inStep = location.Replace("/QuestSequence/0/Steps/0", "", StringComparison.Ordinal).TrimStart('/');
        return inStep.Length == 0 ? "" : inStep + ": ";
    }

    public void Reset() => _questNodes.Clear();

    public void Enqueue(ElementId elementId, JsonNode questNode) => _questNodes[elementId] = questNode;
}
