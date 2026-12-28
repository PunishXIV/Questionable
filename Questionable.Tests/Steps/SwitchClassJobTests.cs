using ECommons.ExcelServices;
using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Shared;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class SwitchClassJobTests
{
    [Fact]
    public void LaterStep_FindsEarlierSwitch()
    {
        var switchStep = new QuestStep { InteractionType = EInteractionType.SwitchClass, TargetClass = EExtendedClassJob.ConfiguredCombatJob };
        var fight = new QuestStep { InteractionType = EInteractionType.Combat };
        var talk = new QuestStep { InteractionType = EInteractionType.Interact };
        var sequence = QuestTestData.Seq(1, talk, switchStep, fight);

        Assert.Same(switchStep, SwitchClassJob.EarlierSwitch(sequence, fight));
        Assert.Null(SwitchClassJob.EarlierSwitch(sequence, talk));
        Assert.Null(SwitchClassJob.EarlierSwitch(sequence, switchStep));
    }

    [Theory]
    [InlineData(Job.DRK, Job.BLU, true)]
    [InlineData(Job.DRK, Job.DRK, false)]
    [InlineData(Job.ADV, Job.BLU, false)]
    public void NeedsSwitch_JobQuest(Job accepted, Job current, bool expected) =>
        Assert.Equal(expected, SwitchClassJob.NeedsSwitch(accepted, current, [Job.DRK], 30, 30, 30));

    [Theory]
    [InlineData(false, false, false, false, null)]
    [InlineData(false, false, true, true, typeof(TaskException))]
    [InlineData(false, false, true, false, typeof(NeedsPlayerException))]
    [InlineData(false, true, false, true, typeof(NeedsPlayerException))]
    [InlineData(true, false, false, true, typeof(NeedsPlayerException))]
    public void RefusedSwitch_Stops(bool armoryFull, bool itemsMissing, bool timedOut, bool canEquip, Type? expected) =>
        Assert.Equal(expected, SwitchClassJob.Attempt.Refusal(Job.WAR, armoryFull, itemsMissing, timedOut, _ => canEquip)?.GetType());

    [Theory]
    [InlineData(EAlliedSociety.Ixal, EInteractionType.Interact, false)]
    [InlineData(EAlliedSociety.Ixal, EInteractionType.WalkTo, false)]
    [InlineData(EAlliedSociety.Ixal, EInteractionType.Craft, true)]
    [InlineData(EAlliedSociety.Ixal, EInteractionType.CompleteQuest, true)]
    [InlineData(EAlliedSociety.None, EInteractionType.Interact, true)]
    [InlineData(EAlliedSociety.Qitari, EInteractionType.Interact, true)]
    public void Ixal_CrafterOnlyForCraft(EAlliedSociety society, EInteractionType step, bool expected) =>
        Assert.Equal(expected, SwitchClassJob.NeedsQuestJob(society, new QuestStep { InteractionType = step }));

    [Fact]
    public void NeedsSwitch_ClassQuestOnJob_Stays() =>
        Assert.False(SwitchClassJob.NeedsSwitch(Job.GLA, Job.PLD, [Job.GLA, Job.PLD], 30, 30, 30));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void NeedsSwitch_CrafterBeforeFight(bool fights, bool expected) =>
        Assert.Equal(expected, SwitchClassJob.NeedsSwitch(Job.MCH, Job.WVR, [Job.MCH, Job.WVR, Job.PLD], 12, 100, 10, fights));

    [Fact]
    public void NeedsSwitch_AnyJobQuest_Stays() =>
        Assert.False(SwitchClassJob.NeedsSwitch(Job.WAR, Job.BLU, [Job.WAR, Job.BLU, Job.DRK], 50, 50, 50));

    [Fact]
    public void AnimaQuest_SwitchesBack() =>
        Assert.True(SwitchClassJob.NeedsSwitch(Job.WAR, Job.MCH, [Job.WAR, Job.MCH], 100, 100, 60, jobLocked: true));

    [Fact]
    public void AnyJobQuest_TooLow_SwitchesBack() =>
        Assert.True(SwitchClassJob.NeedsSwitch(Job.SGE, Job.ARC, [Job.SGE, Job.ARC, Job.DRK], 4, 90, 50));

    [Fact]
    public void AnyJobQuest_BothTooLow_Stays() =>
        Assert.False(SwitchClassJob.NeedsSwitch(Job.SGE, Job.ARC, [Job.SGE, Job.ARC, Job.DRK], 4, 20, 50));
}
