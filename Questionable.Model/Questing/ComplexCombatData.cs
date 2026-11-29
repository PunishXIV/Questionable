using System.Collections.Generic;
namespace Questionable.Model.Questing;

public sealed class ComplexCombatData
{
    public uint DataId { get; set; }
    public uint? NameId { get; set; }

    public uint? MinimumKillCount { get; set; }

    public uint? RewardItemId { get; set; }
    public int? RewardItemCount { get; set; }
    public IList<QuestWorkValue?> CompletionQuestVariablesFlags { get; set; } = [];
    public bool IgnoreQuestMarker { get; set; }
}
