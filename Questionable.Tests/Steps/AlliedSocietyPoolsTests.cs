using Questionable.Functions;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AlliedSocietyPoolsTests
{
    [Fact]
    public void RankUpDay_KeepsOldRankSet() =>
        Assert.Equal([(4, false), (5, true)], AlliedSocietyQuestFunctions.Pools(5, rankedUp: true));

    [Fact]
    public void NormalDay_UsesCurrentRank() =>
        Assert.Equal([(5, false)], AlliedSocietyQuestFunctions.Pools(5, rankedUp: false));

    [Fact]
    public void FirstRank_HasNoOldSet() =>
        Assert.Equal([(1, false)], AlliedSocietyQuestFunctions.Pools(1, rankedUp: true));

    [Fact]
    public void RankUpDay_UsesNewRank()
    {
        (ushort Id, byte Group)[] dailies =
            [(1257, 1), (1258, 1), (1259, 1), (1260, 2), (1261, 2), (1263, 2), (1264, 2), (1262, 3), (1265, 3), (1266, 3)];
        List<QuestInfo> quests = [.. dailies.Select(x => TestQuestInfo.Create(x.Id)
            .With(nameof(QuestInfo.AlliedSocietyQuestGroup), x.Group)
            .With(nameof(QuestInfo.AlliedSocietyRank), (EAlliedSocietyRank)1))];

        Assert.Equal([1261, 1263, 1264],
            AlliedSocietyQuestFunctions.OfferedQuests(quests, 42, outranksAll: true, currentRank: 2, rankedUp: true)
                .Select(x => (int)x.Value).Order());
    }
}
