using Lumina.Text.ReadOnly;
using Questionable.Data;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class DataManagerExtensionsTests
{
    private const string OverCap =
        "Warning: You will not be able to receive all the following:<br><if([lnum2>0],<br>  Allagan Tomestones,)><br><br>Do you still wish to proceed?";

    [Theory]
    [InlineData("Warning: You will not be able to receive all the following:\n\n  Allagan Tomestones\n\nDo you still wish to proceed?")]
    [InlineData("Warning: You will not be able to receive all the following:  Allagan TomestonesDo you still wish to proceed?")]
    public void PromptPattern_MatchesAcrossLines(string live) =>
        Assert.Matches(ReadOnlySeString.FromMacroString(OverCap).ToRegex(), live);
}
