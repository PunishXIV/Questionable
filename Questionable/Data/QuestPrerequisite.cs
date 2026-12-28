namespace Questionable.Data;

internal abstract record QuestPrerequisite
{
    public abstract string? GetUnmetReason(IPrerequisiteState state);
}

internal sealed record AchievementPrerequisite(params int[] AchievementIds) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        state.IsAchievementComplete(AchievementIds)
            ? null
            : _LF("Needs achievement: {0}", string.Join(", ", AchievementIds.Select(state.AchievementName)));
}

internal sealed record MountsPrerequisite(params ushort[] MountIds) : QuestPrerequisite
{
    private const int ShownNames = 2;

    public override string? GetUnmetReason(IPrerequisiteState state)
    {
        ushort[] missing = MountIds.Where(x => !state.IsMountUnlocked(x)).ToArray();
        if (missing.Length == 0)
            return null;

        string names = string.Join(", ", missing.Take(ShownNames).Select(state.MountName));
        return missing.Length > ShownNames
            ? _LF("Needs mounts: {0} (+{1})", names, missing.Length - ShownNames)
            : _LF("Needs mounts: {0}", names);
    }
}

internal sealed record ChocoboRankPrerequisite(byte Rank) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        state.HasRetiredChocobo || state.ChocoboRacingRank >= Rank ? null : _LF("Needs chocobo racing rank {0}", Rank);
}

internal sealed record UnlockLinkPrerequisite(ushort UnlockLinkId) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        state.IsUnlockLinkUnlocked(UnlockLinkId) ? null : _L("Needs an earlier unlock");
}

internal sealed record DeliveryRankPrerequisite(byte NpcRowId, byte Rank) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        state.GetDeliveryRank(NpcRowId) >= Rank ? null : _LF("Needs custom delivery rank {0}", Rank);
}

internal sealed record AnyQuestPrerequisite(params ushort[] QuestIds) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        QuestIds.Any(state.IsQuestComplete) ? null : _L("Needs a level 50 job quest");
}

internal sealed record DomanEnclavePrerequisite(byte Milestone) : QuestPrerequisite
{
    public override string? GetUnmetReason(IPrerequisiteState state) =>
        state.DomanEnclaveMilestone >= Milestone ? null : _L("Needs Doman Enclave progress");
}

internal sealed record KomraProgressPrerequisite(uint Needed) : QuestPrerequisite
{
    public const uint ProgressItemId = 33138;

    public override string? GetUnmetReason(IPrerequisiteState state)
    {
        uint current = state.GetCurrencyCount(ProgressItemId);
        return current >= Needed ? null : _LF("Needs the repeatable Komra quests ({0}/{1})", current, Needed);
    }
}

internal sealed record KomraRepeatablePrerequisite(ushort KonoggQuestId, uint Limit) : QuestPrerequisite
{
    private const uint ProgressPerRun = 10;

    public override string? GetUnmetReason(IPrerequisiteState state)
    {
        uint current = state.GetCurrencyCount(KomraProgressPrerequisite.ProgressItemId);
        if (current >= Limit)
            return _L("Gives no more Komra progress");
        return current < Limit - ProgressPerRun || state.IsQuestComplete(KonoggQuestId)
            ? null
            : _LF("Needs quest: {0}", state.QuestName(KonoggQuestId));
    }
}

internal static class PreviousQuestReason
{
    private const int ShownNames = 2;

    public static string Format(bool anyOf, IReadOnlyList<string> missingNames)
    {
        if (missingNames.Count == 0)
            return _L("Previous quest");

        string names = string.Join(", ", missingNames.Take(ShownNames));
        int hidden = missingNames.Count - ShownNames;
        if (anyOf)
            return hidden > 0 ? _LF("Needs one of: {0} (+{1})", names, hidden) : _LF("Needs one of: {0}", names);
        if (hidden > 0)
            return _LF("Needs quests: {0} (+{1})", names, hidden);
        return missingNames.Count == 1 ? _LF("Needs quest: {0}", names) : _LF("Needs quests: {0}", names);
    }
}

internal interface IPrerequisiteState
{
    byte ChocoboRacingRank { get; }
    bool HasRetiredChocobo { get; }

    // Null while the game hasn't loaded the enclave's state.
    byte? DomanEnclaveMilestone { get; }

    uint GetCurrencyCount(uint itemId);
    byte GetDeliveryRank(byte npcRowId);
    bool IsAchievementComplete(int[] achievementIds);
    bool IsMountUnlocked(ushort mountId);
    bool IsQuestComplete(ushort questId);
    bool IsUnlockLinkUnlocked(ushort unlockLinkId);
    string AchievementName(int achievementId);
    string MountName(ushort mountId);
    string QuestName(ushort questId);
}
