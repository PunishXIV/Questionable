using Questionable.Controller.Steps.Shared;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CraftTests
{
    private const uint Ore = 1, Log = 2, Ingot = 100, Scythe = 200;

    private static Craft.Need IngotCraft(int owned = 0) => new(Ingot, 12, owned, 1, [(Ore, 3), (Log, 1)]);

    private static Craft.Need ScytheCraft(int owned = 0) => new(Scythe, 6, owned, 1, [(Ingot, 2), (Log, 1)]);

    [Fact]
    public void HqMiss_TalksToMaterialsNpc()
    {
        QuestStep giver = new(EInteractionType.Interact, 1054676, null, 1187);
        Quest quest = QuestTestData.CreateQuest(new QuestId(5348),
            QuestTestData.Seq(0, new QuestStep(EInteractionType.AcceptQuest, 1054635, null, 1187)),
            QuestTestData.Seq(1, new QuestStep(EInteractionType.WalkTo, 1054676, null, 1187), giver),
            QuestTestData.Seq(255, new QuestStep(EInteractionType.Craft, null, null, 1187)));

        Assert.Same(giver, Craft.MaterialsGiver(quest, 255));
        Assert.Null(Craft.MaterialsGiver(quest, 1));
    }

    [Theory]
    [InlineData(EAlliedSociety.YokHuy, true, true)]
    [InlineData(EAlliedSociety.None, true, false)]
    [InlineData(EAlliedSociety.YokHuy, false, false)]
    public void ShortCraft_RetriesSocietyRecipes(EAlliedSociety society, bool fromRecipe, bool expected) =>
        Assert.Equal(expected, Craft.RetriesCraft(society, fromRecipe));

    [Theory]
    [InlineData(5, 2, 3, "high quality")]
    [InlineData(0, 2, 3, "inventory is full")]
    [InlineData(5, 2, 2, null)]
    public void ShortCraft_NamesReason(int freeSlots, int high, int total, string? expected)
    {
        string? reason = Craft.ShortReason("Birch Lumber", freeSlots, [new(12583, 3, EItemQuality.HQ)],
            x => x.Quality == EItemQuality.HQ ? high : total)?.Shown;
        if (expected == null)
            Assert.Null(reason);
        else
            Assert.Contains(expected, reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData((byte)255, null, true)]
    [InlineData((byte)3, (byte)4, true)]
    [InlineData((byte)255, (byte)255, false)]
    [InlineData(null, null, false)]
    public void HandedInQuest_MovedOn(byte? start, byte? now, bool expected) =>
        Assert.Equal(expected, Craft.MovedOn(start, now));

    [Fact]
    public void NothingCrafted_NeedsAll()
    {
        var needed = Craft.Demand([IngotCraft(), ScytheCraft()]);
        Assert.Equal(36, needed[Ore]);
        Assert.Equal(18, needed[Log]);
    }

    [Fact]
    public void PartsOwned_NeedsOnlyFinal()
    {
        var needed = Craft.Demand([IngotCraft(owned: 12), ScytheCraft()]);
        Assert.Equal(0, needed.GetValueOrDefault(Ore));
        Assert.Equal(6, needed[Log]);
    }

    [Fact]
    public void FinalDone_NeedsNothing()
    {
        Assert.All(Craft.Demand([IngotCraft(), ScytheCraft(owned: 6)]).Values, x => Assert.Equal(0, x));
        Assert.True(Craft.PartDone([IngotCraft(), ScytheCraft(owned: 6)]));
    }

    [Fact]
    public void FinalPartlyDone_NeedsTheRest()
    {
        var needed = Craft.Demand([IngotCraft(), ScytheCraft(owned: 4)]);
        Assert.Equal(12, needed[Ore]);
        Assert.Equal(6, needed[Log]);
        Assert.False(Craft.PartDone([IngotCraft(), ScytheCraft(owned: 4)]));
    }

    [Fact]
    public void UnusedPart_KeepsItsCount()
    {
        Craft.Need other = new(300, 5, 0, 1, [(Ore, 1)]);
        Assert.Equal(5, Craft.Demand([other, ScytheCraft(owned: 6)])[Ore]);
        Assert.False(Craft.PartDone([other, ScytheCraft(owned: 6)]));
    }

    [Fact]
    public void Yield_RoundsCraftsUp() =>
        Assert.Equal(9, Craft.Demand([new(Ingot, 5, 0, 2, [(Ore, 3)])])[Ore]);
}
