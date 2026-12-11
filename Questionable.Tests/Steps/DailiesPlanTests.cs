using System.Numerics;
using Questionable.Controller;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class DailiesPlanTests
{
    private static DailiesPlan.Entry Daily(ushort id, EAlliedSociety society = EAlliedSociety.Ixal,
        uint zone = 154, bool accepted = false, byte sequence = 1, float x = 0) =>
        new(new(id), society, true, accepted, !accepted, EAlliedSocietyRank.Neutral,
            accepted ? sequence : (byte)0, zone, new Vector3(x, 0, 0));

    [Fact]
    public void Preview_ListsWhatItWouldDo()
    {
        var plan = new DailiesPlan([EAlliedSociety.Pelupelu]);
        var accepted = Daily(1, EAlliedSociety.Pelupelu, accepted: true);
        var next = Daily(2, EAlliedSociety.Pelupelu);
        var story = Daily(3, EAlliedSociety.Pelupelu) with { Daily = false };
        var blocked = Daily(4, EAlliedSociety.Pelupelu) with { BlockReason = "missing path" };

        DailiesPlan.Outlook outlook = plan.Preview([accepted, next, story, blocked], 12);

        Assert.Equal([story.Id], outlook.RankUps);
        Assert.Equal([accepted.Id, next.Id], outlook.Dailies);
        Assert.Equal("missing path", outlook.NotAccepted[blocked.Id]);
        Assert.Null(outlook.StopReason);
    }

    [Fact]
    public void Preview_BlockedRankUpStopsDailies()
    {
        var plan = new DailiesPlan([EAlliedSociety.Pelupelu]);
        var story = Daily(3, EAlliedSociety.Pelupelu, accepted: true) with { Daily = false, BlockReason = "quest battle" };

        DailiesPlan.Outlook outlook = plan.Preview([story, Daily(2, EAlliedSociety.Pelupelu)], 12);

        Assert.Equal("quest battle", outlook.StopReason);
        Assert.Empty(outlook.RankUps);
        Assert.Empty(outlook.Dailies);
        Assert.Empty(outlook.NotAccepted);
    }

    [Fact]
    public void Restart_CountsTodaysDailies()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal, EAlliedSociety.Sahagin], null,
            society => society == EAlliedSociety.Ixal ? 3 : 0);
        DailiesPlan.Entry ixal = Daily(1, EAlliedSociety.Ixal);
        DailiesPlan.Entry sahagin = Daily(2, EAlliedSociety.Sahagin, zone: 138);

        Assert.Equal(sahagin, plan.Choose([ixal, sahagin], 12, 154, Vector3.Zero));
    }

    [Fact]
    public void Result_SplitsDoneAndUnfinished()
    {
        var plan = new DailiesPlan([EAlliedSociety.Pelupelu]);
        plan.Choose([Daily(1, EAlliedSociety.Pelupelu, accepted: true), Daily(2, EAlliedSociety.Pelupelu, accepted: true)], 12, 154, Vector3.Zero);
        plan.Complete(new QuestId(1));

        string json = plan.Result(true, new Dictionary<EAlliedSociety, string> { [EAlliedSociety.Ixal] = "locked" });

        Assert.Contains("\"Done\":[\"1\"]", json, StringComparison.Ordinal);
        Assert.Contains("\"Unfinished\":{\"2\":\"\"}", json, StringComparison.Ordinal);
        Assert.Contains("\"Ixal\":\"locked\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(12)]
    public void RankUpDay_DaySetFirst(int allowances)
    {
        var plan = new DailiesPlan([EAlliedSociety.Pelupelu]);
        var daySet = Daily(1, EAlliedSociety.Pelupelu, x: 5);
        var newRank = Daily(2, EAlliedSociety.Pelupelu) with { Rank = EAlliedSocietyRank.Friendly, Later = true };

        Assert.Equal(daySet, plan.Choose([newRank, daySet], allowances, 154, Vector3.Zero));
    }

    [Fact]
    public void LowLevelStory_DoesNotStopDailies()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var story = Daily(1) with { Daily = false, Ready = false, BlockReason = "No suitable job" };
        var daily = Daily(2);

        Assert.Equal(daily, plan.Choose([story, daily], 12, 154, Vector3.Zero));
        Assert.Single(plan.Blocked);
        Assert.Null(plan.StopReason);
        Assert.Equal(0, plan.Unfinished);
    }

    [Fact]
    public void Blocked_DoesNotSpendAllowance()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var blocked = Daily(1) with { BlockReason = "disabled" };
        var supported = Daily(2);

        Assert.Equal(supported, plan.Choose([blocked, supported], 1, 154, Vector3.Zero));
        Assert.Equal("disabled", plan.Blocked[blocked.Id]);
        Assert.Empty(plan.Skipped);
        Assert.Equal(0, plan.Unfinished);
    }

    [Fact]
    public void Blocked_EmptyPlanStillExplains()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var blocked = Daily(1) with { BlockReason = "missing path" };

        Assert.Null(plan.Choose([blocked], 12, 154, Vector3.Zero));
        Assert.Single(plan.Blocked);
        Assert.Equal(0, plan.Unfinished);
        Assert.Null(plan.StopReason);
    }

    [Fact]
    public void NoOffer_IsNotAReportedFailure()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        Assert.Null(plan.Choose([Daily(1) with { Ready = false }], 12, 154, Vector3.Zero));
        Assert.Empty(plan.Blocked);
        Assert.Empty(plan.Skipped);
        Assert.Equal(0, plan.Unfinished);
    }

    [Fact]
    public void FailedAccept_IsNotUnfinished()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var daily = Daily(1);
        plan.Choose([daily], 12, 154, Vector3.Zero);
        Assert.Equal(EDailiesFailure.Retry, plan.Fail(daily.Id, "accept failed"));
        Assert.Equal(EDailiesFailure.Skip, plan.Fail(daily.Id, "accept failed"));
        Assert.Null(plan.Choose([daily], 12, 154, Vector3.Zero));
        Assert.Single(plan.Blocked);
        Assert.Empty(plan.Skipped);
        Assert.Equal(0, plan.Unfinished);
    }

    [Fact]
    public void Travel_DoesNotChangeAllowances()
    {
        var entries = new[] { Daily(1, zone: 155), Daily(2, EAlliedSociety.Kobolds, zone: 180) };
        var plan = new DailiesPlan([EAlliedSociety.Ixal, EAlliedSociety.Kobolds]);
        Assert.Equal(new QuestId(1), plan.Choose(entries, 1, 180, Vector3.Zero)!.Id);
        plan = new([EAlliedSociety.Ixal, EAlliedSociety.Kobolds]);
        Assert.Equal(new QuestId(2), plan.Choose(entries, 2, 180, Vector3.Zero)!.Id);
    }

    [Fact]
    public void Travel_NearestInCurrentZone()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        Assert.Equal(new QuestId(2), plan.Choose([Daily(1, x: 100), Daily(2, x: 5)], 2, 154, Vector3.Zero)!.Id);
    }

    [Fact]
    public void RankUp_PrecedesDailyAllowance()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var story = Daily(3, zone: 155) with { Daily = false };
        Assert.Equal(story, plan.Choose([Daily(1), story], 12, 154, Vector3.Zero));
        plan.Complete(story.Id);
        Assert.Equal(new QuestId(1), plan.Choose([Daily(1), story], 12, 154, Vector3.Zero)!.Id);
        Assert.Equal(1, plan.FinishedStories);
    }

    [Fact]
    public void RankUp_RefreshesNewRankDailies()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var story = Daily(3) with { Daily = false };
        plan.Choose([Daily(1), story], 1, 154, Vector3.Zero);
        plan.Complete(story.Id);
        var higher = Daily(2) with { Rank = EAlliedSocietyRank.Friendly };
        Assert.Equal(higher, plan.Choose([Daily(1), higher], 1, 154, Vector3.Zero));
    }

    [Fact]
    public void RankUp_AlsoRunsAtZeroAllowances()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var story = Daily(3) with { Daily = false };
        Assert.Equal(story, plan.Choose([Daily(1), story], 0, 154, Vector3.Zero));
    }

    [Fact]
    public void RankUp_RechecksAfterDailyTurnIn()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var first = Daily(1, accepted: true, sequence: 255);
        var next = Daily(2, accepted: true, sequence: 255);
        Assert.Equal(first, plan.Choose([first, next], 0, 154, Vector3.Zero));
        plan.Complete(first.Id);
        var story = Daily(3, zone: 155) with { Daily = false };
        Assert.Equal(story, plan.Choose([next, story], 0, 154, Vector3.Zero));
    }

    [Fact]
    public void Travel_OtherZoneCoordinatesIgnored()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal, EAlliedSociety.Kobolds]);
        var ixal = Daily(1, zone: 154, x: 500);
        var kobold = Daily(2, EAlliedSociety.Kobolds, zone: 180, x: 0);
        Assert.Equal(ixal, plan.Choose([kobold, ixal], 2, 999, Vector3.Zero));
    }

    [Fact]
    public void RankUp_UnsupportedStopsBeforeDaily()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var story = Daily(3) with { Daily = false, BlockReason = "Unsupported battle" };
        Assert.Null(plan.Choose([Daily(1), story], 12, 154, Vector3.Zero));
        Assert.Equal("Unsupported battle", plan.StopReason);
    }

    [Fact]
    public void GatherInLastStage_BeforeHandIn()
    {
        var plan = new DailiesPlan([EAlliedSociety.Qitari]);
        var done = Daily(3826, EAlliedSociety.Qitari, accepted: true, sequence: 255);
        var gather = Daily(3827, EAlliedSociety.Qitari, accepted: true, sequence: 255) with { WorkLeft = true };

        Assert.Equal(new QuestId(3827), plan.Choose([done, gather], 0, 154, Vector3.Zero)!.Id);
    }

    [Theory]
    [InlineData(6000, 5000, 0, 500, 2)]
    [InlineData(6000, 5000, 500, 500, 1)]
    [InlineData(6000, 6000, 0, 500, 0)]
    [InlineData(6000, 5900, 0, 500, 1)]
    [InlineData(0, 0, 0, 500, int.MaxValue)]
    public void RepCap_LimitsDailies(int needed, int current, int pending, int perDaily, int expected) =>
        Assert.Equal(expected, DailiesController.DailiesNeeded(needed, current, pending, perDaily));

    [Fact]
    public void RepCap_StopsAccepting()
    {
        var plan = new DailiesPlan([EAlliedSociety.Qitari]);
        var dailies = new[] { Daily(3826, EAlliedSociety.Qitari), Daily(3827, EAlliedSociety.Qitari), Daily(3828, EAlliedSociety.Qitari) };

        Assert.Equal(2, plan.Preview(dailies, 12, new Dictionary<EAlliedSociety, int> { [EAlliedSociety.Qitari] = 2 }).Dailies.Count);
    }

    [Fact]
    public void Batch_AcceptsBeforeDoingQuests()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        Assert.Equal(new QuestId(1), plan.Choose([Daily(1), Daily(2, accepted: true)], 1, 154, Vector3.Zero)!.Id);
        Assert.Equal(new QuestId(2), plan.Choose([Daily(1, accepted: true, sequence: 255), Daily(2, accepted: true)], 0, 154, Vector3.Zero)!.Id);
    }

    [Fact]
    public void Batch_PicksMostStagesOutsideZone()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var entries = new[] { Daily(1, zone: 155, accepted: true), Daily(2, zone: 156, accepted: true), Daily(3, zone: 156, accepted: true) };
        Assert.Equal((uint)156, plan.Choose(entries, 0, 154, Vector3.Zero)!.Territory);
    }

    [Fact]
    public void Craft_TimedMaterialsGoFirst()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var craft = Daily(2, accepted: true, sequence: 255) with { CraftReady = true };
        Assert.Equal(craft, plan.Choose([Daily(1), craft], 12, 154, Vector3.Zero));
    }

    [Fact]
    public void Retry_OnceThenSkipsAcceptedQuest()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var entries = new[] { Daily(1, accepted: true), Daily(2, accepted: true) };
        plan.Choose(entries, 0, 154, Vector3.Zero);
        Assert.Equal(EDailiesFailure.Retry, plan.Fail(new QuestId(1), "busy"));
        Assert.Equal(new QuestId(1), plan.Choose(entries, 0, 154, Vector3.Zero)!.Id);
        Assert.Equal(EDailiesFailure.Skip, plan.Fail(new QuestId(1), "still busy"));
        Assert.Equal(new QuestId(2), plan.Choose(entries, 0, 154, Vector3.Zero)!.Id);
        Assert.Equal("still busy", plan.Skipped[new QuestId(1)]);
        plan.Complete(new QuestId(2));
        Assert.Null(plan.Choose(entries, 0, 154, Vector3.Zero));
        Assert.Equal(1, plan.FinishedDailies);
        Assert.Equal(1, plan.Unfinished);
    }

    [Fact]
    public void Retry_CountIsPerQuest()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        plan.Choose([Daily(1, accepted: true), Daily(2, accepted: true)], 0, 154, Vector3.Zero);
        Assert.Equal(EDailiesFailure.Retry, plan.Fail(new QuestId(1), "first"));
        Assert.Equal(EDailiesFailure.Retry, plan.Fail(new QuestId(2), "first"));
    }

    [Fact]
    public void RankUp_FailureStopsRun()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        plan.Choose([Daily(1) with { Daily = false }], 12, 154, Vector3.Zero);
        Assert.Equal(EDailiesFailure.Stop, plan.Fail(new QuestId(1), "battle stopped"));
        Assert.Equal("battle stopped", plan.StopReason);
    }

    [Fact]
    public void Selection_ExcludesOtherSocieties()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        Assert.Null(plan.Choose([Daily(1, EAlliedSociety.Kobolds, accepted: true)], 12, 154, Vector3.Zero));
    }

    [Fact]
    public void Completed_RepeatableIsNotSelected()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var daily = Daily(1, accepted: true);
        plan.Choose([daily], 0, 154, Vector3.Zero);
        plan.Complete(daily.Id);
        plan.Complete(daily.Id);
        Assert.Null(plan.Choose([daily], 12, 154, Vector3.Zero));
        Assert.Equal(1, plan.FinishedDailies);
    }

    [Fact]
    public void ExistingDailies_RunWithoutAllowance()
    {
        var plan = new DailiesPlan([EAlliedSociety.Ixal]);
        var accepted = Daily(1, accepted: true);
        Assert.Equal(accepted, plan.Choose([accepted, Daily(2)], 0, 154, Vector3.Zero));
    }
}
