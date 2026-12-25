using Xunit;

namespace Questionable.Tests.AutoGen;

public sealed class GameFactsFactAttribute : FactAttribute
{
    public GameFactsFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameFactsTests.WriteEnvVar)))
            Skip = $"Set {GameFactsTests.WriteEnvVar} to the path of QuestPaths/game-facts.json to rewrite it.";
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar)) &&
                 GameDataFixture.FindInstalledSqPackDirectory() == null)
            Skip = $"No FFXIV installation found; set {GameDataFixture.GamePathEnvVar} to run this test.";
    }
}
