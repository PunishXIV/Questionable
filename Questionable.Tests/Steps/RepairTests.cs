using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;
using Questionable.Tests.AutoGen;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class RepairTests
{
    [GameDataFact]
    public void Menders_LeaveOutLockedOnes()
    {
        string? directory = GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory);
        using var data = new Lumina.GameData(directory!, new Lumina.LuminaOptions { PanicOnSheetChecksumMismatch = false });
        uint[] menders = Repair.FindMenders(data.GetExcelSheet<ENpcBase>()!, data.GetExcelSheet<CustomTalk>()!.GetRow(720915));

        Assert.Contains(1003251u, menders); // Maelstrom
        Assert.Contains(1000220u, menders); // lists shops first
        Assert.DoesNotContain(1008910u, menders); // Amalj'aa
    }

    [Theory]
    [InlineData(new[] { "Repair Gear" }, 0)]
    [InlineData(new[] { "Purchase Weapons", "Repair Gear", "Cancel" }, 1)]
    [InlineData(new[] { "Purchase Weapons", "Cancel" }, -1)]
    public void MenderMenu_PicksRepairs(string[] entries, int expected) =>
        Assert.Equal(expected, Repair.RepairEntry(entries, "Repair Gear"));

    [Theory]
    [InlineData(8700, 30, true)]
    [InlineData(9000, 30, false)]
    [InlineData(30000, 30, false)]
    public void Condition_WornBelowPercent(ushort condition, int belowPercent, bool worn) =>
        Assert.Equal(worn, Repair.IsWorn(condition, belowPercent));
}
