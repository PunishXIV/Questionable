using System.Numerics;
using Dalamud.Plugin.Services;
using NSubstitute;
using Questionable.AutoGen;
using Questionable.Controller.Steps.Shared;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AetherCurrentZoneTests
{
    private static readonly AetherCurrentId Zone = new(612);
    private readonly FakeQuestGameState _state = new();
    private readonly FakeQuestCatalog _catalog = new();
    private readonly QuestFunctions _functions;

    public AetherCurrentZoneTests()
    {
        _functions = new QuestFunctions(_catalog, _state, new AlliedSocietyData(), new Configuration(), Substitute.For<IChatGui>());
        _catalog.Add(TestQuestInfo.Create(1, "Early"));
        _catalog.Add(TestQuestInfo.Create(2, "Late"));
        _catalog.Add(new AetherCurrentZoneInfo(Zone, "Zone", EExpansionVersion.Stormblood, [10, 11],
            [new(new QuestId(1)), new(new QuestId(2))]), QuestTestData.Seq(0, new QuestStep()));
    }

    [Fact]
    public void Zone_DoneOnlyWhenAllAttuned()
    {
        _state.AetherCurrents.Add(10);
        Assert.False(_functions.IsQuestComplete(Zone));
        Assert.Equal([11u], _functions.GetMissingAetherCurrents(Zone));

        _state.AetherCurrents.Add(11);
        Assert.True(_functions.IsQuestComplete(Zone));
        Assert.Empty(_functions.GetMissingAetherCurrents(Zone));
    }

    [Fact]
    public void Zone_LockedUntilEveryQuestDone()
    {
        _state.Complete.Add(1);
        Assert.True(_functions.IsQuestLocked(Zone).isLocked);

        _state.Complete.Add(2);
        Assert.False(_functions.IsQuestLocked(Zone).isLocked);
    }

    [Fact]
    public void Zone_NeverAccepted() => Assert.False(_functions.IsQuestAccepted(Zone));

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    public void SkipSetting_OnlyAppliesInsideQuests(bool inQuest, bool setting, bool skip)
    {
        ElementId owner = inQuest ? new QuestId(1) : Zone;
        QuestStep step = new() { InteractionType = EInteractionType.AttuneAetherCurrent };
        Assert.Equal(skip, SkipCondition.Executor.ShouldSkipForSetting(owner, step, setting));
    }

    [GameDataFact]
    public void Zones_KnowEverySpot()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        AetherCurrentData currents = new(gameData);

        Assert.All(QuestData.AetherCurrentZoneQuests.Keys, x => Assert.Equal(x >= 1187 ? 10 : 4, currents.Spots(x).Count));
        AetherCurrentData.Spot spot = currents.Spots(397).Single(x => x.Id == 2818057);
        Assert.Equal(2006189u, spot.DataId);
        Assert.True(Vector3.Distance(new(-332.9f, 126.8f, -30f), spot.Position) < 1);
    }

    [GameDataFact]
    public void OpenedZone_HasQuestAfterIt()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);
        StageTargets stages = GameStages.Create(gameData);
        Dictionary<ushort, ushort[]> previous = gameData.Quests.Where(x => x.RowId > 0x10000 && !x.Name.IsEmpty)
            .ToDictionary(x => (ushort)(x.RowId - 0x10000), x => x.PreviousQuest.Where(y => y.RowId > 0x10000).Select(y => (ushort)(y.RowId - 0x10000)).ToArray());
        HashSet<ushort> Before(ushort quest)
        {
            HashSet<ushort> found = [];
            Stack<ushort> open = new([quest]);
            while (open.TryPop(out ushort next))
                foreach (ushort earlier in previous.GetValueOrDefault(next, []).Where(found.Add))
                    open.Push(earlier);
            return found;
        }

        Assert.All(QuestData.AetherCurrentZoneQuests, zone => Assert.Contains(previous.Where(x => x.Value.Any(zone.Value.Contains)),
            x => zone.Value.All(Before(x.Key).Contains) &&
                 stages.For(x.Key, 0) is [{ Type: EInteractionType.AcceptQuest } accept] && accept.Position != Vector3.Zero));
    }
}
