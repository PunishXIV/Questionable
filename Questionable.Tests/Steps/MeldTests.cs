using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;
using Questionable.Domain;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;
using Quest = Lumina.Excel.Sheets.Quest;

namespace Questionable.Tests.Steps;

public sealed class MeldTests(GameDataFixture fixture) : IClassFixture<GameDataFixture>
{
    private static readonly Meld.Wish TwoNamed = new(1740, false, [50, 50], [1, 2]);
    private static readonly Meld.Wish Any = new(1827, false, [], [1, 2]);

    [Fact]
    public void NamedMateria_CountsOnlyItself()
    {
        Assert.Equal([50u, 50u], TwoNamed.Left([]));
        Assert.Equal([50u], TwoNamed.Left([50, 7]));
        Assert.Empty(TwoNamed.Left([50, 50]));
    }

    [Fact]
    public void AnyMateria_OneIsEnough()
    {
        Assert.Equal([1u, 2u], Any.Left([]));
        Assert.Empty(Any.Left([99]));
    }

    [Fact]
    public void Missing_ListsGearAndMateria()
    {
        Assert.Equal([(1740u, 1), (50u, 1)], TwoNamed.Missing(hasGear: false, [50, 50], _ => 1));
        Assert.Empty(TwoNamed.Missing(hasGear: true, [50], _ => 1));
        Assert.Equal([(0u, 1)], Any.Missing(hasGear: true, [1, 2], _ => 0));
        Assert.Empty(Any.Missing(hasGear: true, [1, 2], x => x == 2 ? 1 : 0));
    }

    [Theory]
    [InlineData(EInteractionType.Interact, 7u, true)]
    [InlineData(EInteractionType.CompleteQuest, 7u, true)]
    [InlineData(EInteractionType.Interact, 8u, false)]
    [InlineData(EInteractionType.Craft, 7u, false)]
    public void HandIn_IsTheTalkWithItsNpc(EInteractionType type, uint dataId, bool expected) =>
        Assert.Equal(expected, Meld.IsHandIn(new QuestStep { InteractionType = type, DataId = dataId }, 7));

    [Theory]
    [InlineData(InventoryType.Inventory3, AgentMateriaAttach.FilterCategory.Inventory)]
    [InlineData(InventoryType.ArmoryOffHand, AgentMateriaAttach.FilterCategory.ArmouryWeapon)]
    [InlineData(InventoryType.ArmoryBody, AgentMateriaAttach.FilterCategory.ArmouryHeadBodyHands)]
    [InlineData(InventoryType.ArmoryLegs, AgentMateriaAttach.FilterCategory.ArmouryLegsFeet)]
    [InlineData(InventoryType.ArmoryRings, AgentMateriaAttach.FilterCategory.ArmouryWristRing)]
    [InlineData(InventoryType.EquippedItems, AgentMateriaAttach.FilterCategory.Equipped)]
    public void Gear_IsOnItsTab(InventoryType container, AgentMateriaAttach.FilterCategory tab) =>
        Assert.Equal(tab, MeldWindow.TabOf(container));

    [GameDataFact]
    public void MeldQuests_MatchTheGame()
    {
        MeldTargets targets = new(fixture.GameData!);
        var materia = fixture.GameData!.GameData.GetExcelSheet<Materia>()!;
        var items = fixture.GameData.GameData.GetExcelSheet<Item>()!;
        Dictionary<ushort, (byte Stage, bool HighQuality, string Named)> found = [];
        foreach (Quest quest in fixture.GameData.Quests.Where(x => x.RowId > 0x10000))
        {
            ushort id = (ushort)(quest.RowId - 0x10000);
            foreach (byte stage in Enumerable.Range(0, 256).Select(x => (byte)x))
            {
                foreach (MeldTargets.MeldItem item in targets.For(id, stage))
                {
                    Meld.Wish wish = Meld.WishFor(item, materia, items.GetRow(item.ItemId).LevelItem.RowId);
                    Assert.Contains(PathOf(id).Root.QuestSequence.Single(x => x.Sequence == stage).Steps, x => Meld.IsHandIn(x, item.NpcId));
                    Assert.True(found.TryAdd(id, (stage, wish.HighQuality, string.Join(", ", wish.Named.Select(x => items.GetRow(x).Name.ExtractText())))));
                    Assert.All(wish.AnyOf, x => Assert.EndsWith(" I", items.GetRow(x).Name.ExtractText(), StringComparison.Ordinal));
                    Assert.NotEmpty(wish.AnyOf);
                }
            }
        }

        Assert.Equal(23, found.Count);
        Assert.Equal((255, false, ""), found[142]);
        Assert.Equal((3, true, "Savage Might Materia III"), found[302]);
        Assert.Equal((3, false, "Quicktongue Materia III, Quicktongue Materia III"), found[1127]);
        Assert.Equal(7, found.Values.Count(x => x is { Stage: 255, HighQuality: false, Named: "" }));
        Assert.Equal(6, found.Values.Count(x => x.HighQuality && x.Named.EndsWith(" III", StringComparison.Ordinal)));
    }

    private static Questionable.Domain.Quest PathOf(ushort id) => QuestTestData.LoadQuest(new QuestId(id),
        new EmbeddedQuest(typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
            .Single(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal) && x.Contains($"/{id}_", StringComparison.Ordinal))));
}
