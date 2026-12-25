using Questionable.Domain;
using Questionable.External;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TextAdvanceIpcTests
{
    private static QuestStep Step(EInteractionType type) => new(type, 1, null, 1);

    [Theory]
    [InlineData(EInteractionType.CompleteQuest, false, true)]
    [InlineData(EInteractionType.Interact, false, false)]
    [InlineData(EInteractionType.AcceptQuest, false, false)]
    [InlineData(EInteractionType.AcceptQuest, true, true)]
    public void AutoComplete_OnlyOnTurnInSteps(EInteractionType type, bool instant, bool expected) =>
        Assert.Equal(expected, TextAdvanceIpc.CompletesQuestHere(Step(type), instant));

    [Fact]
    public void AutoComplete_WhenStepTurnsInAnother()
    {
        QuestStep step = Step(EInteractionType.Interact);
        step.TurnInQuestId = new QuestId(1);
        Assert.True(TextAdvanceIpc.CompletesQuestHere(step, false));
    }

    [Theory]
    [InlineData(1001353u, EAlliedSociety.None, true)]
    [InlineData(1001353u, EAlliedSociety.Vath, false)]
    [InlineData(1001739u, EAlliedSociety.None, false)]
    public void OtherTurnIn_OnlyAtSameNpc(uint turnIn, EAlliedSociety society, bool expected) =>
        Assert.Equal(expected, TextAdvanceIpc.OffersOtherTurnIn(1001353,
            [TestQuestInfo.Create(320).With(nameof(QuestInfo.TargetEnd), turnIn).With(nameof(QuestInfo.AlliedSociety), society)]));

    [Fact]
    public void Pausers_SkipPluginsQstUses() =>
        Assert.Equal(["Henchman"], TextAdvanceIpc.OutsidePausers(["Knightshopper", "Gather & Chill", "Henchman"],
            [("GatherChill", "Gather & Chill"), ("Henchman", "Henchman")]));

    [Fact]
    public void AutoComplete_WithoutQuest() => Assert.True(TextAdvanceIpc.CompletesQuestHere(null, false));

    [Theory]
    [InlineData(0.1, false)]
    [InlineData(1.0, true)]
    public void HandOver_LeavesTextAdvanceFirst(double enabled, bool expected) =>
        Assert.Equal(expected, TextAdvanceIpc.PressesHandOver(TimeSpan.FromSeconds(enabled)));

    [Theory]
    [InlineData(null, false, true)]
    [InlineData(1.5, false, true)]
    [InlineData(3.0, false, false)]
    [InlineData(5.0, true, true)]
    public void BattleScene_SkipWaitsForFade(double? playing, bool fading, bool expected) =>
        Assert.Equal(expected, TextAdvanceIpc.HoldsSkip(playing is { } seconds ? TimeSpan.FromSeconds(seconds) : null, fading));
}
