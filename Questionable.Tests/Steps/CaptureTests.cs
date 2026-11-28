using Questionable.Controller.Steps.Interactions;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class CaptureTests
{
    [Theory]
    [InlineData(false, 0.5f, 0.6f, 2, 2, true)]
    [InlineData(false, 0.9f, 0.6f, 2, 2, false)]
    [InlineData(false, 0.9f, 1f, 2, 2, true)]
    [InlineData(true, 0.5f, 0.6f, 2, 2, false)]
    [InlineData(false, 0.5f, 0.6f, 3, 2, false)]
    public void ShouldCapture_ChecksHpLevelAndUse(bool used, float hp, float threshold, byte target, short player,
        bool expected) =>
        Assert.Equal(expected, Capture.Executor.ShouldCapture(used, hp, threshold, target, player));

    [Theory]
    [InlineData(0f, 0.3f)]
    [InlineData(0.2f, 0.3f)]
    [InlineData(0.4f, 0.5f)]
    public void CaptureAt_StaysAboveOneHit(float biggestHit, float expected) =>
        Assert.Equal(expected, Capture.Executor.CaptureAt(0.3f, biggestHit), 3);
}
