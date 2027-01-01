using Questionable.Controller;
using Questionable.Model.Questing;

namespace Questionable.Tests.TestData;

internal static class CombatTestData
{
    public static CombatController.CombatData Create(
        EEnemySpawnType spawnType = EEnemySpawnType.AfterInteraction, CombatItemUse? itemUse = null, int sequence = 0) => new()
        {
            ElementId = null,
            Sequence = sequence,
            CompletionQuestVariablesFlags = [],
            SpawnType = spawnType,
            KillEnemyDataIds = [],
            ComplexCombatDatas = [],
            CombatItemUse = itemUse,
        };
}
