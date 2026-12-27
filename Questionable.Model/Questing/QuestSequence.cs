using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Serialization;
using Questionable.Model.Common;
using Questionable.Model.Common.Converter;
using Questionable.Model.Questing.Converter;
namespace Questionable.Model.Questing;

public sealed class QuestSequence : IJsonOnDeserialized
{
    [AlwaysSerialize]
    public byte Sequence { get; set; }

    // The zone for steps that don't name their own; cleared once copied into them.
    public uint? TerritoryId { get; set; }

    public string? Comment { get; set; }

    public IList<QuestStep> Steps
    {
        get;
        set
        {
            field = value;
            HasSteps = true;
        }
    } = [];

    // Only next to an empty "Steps": moved into the step taken from game data.
    [JsonConverter(typeof(VectorConverter))]
    public Vector3? Position { get; set; }

    public IReadOnlyDictionary<uint, float[]>? EnemyPositions { get; set; }

    public IList<DialogueChoice> DialogueChoices { get; set; } = [];

    [JsonConverter(typeof(ElementIdConverter))]
    public ElementId? NextQuestId { get; set; }

    public SinglePlayerDutyOptions? SinglePlayerDutyOptions { get; set; }
    public bool? Mount { get; set; }
    public ushort? TargetTerritoryId { get; set; }
    public float? DelaySecondsAtStart { get; set; }
    public IList<ComplexCombatData> ComplexCombatData { get; set; } = [];
    public CombatItemUse? CombatItemUse { get; set; }
    public DutyOptions? DutyOptions { get; set; }
    public SkipConditions? SkipConditions { get; set; }
    public IList<uint> PointMenuChoices { get; set; } = [];

    [JsonIgnore]
    public bool FromGameData { get; set; }

    [JsonIgnore]
    public bool Unfilled { get; set; }

    // A file without "Steps" means nothing to do, "Steps": [] means take the step from game data (3190).
    [JsonIgnore]
    public bool HasSteps { get; private set; }

    public void OnDeserialized()
    {
        if (TerritoryId is not { } territoryId)
            return;

        foreach (QuestStep step in Steps)
        {
            if (step.TerritoryId == 0)
                step.TerritoryId = territoryId;
        }

        TerritoryId = null;
    }

    public QuestStep? FindStep(int step)
    {
        if (step < 0 || step >= Steps.Count)
            return null;

        return Steps[step];
    }

    public QuestStep? LastStep() => Steps.LastOrDefault();
}
