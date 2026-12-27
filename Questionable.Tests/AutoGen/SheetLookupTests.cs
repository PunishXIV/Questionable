using Lumina.Excel.Sheets;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class SheetLookupTests(GameDataFixture fixture) : IClassFixture<GameDataFixture>
{
    [GameDataFact]
    public void ItemReward_ToStringGivesTypeAndName()
    {
        Assert.True(fixture.Available, "Game data is required for sheet lookup parity checks.");
        var mountItem = fixture.GameData!.Quests.Module.GetSheet<Item>()
            .First(item => item.ItemAction.Value.Action.RowId == 1322);

        var reward = ItemReward.Create(mountItem, new QuestId(1));

        Assert.NotNull(reward);
        Assert.Equal($"Mount: {reward.Name}", reward.ToString());
    }

    [GameDataFact]
    public void RequiresMount_MatchesMountActionSheet()
    {
        var mountActions = fixture.GameData!.Quests.Module.GetSheet<MountAction>()
            .SelectMany(x => x.Action).Select(x => x.RowId).Where(x => x != 0).ToHashSet();

        foreach (EAction action in Enum.GetValues<EAction>())
            Assert.True(mountActions.Contains((uint)action) == action.RequiresMount(), action.ToString());
    }

    [GameDataFact]
    public void MountSheet_MarksQuestAndAmaroMounts()
    {
        var mounts = fixture.GameData!.Quests.Module.GetSheet<Mount>();

        Assert.Equal(3u, mounts.GetRow(198).FlyingCondition.RowId);
        Assert.Equal(2u, mounts.GetRow(1).FlyingCondition.RowId);
        Assert.True(mounts.GetRow(14).Order < 0);
        Assert.True(mounts.GetRow(1).Order >= 0);
    }

    [GameDataFact]
    public void OldLayerFile_AsksLittleMemory()
    {
        fixture.GameData!.LayerPositions(1, 130);

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Assert.InRange(process.PeakPagedMemorySize64, 1, 40_000_000_000);
    }

    [GameDataFact]
    public void BardingsAndKits_AreRewards()
    {
        var items = fixture.GameData!.Quests.Module.GetSheet<Item>();

        Assert.Equal(EItemRewardType.Barding, ItemReward.Create(items.GetRow(41470), new QuestId(1))?.Type);
        Assert.Equal(EItemRewardType.FramersKit, ItemReward.Create(items.GetRow(40500), new QuestId(1))?.Type);
    }

    [GameDataFact]
    public void CardRewards_KeepItemsAndOrder()
    {
        Assert.True(fixture.Available, "Game data is required for sheet lookup parity checks.");
        var excel = fixture.GameData!.Quests.Module;
        var cards = excel.GetSheet<TripleTriadCardResident>().ToArray();
        var items = excel.GetSheet<Item>().ToArray();
        var indexed = QuestData.CreateCardRewardLookup(cards, items);

        foreach (uint questId in cards.Select(card => card.Quest.RowId).Distinct())
        {
            var expected = cards.Where(card => card.Quest.RowId == questId)
                .Select(card => items.Where(item => item.ItemAction.Value.Action.RowId == 3357 &&
                                                   item.AdditionalData.RowId == card.RowId)
                    .Select(item => (Item?)item).FirstOrDefault())
                .Where(item => item.HasValue)
                .Select(item => item!.Value.RowId);
            Assert.Equal(expected, indexed[questId].Select(item => item.RowId));
        }
        Assert.Empty(indexed[uint.MaxValue]);
    }
}
