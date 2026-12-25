using Questionable.Controller.Steps.Interactions;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class InteractMarkerTests
{
    [Theory]
    [InlineData(EInteractionType.AcceptQuest, 212, true)]
    [InlineData(EInteractionType.AcceptQuest, 351, true)]
    [InlineData(EInteractionType.AcceptQuest, 132, false)]
    [InlineData(EInteractionType.Interact, 351, false)]
    public void PickUp_SkipsMarkerInScionZones(EInteractionType type, ushort zone, bool expected) =>
        Assert.Equal(expected, Interact.SkipsMarkerCheck(new QuestStep(type, 1058995, null, zone)));
}
