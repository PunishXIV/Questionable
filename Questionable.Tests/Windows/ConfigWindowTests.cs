using Questionable.Windows;
using Xunit;

namespace Questionable.Tests.Windows;

public sealed class ConfigWindowTests
{
    private static readonly (string Page, string? Card, string Text)[] Index =
    [
        ("General", null, "Basics"),
        ("General", "Preferences", "Preferences"),
        ("General", "Preferences", "Mount for travel"),
        ("General", "Preferences", "Mount for travel"),
        ("Rewards", "Between quests", "Repair gear when it breaks"),
        ("Rewards", null, "Mount roulette help"),
    ];

    [Fact]
    public void Match_CountsDistinctTextsPerPage()
    {
        var result = ConfigWindow.Match(Index, "mount");
        Assert.Equal(1, result["General"].Hits);
        Assert.Equal(1, result["Rewards"].Hits);
    }

    [Fact]
    public void Match_MarksOnlyMatchingCards()
    {
        var result = ConfigWindow.Match(Index, "REPAIR");
        Assert.Equal("Rewards", Assert.Single(result.Keys));
        Assert.Equal("Between quests", Assert.Single(result["Rewards"].Cards));
    }

    [Fact]
    public void Match_NoHits_Empty() => Assert.Empty(ConfigWindow.Match(Index, "zzz"));
}
