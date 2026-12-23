using NSubstitute;
using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TeleportTaskDetectorTests
{
    private const uint Here = 129;

    [Fact]
    public void TravelToOtherZone_IsUpcoming()
    {
        Travel.Task travel = new(132, null, null);
        Assert.Same(travel, TeleportTaskDetector.GetUpcoming(null, travel, Here));
    }

    [Fact]
    public void TravelInThisZone_IsNotUpcoming() =>
        Assert.Null(TeleportTaskDetector.GetUpcoming(null, new Travel.Task(Here, System.Numerics.Vector3.One, null), Here));

    [Fact]
    public void QueuedQuestItem_IsNotUpcoming() =>
        Assert.Null(TeleportTaskDetector.GetUpcoming(null, Item(2001234), Here));

    [Fact]
    public void OtherTask_IsNotUpcoming() =>
        Assert.Null(TeleportTaskDetector.GetUpcoming(null, Substitute.For<ITask>(), Here));

    private static UseItem.IUseTask Item(uint itemId)
    {
        UseItem.IUseTask item = Substitute.For<UseItem.IUseTask>();
        item.ItemId.Returns(itemId);
        return item;
    }
}
