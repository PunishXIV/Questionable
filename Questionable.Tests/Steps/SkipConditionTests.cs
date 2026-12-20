using NSubstitute;
using Questionable.Controller.Steps.Shared;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class SkipConditionTests
{
    private static SkipCondition.Task? Create(EInteractionType type, EAlliedSociety society = EAlliedSociety.None)
    {
        var step = new QuestStep { InteractionType = type, ItemId = 5371, ItemCount = 1 };
        var (quest, sequence, created) = QuestTestData.FactoryContext(new QuestId(168), 255, step);
        quest.Info.AlliedSociety.Returns(society);
        return new SkipCondition.Factory(null!).CreateTask(quest, sequence, created) as SkipCondition.Task;
    }

    [Fact]
    public void Craft_SkipsWhenOwned() =>
        Assert.True(Create(EInteractionType.Craft)?.SkipWhenOwned);

    [Fact]
    public void Purchase_SkipsWhenOwned() =>
        Assert.True(Create(EInteractionType.PurchaseItem)?.SkipWhenOwned);

    [Fact]
    public void HandInStop_SkipsWhenOwned() =>
        Assert.True(Create(EInteractionType.WaitForManualProgress)?.SkipWhenOwned);

    [Fact]
    public void PlainStop_NoOwnedSkip()
    {
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(168), 255,
            new QuestStep { InteractionType = EInteractionType.WaitForManualProgress });

        Assert.Null(new SkipCondition.Factory(null!).CreateTask(quest, sequence, step));
    }

    [Fact]
    public void IxalCraft_NoOwnedSkip() =>
        Assert.Null(Create(EInteractionType.Craft, EAlliedSociety.Ixal));

    [Theory]
    [InlineData(EInteractionType.AttuneAetheryte)]
    [InlineData(EInteractionType.AttuneAethernetShard)]
    public void PlainAttune_ChecksUnlock(EInteractionType type)
    {
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(832), 2, new QuestStep { InteractionType = type });

        Assert.NotNull(new SkipCondition.Factory(null!).CreateTask(quest, sequence, step));
    }

    [Fact]
    public void OldNavigationStep_ChecksSkip()
    {
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(303), 1, new QuestStep
        {
            InteractionType = EInteractionType.Jump,
            SkipConditions = new() { StepIf = new() { NewMappingTheRealm = true } },
        });

        Assert.NotNull(new SkipCondition.Factory(null!).CreateTask(quest, sequence, step));
    }

    [Fact]
    public void Gather_NoOwnedSkip() =>
        Assert.Null(Create(EInteractionType.Gather));
}
