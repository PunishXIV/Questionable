using Questionable.Controller.GameUi;
using Questionable.Model.Common;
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

    [Theory]
    [InlineData(4551ul, 4551u)]
    [InlineData(1004551ul, 4551u)]
    [InlineData(504551ul, 4551u)]
    [InlineData(2002604ul, 2002604u)]
    public void HoveredItem_DropsQualityOffset(ulong hovered, uint expected) =>
        Assert.Equal(expected, StepFormComponent.BaseItemId(hovered));

    [Fact]
    public void IdList_SkipsPartialText() =>
        Assert.Equal([12u, 345u], StepFormComponent.ParseIds("12, 345,  x,"));

    [Fact]
    public void EveryStepType_HasItsOwnHelp()
    {
        string fallback = StepFormComponent.TypeHelp(EInteractionType.None);
        Assert.All(Enum.GetValues<EInteractionType>().Where(x => x != EInteractionType.None),
            type => Assert.NotEqual(fallback, StepFormComponent.TypeHelp(type)));
    }

    [Fact]
    public void MissingZoneAndTarget_AreProblems()
    {
        var step = new QuestStep(EInteractionType.Interact, null, null, 0);
        Assert.Equal(2, StepFormComponent.Problems(step).Count);
        Assert.Empty(StepFormComponent.Problems(new QuestStep(EInteractionType.Interact, 1001234, null, 132)));
    }

    [Fact]
    public void ItemlessCraft_IsProblem() =>
        Assert.Single(StepFormComponent.Problems(new QuestStep(EInteractionType.Craft, null, null, 132)));

    [Fact]
    public void OwnedItemSkip_NotNeeded()
    {
        var step = new QuestStep(EInteractionType.Craft, null, null, 132)
        {
            ItemId = 5371,
            ItemCount = 1,
            SkipConditions = new() { StepIf = new() { Item = new() { NotInInventory = false } } },
        };
        Assert.Single(StepFormComponent.Problems(step));
        Assert.Empty(StepFormComponent.Problems(step, EAlliedSociety.Ixal));
    }

    [Fact]
    public void ItemSkipWithoutItem_DoesNothing()
    {
        var step = new QuestStep(EInteractionType.Gather, null, null, 132)
        {
            SkipConditions = new() { StepIf = new() { Item = new() { NotInInventory = false } } },
        };
        Assert.Single(StepFormComponent.Problems(step));
    }

    [Fact]
    public void OwnAetheryteSkip_NotNeeded()
    {
        var step = new QuestStep(EInteractionType.AttuneAetheryte, 1, null, 132)
        {
            Aetheryte = EAetheryteLocation.Limsa,
            SkipConditions = new() { StepIf = new() { AetheryteUnlocked = EAetheryteLocation.Limsa } },
        };
        Assert.Single(StepFormComponent.Problems(step));
    }

    [Fact]
    public void GilPurchaseVendor_NotNeeded()
    {
        var step = new QuestStep(EInteractionType.PurchaseItem, 1000718, null, 132) { ItemId = 2586, ItemCount = 1 };
        Assert.Single(StepFormComponent.Problems(step, soldForGil: _ => true));
        Assert.Empty(StepFormComponent.Problems(step, soldForGil: _ => false));
    }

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
