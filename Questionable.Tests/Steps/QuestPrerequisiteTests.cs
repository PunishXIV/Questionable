using System.Globalization;
using Questionable.Data;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestPrerequisiteTests
{
    private readonly FakeState _state = new();

    [Fact]
    public void Achievements_NamedUntilAllDone()
    {
        var prerequisite = new AchievementPrerequisite(3892, 3893);

        Assert.Equal("Needs achievement: A3892, A3893", prerequisite.GetUnmetReason(_state));
        _state.Achievements.UnionWith([3892, 3893]);
        Assert.Null(prerequisite.GetUnmetReason(_state));
    }

    [Fact]
    public void Mounts_ListMissingCountRest()
    {
        var prerequisite = new MountsPrerequisite(1, 2, 3, 4, 5);
        _state.Mounts.Add(2);

        Assert.Equal("Needs mounts: M1, M3 (+2)", prerequisite.GetUnmetReason(_state));
        _state.Mounts.UnionWith([3, 4]);
        Assert.Equal("Needs mounts: M1, M5", prerequisite.GetUnmetReason(_state));
        _state.Mounts.UnionWith([1, 5]);
        Assert.Null(prerequisite.GetUnmetReason(_state));
    }

    [Theory]
    [InlineData(39, false)]
    [InlineData(40, true)]
    [InlineData(41, true)]
    public void ChocoboRacing_NeedsRequiredRank(byte rank, bool met)
    {
        _state.ChocoboRacingRank = rank;

        string? reason = new ChocoboRankPrerequisite(40).GetUnmetReason(_state);

        Assert.Equal(met ? null : "Needs chocobo racing rank 40", reason);
    }

    [Fact]
    public void RetiredChocobo_CountsAsRanked()
    {
        _state.HasRetiredChocobo = true;

        Assert.Null(new ChocoboRankPrerequisite(40).GetUnmetReason(_state));
    }

    [Fact]
    public void UnlockLink_MustBeUnlocked()
    {
        var prerequisite = new UnlockLinkPrerequisite(113);

        Assert.Equal("Needs an earlier unlock", prerequisite.GetUnmetReason(_state));
        _state.UnlockLinks.Add(113);
        Assert.Null(prerequisite.GetUnmetReason(_state));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void CustomDelivery_NeedsRank(byte rank, bool met)
    {
        _state.DeliveryRanks[2] = rank;

        string? reason = new DeliveryRankPrerequisite(2, 4).GetUnmetReason(_state);

        Assert.Equal(met ? null : "Needs custom delivery rank 4", reason);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData((byte)74, false)]
    [InlineData((byte)75, true)]
    public void DomanEnclave_NeedsLoadedProgress(byte? milestone, bool met)
    {
        _state.DomanEnclaveMilestone = milestone;

        string? reason = new DomanEnclavePrerequisite(75).GetUnmetReason(_state);

        Assert.Equal(met ? null : "Needs Doman Enclave progress", reason);
    }

    [Fact]
    public void PreviousQuestReason_NamesMissing()
    {
        Assert.Equal("Needs quest: Wise Guides", PreviousQuestReason.Format(anyOf: false, ["Wise Guides"]));
        Assert.Equal("Needs quests: A, B", PreviousQuestReason.Format(anyOf: false, ["A", "B"]));
        Assert.Equal("Needs quests: A, B (+2)", PreviousQuestReason.Format(anyOf: false, ["A", "B", "C", "D"]));
        Assert.Equal("Needs one of: A, B", PreviousQuestReason.Format(anyOf: true, ["A", "B"]));
        Assert.Equal("Needs one of: A, B (+1)", PreviousQuestReason.Format(anyOf: true, ["A", "B", "C"]));
    }

    [Fact]
    public void DyeQuest_NeedsAnyJobQuest()
    {
        var state = new FakeState();
        var prerequisite = new AnyQuestPrerequisite(1060, 1102);

        Assert.NotNull(prerequisite.GetUnmetReason(state));
        state.Quests.Add(1102);
        Assert.Null(prerequisite.GetUnmetReason(state));
    }

    [Theory]
    [InlineData(4044, 0, "Needs the repeatable Komra quests (0/10)")]
    [InlineData(4045, 10, "Needs the repeatable Komra quests (10/20)")]
    [InlineData(4047, 30, "Needs the repeatable Komra quests (30/40)")]
    [InlineData(4047, 40, null)]
    [InlineData(4049, 60, null)]
    public void KonoggQuests_NeedKomraProgress(ushort questId, uint progress, string? expected)
    {
        _state.Currencies[33138] = progress;

        Assert.Equal(expected, QuestData.SpecialPrerequisites[questId].GetUnmetReason(_state));
    }

    [Theory]
    [InlineData(4050, 0, false, null)]
    [InlineData(4050, 10, false, "Needs quest: Q4044")]
    [InlineData(4050, 10, true, null)]
    [InlineData(4050, 20, true, "Gives no more Komra progress")]
    [InlineData(4051, 29, false, null)]
    [InlineData(4051, 30, false, "Needs quest: Q4046")]
    [InlineData(4051, 40, true, "Gives no more Komra progress")]
    [InlineData(4052, 50, false, "Needs quest: Q4048")]
    [InlineData(4052, 50, true, null)]
    [InlineData(4052, 60, true, "Gives no more Komra progress")]
    public void KomraRepeatables_FollowProgress(ushort questId, uint progress, bool konoggDone, string? expected)
    {
        _state.Currencies[33138] = progress;
        if (konoggDone)
            _state.Quests.UnionWith([4044, 4046, 4048]);

        Assert.Equal(expected, QuestData.SpecialPrerequisites[questId].GetUnmetReason(_state));
    }

    private sealed class FakeState : IPrerequisiteState
    {
        public HashSet<int> Achievements { get; } = [];
        public HashSet<ushort> Mounts { get; } = [];
        public HashSet<ushort> UnlockLinks { get; } = [];
        public Dictionary<uint, uint> Currencies { get; } = [];
        public Dictionary<byte, byte> DeliveryRanks { get; } = [];
        public byte ChocoboRacingRank { get; set; }
        public bool HasRetiredChocobo { get; set; }
        public byte? DomanEnclaveMilestone { get; set; }

        public uint GetCurrencyCount(uint itemId) => Currencies.GetValueOrDefault(itemId);
        public byte GetDeliveryRank(byte npcRowId) => DeliveryRanks.GetValueOrDefault(npcRowId);
        public bool IsAchievementComplete(int[] achievementIds) => achievementIds.All(Achievements.Contains);
        public bool IsMountUnlocked(ushort mountId) => Mounts.Contains(mountId);
        public HashSet<ushort> Quests { get; } = [];
        public bool IsQuestComplete(ushort questId) => Quests.Contains(questId);
        public bool IsUnlockLinkUnlocked(ushort unlockLinkId) => UnlockLinks.Contains(unlockLinkId);
        public string AchievementName(int achievementId) => string.Create(CultureInfo.InvariantCulture, $"A{achievementId}");
        public string MountName(ushort mountId) => $"M{mountId}";
        public string QuestName(ushort questId) => $"Q{questId}";
    }
}
