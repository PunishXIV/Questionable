using System.Text.Json.Nodes;
using Questionable.Model.Questing;
using Questionable.Validation.Validators;
using Questionable.Windows.PathEditorComponents;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class PathEditorSessionTests
{
    private static readonly JsonSchemaValidator Schema = new();

    [Fact]
    public void ValidJson_BecomesStep()
    {
        List<string> errors = [];
        QuestStep? step = PathEditorSession.ReadStep(
            """{ "DataId": 1001234, "Position": [1, 2, 3], "TerritoryId": 132, "InteractionType": "Interact", "$": "note" }""",
            Schema.CheckStep, errors);

        Assert.Empty(errors);
        Assert.Equal(1001234u, step!.DataId);
        Assert.Equal(EInteractionType.Interact, step.InteractionType);
    }

    [Fact]
    public void BrokenJson_KeepsStepAndSaysWhy()
    {
        List<string> errors = [];
        Assert.Null(PathEditorSession.ReadStep("{ \"DataId\": ", Schema.CheckStep, errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void SchemaError_BlocksApply()
    {
        List<string> errors = [];
        Assert.Null(PathEditorSession.ReadStep(
            """{ "TerritoryId": 132, "InteractionType": "NotAType" }""", Schema.CheckStep, errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void MisspelledProperty_BlocksApply()
    {
        List<string> errors = [];
        Assert.Null(PathEditorSession.ReadStep(
            """{ "TerritoryId": 132, "InteractionType": "CompleteQuest", "NextQuestID": 1234 }""", Schema.CheckStep, errors));
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void NonObject_IsRejected()
    {
        List<string> errors = [];
        Assert.Null(PathEditorSession.ReadStep("[1, 2]", _ => [], errors));
        Assert.Single(errors);
    }

    [Fact]
    public void SchemaCheck_PassesCleanStep() =>
        Assert.Empty(Schema.CheckStep(JsonNode.Parse("""{ "TerritoryId": 132, "InteractionType": "WalkTo", "Position": [1, 2, 3] }""")!));
}
