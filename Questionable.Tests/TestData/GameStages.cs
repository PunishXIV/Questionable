using Questionable.AutoGen;
using Questionable.Data;
using Questionable.Domain;

namespace Questionable.Tests.TestData;

internal static class GameStages
{
    internal static StageTargets Create(QuestGameData gameData) => new(gameData, new QuestUses(gameData));
}
