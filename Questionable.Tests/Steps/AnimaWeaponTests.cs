using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using NSubstitute;
using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Interactions;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class AnimaWeaponTests(GameDataFixture fixture) : IClassFixture<GameDataFixture>
{
    [GameDataFact]
    public void Weapon_IsTheOneToImprove()
    {
        Assert.Equal([13611u, 13624u], Weapon(2213, Job.PLD));
        Assert.Equal([13619u], Weapon(2213, Job.WHM));
        Assert.Equal([15256u], Weapon(2404, Job.NIN));
        Assert.Empty(Weapon(2213, Job.SAM));
        Assert.Empty(Weapon(1127, Job.SCH));
    }

    [Theory]
    [InlineData(2214, 0, true)]
    [InlineData(2213, 13, true)]
    [InlineData(2213, 255, false)]
    [InlineData(2328, 1, false)]
    [InlineData(2328, 2, true)]
    [InlineData(2396, 1, false)]
    [InlineData(2404, 5, true)]
    public void Weapon_OnlyWornWhereNeeded(ushort questId, byte sequence, bool worn) =>
        Assert.Equal(worn, AnimaWeapon.IsWorn(new QuestId(questId), sequence));

    [GameDataFact]
    public void DutyStage_EquipsTheWeapon() =>
        Assert.Equal([new EquipItem.Task(13611), new EquipItem.Task(13624)], Tasks(2213, 1, EInteractionType.Duty));

    [GameDataFact]
    public void Contains_OnlyAnimaWeapons()
    {
        Assert.True(AnimaWeapon.Contains(Sheet<AnimaWeaponItem>(), 14881));
        Assert.False(AnimaWeapon.Contains(Sheet<AnimaWeaponItem>(), 29634));
    }

    [GameDataFact]
    public void OtherJob_EquipsAcceptedWeapon() =>
        Assert.Equal([new EquipItem.Task(14877)], Tasks(2328, 2, EInteractionType.WaitForManualProgress, Job.MCH));

    [Theory]
    [InlineData(2328, true)]
    [InlineData(1127, false)]
    public void OnlyAnimaQuests_LockTheJob(ushort questId, bool locked) =>
        Assert.Equal(locked, AnimaWeapon.LocksJob(new QuestId(questId)));

    [GameDataFact]
    public void HandIn_TakesWeaponOff()
    {
        var task = Assert.IsType<EquipRecommended.EquipTask>(Assert.Single(Tasks(2213, 255, EInteractionType.CompleteQuest)));
        Assert.Equal([13611u, 13624u], task.TakeOff!);
    }

    private IReadOnlyList<uint> Weapon(ushort questId, Job job) =>
        AnimaWeapon.For(Sheet<AnimaWeaponItem>(), new QuestId(questId), job);

    private List<ITask> Tasks(ushort questId, byte stage, EInteractionType type, Job? accepted = null)
    {
        var player = Substitute.For<IPlayerCharacter>();
        player.ClassJob.Returns(new RowRef<ClassJob>(fixture.GameData!.GameData.Excel, (uint)Job.PLD, Lumina.Data.Language.English));
        var objects = Substitute.For<IObjectTable>();
        objects[0].Returns(player);
        var data = Substitute.For<IDataManager>();
        data.GetExcelSheet<AnimaWeaponItem>().Returns(Sheet<AnimaWeaponItem>());
        var (quest, sequence, step) = QuestTestData.FactoryContext(new QuestId(questId), stage, new QuestStep { InteractionType = type });
        var state = Substitute.For<IQuestGameState>();
        if (accepted is { } job)
            state.GetQuestProgress(questId).Returns(new QuestProgressInfo(new QuestWork { AcceptClassJob = (byte)job }));
        return [.. new EquipRecommended.BeforeDutyOrInstance(objects, data, Substitute.For<ICondition>(), state).CreateAllTasks(quest, sequence, step)];
    }

    private ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => fixture.GameData!.GameData.GetExcelSheet<T>()!;
}
