using System.Numerics;
using Questionable.Controller.Steps.Movement;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class JumpTests
{
    private static readonly Vector3 Ground = new(60, 82, -37);
    private static readonly Vector3 Ledge = new(63, 84, -36);

    [Fact]
    public void Jump_TravelsToTheLanding()
    {
        QuestStep jump = new(EInteractionType.Jump, null, Ground, 820) { JumpDestination = new JumpDestination { Position = Ledge } };

        Assert.Equal(Ledge, MoveTo.Goal(jump, Ground));
        Assert.Equal(Ground, MoveTo.Goal(new QuestStep(EInteractionType.WalkTo, null, Ground, 820), Ground));
    }
}
