// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using Questionable.Model.Questing;
using Questionable.Windows.Common.Ui;
using Questionable.Windows.QuestComponents;
using Xunit;

namespace Questionable.Tests.Windows;

public class QuestStepsComponentTests
{
    [Theory]
    [InlineData(4, 0, false, false, 0, 4)]
    [InlineData(5, 0, false, false, 0, 5)]
    [InlineData(6, 0, false, false, 0, 4)]
    [InlineData(20, 6, false, false, 6, 10)]
    [InlineData(20, 6, true, false, 0, 10)]
    [InlineData(20, 6, false, true, 6, 20)]
    [InlineData(4, 4, false, false, 3, 4)]
    public void Visible_ShowsCurrentAndNext(int count, int current, bool done, bool all, int first, int end) =>
        Assert.Equal((first, end), QuestStepsComponent.Visible(count, current, done, all));

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(2, 1, 2)]
    [InlineData(2, 255, 3)]
    [InlineData(255, 0, 3)]
    public void Flatten_CountsEarlierSteps(byte sequence, int step, int current)
    {
        QuestSequence[] sequences = [Sequence(255, 1), Sequence(0, 1), Sequence(1, 0), Sequence(2, 2)];

        (List<QuestStep> steps, int actual) = QuestStepsComponent.Flatten(sequences, sequence, step);

        Assert.Equal(4, steps.Count);
        Assert.Equal(current, actual);
    }

    [Fact]
    public void FitText_ShortensToTheWidth()
    {
        Assert.Equal("Wolf", QstWidgets.FitText("Wolf", 4f, x => x.Length));
        Assert.Equal("Black...", QstWidgets.FitText("Black Wolf", 9f, x => x.Length));
        Assert.Equal("", QstWidgets.FitText("Wolf", 2f, x => x.Length));
    }

    private static QuestSequence Sequence(byte number, int steps) => new()
    {
        Sequence = number,
        Steps = [.. Enumerable.Range(0, steps).Select(_ => new QuestStep())],
    };
}
