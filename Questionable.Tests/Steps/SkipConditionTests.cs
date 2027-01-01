using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using NSubstitute;
using Questionable.Controller.Steps.Shared;
using Questionable.Controller.Utils;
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

    [Theory]
    [InlineData(0x90, false)]
    [InlineData(0x98, true)]
    public void EnoughDone_Counted(byte ticks, bool expected)
    {
        var work = new QuestWork();
        work.Variables[5] = ticks;

        Assert.Equal(expected, QuestWorkUtils.HasEnough(new(3, [(5, 128), (5, 64), (5, 32), (5, 16), (5, 8)]), new(work)));
    }

    [Theory]
    [InlineData(2012851u, true, true)]
    [InlineData(2012851u, false, false)]
    [InlineData(1008276u, true, false)]
    public void Pickup_SkippedWhileCarrying(uint dataId, bool carrying, bool expected) =>
        Assert.Equal(expected, SkipCondition.AlreadyCarries(new QuestStep { DataId = dataId }, carrying));

    [Fact]
    public void Gather_NoOwnedSkip() =>
        Assert.Null(Create(EInteractionType.Gather));
}
