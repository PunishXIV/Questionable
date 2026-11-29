using Questionable.Controller.GameUi;
using Questionable.Model.Questing;
using Questionable.Windows.PathEditorComponents;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class StepFormComponentTests
{
    [Fact]
    public void GameValues_BecomeFlags()
    {
        List<QuestWorkValue?> flags = StepFormComponent.FlagsFrom([0x10, 0, 0x03, 0, 0, 0x21]);

        Assert.Equal(6, flags.Count);
        Assert.Equal((byte)1, flags[0]!.High);
        Assert.Null(flags[0]!.Low);
        Assert.Null(flags[1]);
        Assert.Null(flags[2]!.High);
        Assert.Equal((byte)3, flags[2]!.Low);
        Assert.Equal(EQuestWorkMode.Bitwise, flags[5]!.Mode);
    }

    [Fact]
    public void ZeroGameValues_LeaveNoFlags() =>
        Assert.Empty(StepFormComponent.FlagsFrom([0, 0, 0, 0, 0, 0]));

    [Fact]
    public void IdList_SkipsPartialText() =>
        Assert.Equal([12u, 345u], StepFormComponent.ParseIds("12, 345,  x,"));

    [Fact]
    public void LastPrompt_ComesFirst()
    {
        List<DialogueChoiceHandler.DialogueOption> options =
        [
            new("Q1", "First?", "A1", "One", true),
            new("Q2", "Second?", "A2", "Two", true),
        ];

        Assert.Equal("Q2", StepFormComponent.Sorted(options, "Second?")[0].Prompt);
        Assert.Equal("Q1", StepFormComponent.Sorted(options, null)[0].Prompt);
    }
}
