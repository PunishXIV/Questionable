using System.Globalization;
using Questionable.AutoGen;
using Questionable.Data;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AetherCurrentZoneFileTests
{
    private static IEnumerable<EmbeddedQuest> Resources() =>
        typeof(EmbeddedQuest).Assembly.GetManifestResourceNames()
            .Where(x => x.StartsWith("QuestPaths/", StringComparison.Ordinal) && x.EndsWith(".json", StringComparison.Ordinal))
            .Select(x => new EmbeddedQuest(x));

    [GameDataFact]
    public void ZoneFiles_CoverEveryCurrent()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        AetherCurrentData currents = new(gameData);
        Dictionary<ushort, QuestStep[]> zones = [];
        foreach (EmbeddedQuest embedded in Resources().Where(x => x.ShortName.StartsWith('C')))
        {
            ushort zone = ushort.Parse(embedded.ShortName[1..embedded.ShortName.IndexOf('_', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
            zones[zone] = [.. QuestTestData.LoadQuest(new AetherCurrentId(zone), embedded).Root.QuestSequence.Single().Steps];
        }

        Assert.Equal(QuestData.AetherCurrentZoneQuests.Keys.Order(), zones.Keys.Order());
        foreach ((ushort zone, QuestStep[] steps) in zones)
        {
            Assert.Equal(currents.Spots(zone).Select(x => x.Id).Order(), steps.Select(x => x.AetherCurrentId!.Value).Order());
            Assert.All(steps, x => Assert.Equal(zone, x.TerritoryId));
        }
    }

    [Fact]
    public void ZoneFiles_OnlyAttune()
    {
        foreach (EmbeddedQuest embedded in Resources().Where(x => x.ShortName.StartsWith('C')))
        {
            ushort zone = ushort.Parse(embedded.ShortName[1..embedded.ShortName.IndexOf('_', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
            Assert.All(QuestTestData.LoadQuest(new AetherCurrentId(zone), embedded).Root.QuestSequence.Single().Steps,
                x => Assert.Equal(EInteractionType.AttuneAetherCurrent, x.InteractionType));
        }
    }
}
