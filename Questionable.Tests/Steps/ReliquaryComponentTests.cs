using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Questionable.Windows.QuestComponents;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ReliquaryComponentTests
{
    [Theory]
    [InlineData(5455, 255, new uint[] { 50059 })]
    [InlineData(357, 255, new uint[] { 9510, 9511 })]
    [InlineData(4039, 255, new uint[] { 32957, 32958 })]
    [InlineData(2396, 4, new uint[] { 16932 })]
    [InlineData(2396, 5, new uint[0])]
    [InlineData(2328, 2, new uint[0])]
    [InlineData(2328, 1, null)]
    public void ManualSteps_NameWhatIsMissing(ushort questId, byte sequence, uint[]? expected) =>
        Assert.Equal(expected, ReliquaryComponent.MissingItems(StepsOf(questId, sequence), _ => 0));

    [Fact]
    public void OwnedItems_AreNotMissing()
    {
        Assert.Equal([9511], ReliquaryComponent.MissingItems(StepsOf(357, 255), x => x == 9510 ? 99 : 0));
        Assert.Null(ReliquaryComponent.MissingItems(StepsOf(357, 255), _ => 9999));
    }

    private static IList<QuestStep> StepsOf(ushort questId, byte sequence) => QuestTestData.LoadQuest(new QuestId(questId),
            new EmbeddedQuest(typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
                .Single(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal) && x.Contains($"/{questId}_", StringComparison.Ordinal))))
        .Root.QuestSequence.Single(x => x.Sequence == sequence).Steps;
}
