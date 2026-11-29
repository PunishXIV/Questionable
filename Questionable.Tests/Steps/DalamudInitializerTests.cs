using Xunit;

namespace Questionable.Tests.Steps;

public sealed class DalamudInitializerTests
{
    [Theory]
    [InlineData("Not yet ready.", "Not yet ready.", 1, true)]
    [InlineData("Not yet ready.", "Not yet ready.", 6, false)]
    [InlineData("Invalid target.", "Not yet ready.", 1, false)]
    [InlineData("Not yet ready.", null, 0, false)]
    public void SameToast_LoggedOnce(string text, string? last, int seconds, bool repeats) =>
        Assert.Equal(repeats, DalamudInitializer.Repeats(text, last, TimeSpan.FromSeconds(seconds)));
}
