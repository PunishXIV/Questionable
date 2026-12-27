using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using Questionable.Controller.Steps.Interactions;
using Questionable.Data;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class ClassJobUtilsTests
{
    [Theory]
    [InlineData(Job.ACN, Job.SMN, Job.SMN)]
    [InlineData(Job.ACN, Job.SCH, Job.SCH)]
    [InlineData(Job.ACN, Job.ADV, Job.SMN)]
    [InlineData(Job.MRD, Job.SCH, Job.WAR)]
    [InlineData(Job.WAR, Job.SCH, Job.WAR)]
    public void FollowUpJob_ArcanistSetting(Job classJob, Job arcanistJob, Job expected) =>
        Assert.Equal(expected, ClassJobUtils.FollowUpJob(classJob, arcanistJob));

    [Theory]
    [InlineData(Job.ACN, Job.SMN, Job.SMN, 4549)]
    [InlineData(Job.ACN, Job.SCH, Job.SCH, 4550)]
    [InlineData(Job.MRD, Job.SCH, Job.WAR, 4544)]
    public void JobStoneFor_ArcanistSetting(Job classJob, Job arcanistJob, Job job, int item) =>
        Assert.Equal((job, (ushort)item), ClassJobUtils.JobStoneFor(classJob, arcanistJob));

    [Theory]
    [InlineData(4548, Job.SMN, true, Job.BLM)]
    [InlineData(4548, Job.SMN, false, Job.THM)]
    [InlineData(4550, Job.WAR, false, Job.ACN)]
    [InlineData(4548, Job.THM, true, null)]
    [InlineData(4548, Job.BLM, true, null)]
    [InlineData(2055, Job.WAR, true, null)]
    public void CrystalSwitch_OnlyFromOtherJobs(int item, Job current, bool hasGearset, Job? expected) =>
        Assert.Equal(expected, EquipItem.Factory.CrystalSwitch((uint)item, current, _ => hasGearset));

    [Theory]
    [InlineData(Job.SCH)]
    [InlineData(Job.SMN)]
    [InlineData(Job.WAR)]
    public void JobStoneFor_JobHasNone(Job job) =>
        Assert.Null(ClassJobUtils.JobStoneFor(job, Job.SCH));

    [Theory]
    [InlineData(123, false, 123, true)]
    [InlineData(123, true, 1_000_123, true)]
    [InlineData(123, false, 1_000_123, false)]
    [InlineData(123, true, 123, false)]
    [InlineData(0, false, 0, false)]
    public void ContainsItem_ChecksQuality(uint itemId, bool highQuality, uint saved, bool expected)
    {
        var items = new InventoryItem[2];
        items[1].ItemId = itemId;
        if (highQuality)
            items[1].Flags = InventoryItem.ItemFlags.HighQuality;

        Assert.Equal(expected, ClassJobUtils.ContainsItem(items, saved));
    }
}
