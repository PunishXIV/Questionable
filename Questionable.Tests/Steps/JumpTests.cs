using System.Numerics;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class JumpTests
{
    private static QuestStep JumpStep(Vector3 from, Vector3 to) =>
        new(EInteractionType.Jump, null, from, 820) { JumpDestination = new JumpDestination { Position = to } };

    private static readonly Vector3 Ground = new(60, 82, -37);
    private static readonly Vector3 Ledge = new(63, 84, -36);
    private static readonly Vector3 Top = new(65, 86, -39);

    private static readonly QuestSequence Climb = QuestTestData.Seq(5,
        new QuestStep(EInteractionType.Interact, 1, Ground, 820),
        JumpStep(Ground, Ledge),
        JumpStep(Ledge, Top),
        new QuestStep(EInteractionType.Emote, null, Top, 820),
        JumpStep(Top, Ground),
        new QuestStep(EInteractionType.Interact, 2, new Vector3(200, 82, 0), 820));

    [Fact]
    public void NewMappingTheRealm_TravelsToTheLanding()
    {
        Assert.Equal(Ledge, MoveTo.Goal(JumpStep(Ground, Ledge), Ground, replacesVnavmesh: true));
        Assert.Equal(Ground, MoveTo.Goal(JumpStep(Ground, Ledge), Ground, replacesVnavmesh: false));
        Assert.Equal(Ground, MoveTo.Goal(new QuestStep(EInteractionType.WalkTo, null, Ground, 820), Ground, replacesVnavmesh: true));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(255, 255)]
    public void ChainStart_IsFirstJump(int step, int expected) =>
        Assert.Equal(expected, Jump.ChainStart(Climb, step));

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public void LeadsOn_OnlyToNextSpot(int step, bool expected) =>
        Assert.Equal(expected, Jump.LeadsOn(Climb, Climb.Steps[step]));

    [Theory]
    [InlineData(65, 82, -39, true)]
    [InlineData(65, 85.5f, -39, false)]
    [InlineData(65, 90, -39, false)]
    [InlineData(205, -500, -167, false)]
    public void Missed_OnlyBelowTheLanding(float x, float y, float z, bool expected) =>
        Assert.Equal(expected, Jump.Missed(new Vector3(x, y, z), Top));
}
