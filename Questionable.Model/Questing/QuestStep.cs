using System.Collections.Generic;
using System.Numerics;
using System.Text.Json.Serialization;
using Questionable.Model.Common;
using Questionable.Model.Common.Converter;
using Questionable.Model.Questing.Converter;
namespace Questionable.Model.Questing;

public sealed class QuestStep
{
    public const float DefaultStopDistance = 3f;

    [JsonConstructor]
    public QuestStep()
    {
    }

    public QuestStep(EInteractionType interactionType, uint? dataId, Vector3? position, uint territoryId)
    {
        InteractionType = interactionType;
        DataId = dataId;
        Position = position;
        TerritoryId = territoryId;
    }

    public uint? DataId { get; set; }

    [JsonConverter(typeof(VectorConverter))]
    public Vector3? Position { get; set; }

    public float? StopDistance { get; set; }
    public uint TerritoryId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public EInteractionType InteractionType { get; set; }

    [JsonIgnore]
    public bool Ambush { get; set; }

    [JsonIgnore]
    public EnoughDone? Enough { get; set; }

    public float? NpcWaitDistance { get; set; }
    public bool? Mount { get; set; }
    public ushort? TargetTerritoryId { get; set; }
    public float? DelaySecondsAtStart { get; set; }
    public uint? PickUpItemId { get; set; }

    public bool Disabled { get; set; }
    public EItemQuality ItemQuality { get; set; } = EItemQuality.Any;
    public string? Comment { get; set; }

    public EAetheryteLocation? Aetheryte { get; set; }

    [JsonConverter(typeof(AethernetShardConverter))]
    public EAetheryteLocation? AethernetShard { get; set; }

    public uint? AetherCurrentId { get; set; }

    public uint? ItemId { get; set; }
    public bool? GroundTarget { get; set; }
    public int? ItemCount { get; set; }

    public EEmote? Emote { get; set; }
    public ChatMessage? ChatMessage { get; set; }
    public EAction? Action { get; set; }
    public EStatus? Status { get; set; }
    public EExtendedClassJob TargetClass { get; set; } = EExtendedClassJob.None;
    public uint? TaxiStandId { get; set; }
    public uint? PetId { get; set; }
    public byte? Battlehorn { get; set; }

    public EEnemySpawnType? EnemySpawnType { get; set; }
    public IList<uint> KillEnemyDataIds { get; set; } = [];
    public IList<ComplexCombatData> ComplexCombatData { get; set; } = [];
    public CombatItemUse? CombatItemUse { get; set; }
    public float? CombatDelaySecondsAtStart { get; set; }

    public JumpDestination? JumpDestination { get; set; }
    public DutyOptions? DutyOptions { get; set; }
    public SinglePlayerDutyOptions? SinglePlayerDutyOptions { get; set; }
    public byte SinglePlayerDutyIndex => SinglePlayerDutyOptions?.Index ?? 0;
    public SkipConditions? SkipConditions { get; set; }

    public IList<IList<QuestWorkValue>?> RequiredQuestVariables { get; set; } = [];
    public IList<EExtendedClassJob> RequiredCurrentJob { get; set; } = [];
    public IList<EExtendedClassJob> RequiredQuestAcceptedJob { get; set; } = [];
    public IList<GatheredItem> ItemsToGather { get; set; } = [];
    public ushort? GatheringPoint { get; set; }
    public IList<QuestWorkValue?> CompletionQuestVariablesFlags { get; set; } = [];
    public IList<DialogueChoice> DialogueChoices { get; set; } = [];
    public IList<uint> PointMenuChoices { get; set; } = [];
    public PurchaseMenu? PurchaseMenu { get; set; }

    [JsonConverter(typeof(ElementIdConverter))]
    public ElementId? PickUpQuestId { get; set; }

    [JsonConverter(typeof(ElementIdConverter))]
    public ElementId? TurnInQuestId { get; set; }

    [JsonConverter(typeof(ElementIdConverter))]
    public ElementId? NextQuestId { get; set; }

    public float CalculateActualStopDistance()
    {
        if (StopDistance is { } stopDistance)
            return stopDistance;

        return InteractionType switch
        {
            EInteractionType.WalkTo => 0.25f,
            EInteractionType.AttuneAetheryte or EInteractionType.RegisterFreeOrFavoredAetheryte => 10f,
            var _ => DefaultStopDistance,
        };
    }
}
