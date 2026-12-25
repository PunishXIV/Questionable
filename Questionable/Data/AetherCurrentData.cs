using System.Collections.Immutable;
using Lumina.Excel.Sheets;
using Questionable.AutoGen;
namespace Questionable.Data;

[RegisterSingleton]
internal sealed class AetherCurrentData(QuestGameData gameData)
{
    internal readonly record struct Spot(uint Id, uint DataId, Vector3 Position);

    private readonly ImmutableDictionary<uint, ImmutableList<uint>> _overworldCurrents = gameData.GameData.GetExcelSheet<AetherCurrentCompFlgSet>()!
            .Where(x => x.RowId > 0 && x.Territory.IsValid)
            .ToImmutableDictionary(
                x => x.Territory.RowId,
                x => x.AetherCurrents
                    .Where(y => y.RowId > 0 && y.Value.Quest.RowId == 0)
                    .Select(y => y.RowId)
                    .ToImmutableList()
            );

    private readonly Lazy<Dictionary<uint, uint>> _objects = new(() => gameData.GameData.GetExcelSheet<EObj>()!
        .Where(x => x.Data.RowId != 0 && gameData.GameData.GetExcelSheet<AetherCurrent>()!.HasRow(x.Data.RowId))
        .GroupBy(x => x.Data.RowId)
        .ToDictionary(x => x.Key, x => x.First().RowId));

    public IReadOnlyList<Spot> Spots(uint territoryId)
    {
        List<Spot> left = [];
        foreach (uint id in _overworldCurrents.GetValueOrDefault(territoryId, []))
        {
            if (_objects.Value.TryGetValue(id, out uint dataId) &&
                gameData.LevelsForObject(dataId).Where(x => x.Territory.RowId == territoryId).Cast<Level?>().FirstOrDefault() is { } place)
                left.Add(new(id, dataId, new(place.X, place.Y, place.Z)));
        }

        List<Spot> route = [];
        while (left.Count > 0)
        {
            Spot next = route.Count == 0 ? left[0] : left.MinBy(x => Vector3.Distance(x.Position, route[^1].Position));
            left.Remove(next);
            route.Add(next);
        }

        return route;
    }

    public bool IsValid(uint territoryId, uint currentId)
    {
        return _overworldCurrents.TryGetValue(territoryId, out ImmutableList<uint>? currentIds) &&
               currentIds.Contains(currentId);
    }
}
