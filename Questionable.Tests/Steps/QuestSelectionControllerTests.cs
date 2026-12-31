using ECommons.ExcelServices;
using NSubstitute;
using Questionable.Controller;
using Questionable.Domain;
using Questionable.Functions;
using Questionable.Model.Common;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;
using EAutomationType = Questionable.Controller.QuestController.EAutomationType;
using ECurrentQuestType = Questionable.Controller.QuestController.ECurrentQuestType;
using QuestProgress = Questionable.Controller.QuestController.QuestProgress;

namespace Questionable.Tests.Steps;

public sealed class QuestSelectionControllerTests
{
    private readonly Configuration _configuration = new();
    private readonly QuestSelectionController _selection;
    private readonly FakeState _state = new();
    private readonly HashSet<ElementId> _acceptOnly = [];

    public QuestSelectionControllerTests() => _selection = new(_configuration);

    private static Quest NewQuest(ushort id, int level = 1, bool interruptible = true)
    {
        Quest quest = QuestTestData.CreateQuest(new QuestId(id));
        quest.Info.Level.Returns((ushort)level);
        quest.Root.Interruptible = interruptible;
        return quest;
    }

    private static QuestProgress Progress(ushort id, byte sequence = 1, bool interruptible = true) =>
        new(NewQuest(id, interruptible: interruptible), sequence);

    private QuestChoice Choose(QuestSlots slots, EAutomationType automation = EAutomationType.Automatic, params Quest[] priority) =>
        QuestSelectionController.Choose(new QuestSelectionContext(slots, priority, _acceptOnly.Contains, automation, _state));

    private QuestChoice ChooseWaiting(QuestSlots slots, params Quest[] priority) =>
        QuestSelectionController.Choose(new QuestSelectionContext(slots, priority, _acceptOnly.Contains,
            EAutomationType.Automatic, _state, canInterrupt: false));

    private static QuestSlots Slots(QuestProgress? started = null, QuestProgress? next = null,
        QuestProgress? simulated = null) => new(started, next, simulated);

    [Theory]
    [InlineData((int)EQuestSource.Journal, 5, true)]
    [InlineData((int)EQuestSource.Next, 5, true)]
    [InlineData((int)EQuestSource.Journal, 4, false)]
    [InlineData((int)EQuestSource.Priority, 5, false)]
    public void PriorityListEmpty_StopsOffList(int source, ushort questId, bool expected)
    {
        QuestChoice choice = new((EQuestSource)source, null, new QuestId(questId), 1);

        Assert.Equal(expected, QuestSelectionController.IsPastPriorityList(choice, [NewQuest(4)], _ => false));
    }

    [Fact]
    public void PriorityListEmpty_WaitsForAcceptOnly()
    {
        QuestChoice choice = new(EQuestSource.Journal, null, new QuestId(5), 1);

        Assert.False(QuestSelectionController.IsPastPriorityList(choice, [NewQuest(4)], id => id == new QuestId(4)));
    }

    [Theory]
    [InlineData(true, (int)EQuestSource.Next)]
    [InlineData(false, (int)EQuestSource.Journal)]
    public void FinishedRepeatable_RunsOnlyWhenAskedFor(bool redo, int source)
    {
        _state.Redo.Add(new QuestId(2));

        QuestChoice choice = Choose(Slots(next: new QuestProgress(NewQuest(2)) { Redo = redo }), EAutomationType.SingleQuestA);

        Assert.Equal((EQuestSource)source, choice.Source);
    }

    [Theory]
    [InlineData((int)EAutomationType.SingleQuestB, true, false, false, 357)]
    [InlineData((int)EAutomationType.SingleQuestB, true, false, true, 357)]
    [InlineData((int)EAutomationType.SingleQuestB, true, true, false, 1121)]
    [InlineData((int)EAutomationType.SingleQuestB, false, false, false, 1121)]
    [InlineData((int)EAutomationType.Automatic, true, false, false, 1121)]
    public void SingleQuest_StaysUntilTurnedIn(int automation, bool accepted, bool collecting, bool hidden, ushort expected)
    {
        if (hidden)
            _state.Hidden.Add(new QuestId(357));
        if (collecting)
            _state.Collecting.Add(new QuestId(357));
        _state.Current = new QuestReference(new QuestId(1121), 7, MainScenarioQuestState.Available);
        if (accepted)
            _state.Accepted.Add(new QuestId(357));

        QuestChoice choice = Choose(Slots(started: Progress(357)), (EAutomationType)automation);

        Assert.Equal(new QuestId(expected), choice.QuestId);
    }

    [Fact]
    public void Simulated_BeatsEveryOtherSource()
    {
        QuestProgress simulated = Progress(1, sequence: 3);
        _state.Ready.Add(new QuestId(2));

        QuestChoice choice = Choose(Slots(next: Progress(2), simulated: simulated), priority: [NewQuest(4)]);

        Assert.Equal(EQuestSource.Simulated, choice.Source);
        Assert.Same(simulated, choice.Progress);
        Assert.Equal(3, choice.Sequence);
        Assert.Equal(0, _state.CurrentQueries);
    }

    [Fact]
    public void Next_RunsOnceAcceptable()
    {
        QuestProgress next = Progress(2);

        Assert.Equal(EQuestSource.Journal, Choose(Slots(next: next)).Source);

        _state.Ready.Add(next.Quest.Id);
        QuestChoice choice = Choose(Slots(next: next));
        Assert.Equal(EQuestSource.Next, choice.Source);
        Assert.Same(next, choice.Progress);
    }

    [Fact]
    public void JournalQuest_RunsWhenNothingElse()
    {
        _state.Current = new QuestReference(new QuestId(70), 2, MainScenarioQuestState.Available);

        QuestChoice choice = Choose(Slots(started: Progress(70)));

        Assert.Equal(EQuestSource.Journal, choice.Source);
        Assert.Null(choice.Progress);
        Assert.Equal(new QuestId(70), choice.QuestId);
        Assert.Equal(2, choice.Sequence);
        Assert.Equal(MainScenarioQuestState.Available, choice.MsqState);
    }

    [Theory]
    [InlineData((int)EAutomationType.Automatic, true)]
    [InlineData((int)EAutomationType.SingleQuestA, true)]
    [InlineData((int)EAutomationType.SingleQuestB, false)]
    public void FinishedSingleQuest_StopsMainScenario(int automation, bool allowNewMsq)
    {
        Choose(Slots(), (EAutomationType)automation);

        Assert.Equal(allowNewMsq, _state.LastAllowNewMainScenario);
    }

    // The quest that unlocks melding goes to the top of the list while the quest that needs it is running.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnlockQuest_BeatsTrackedQuest(bool accepted)
    {
        Quest needsMelding = NewQuest(10), tracked = NewQuest(11), unlock = NewQuest(638);
        _state.Accepted.Add(needsMelding.Id);
        _state.Accepted.Add(tracked.Id);
        (accepted ? _state.Accepted : _state.ReadyIgnoringLevel).Add(unlock.Id);
        _state.Current = new(tracked.Id, 1, MainScenarioQuestState.Available);

        QuestChoice choice = Choose(Slots(started: Progress(10)), priority: [unlock, tracked]);

        Assert.Equal((EQuestSource.Priority, unlock.Id), (choice.Source, choice.QuestId));
    }

    [Fact]
    public void ReadyPriorityQuest_OverridesJournal()
    {
        _state.Current = QuestReference.NoQuest(MainScenarioQuestState.Complete);
        Quest notReady = NewQuest(10);
        Quest ready = NewQuest(11);
        _state.ReadyIgnoringLevel.Add(ready.Id);
        _state.Sequences[ready.Id] = 4;

        QuestChoice choice = Choose(Slots(), priority: [notReady, ready]);

        Assert.Equal(EQuestSource.Priority, choice.Source);
        Assert.Equal(ready.Id, choice.QuestId);
        Assert.Equal(4, choice.Sequence);
        Assert.Equal(MainScenarioQuestState.Complete, choice.MsqState);

        _state.ReadyIgnoringLevel.Clear();
        _state.Accepted.Add(notReady.Id);
        Assert.Equal(notReady.Id, Choose(Slots(), priority: [notReady, ready]).QuestId);
    }

    [Fact]
    public void HiddenPriorityQuest_LeftAlone()
    {
        _state.Current = QuestReference.NoQuest(MainScenarioQuestState.Complete);
        Quest hidden = NewQuest(10);
        _state.Accepted.Add(hidden.Id);
        Assert.Equal(hidden.Id, Choose(Slots(), priority: [hidden]).QuestId);

        _state.Hidden.Add(hidden.Id);
        Assert.NotEqual(EQuestSource.Priority, Choose(Slots(), priority: [hidden]).Source);
    }

    [Fact]
    public void PriorityQuest_WaitsForStory()
    {
        var story = new QuestId(70);
        _state.Current = new QuestReference(story, 1, MainScenarioQuestState.Available);
        Quest locked = NewQuest(10);
        Quest next = NewQuest(11);
        _state.Accepted.Add(locked.Id);
        _state.StoryLocked.Add(locked.Id);
        Assert.Equal(story, Choose(Slots(), priority: [locked]).QuestId);

        _state.Accepted.Add(next.Id);
        Assert.Equal(next.Id, Choose(Slots(), priority: [locked, next]).QuestId);
    }

    [Fact]
    public void AcceptOnlyPriority_LeftToAcceptQueue()
    {
        Quest acceptOnly = NewQuest(10);
        _acceptOnly.Add(acceptOnly.Id);
        _state.Ready.Add(acceptOnly.Id);

        Assert.Equal(EQuestSource.Journal, Choose(Slots(), priority: [acceptOnly]).Source);
    }

    [Fact]
    public void PriorityQuests_OnlyFirstEligible()
    {
        _state.Current = new QuestReference(new QuestId(11), 1, MainScenarioQuestState.Available);
        Quest first = NewQuest(10);
        Quest second = NewQuest(11);
        _state.Ready.UnionWith([first.Id, second.Id]);

        QuestChoice choice = Choose(Slots(started: Progress(11, interruptible: false)), priority: [first, second]);

        Assert.Equal(EQuestSource.Journal, choice.Source);
    }

    [Theory]
    [InlineData(true, false, (int)EQuestSource.Priority)]
    [InlineData(true, true, (int)EQuestSource.Journal)]
    [InlineData(false, false, (int)EQuestSource.Journal)]
    public void PriorityQuest_OnlyInterruptsOutsideDuty(bool interruptible, bool inDuty, int expected)
    {
        Quest priority = NewQuest(10);
        _state.Ready.Add(priority.Id);
        _state.InDuty = inDuty;

        Assert.Equal((EQuestSource)expected, Choose(Slots(started: Progress(70, interruptible: interruptible)), priority: [priority]).Source);
    }

    [Fact]
    public void NoInterrupt_WaitsForStartedQuest()
    {
        Quest priority = NewQuest(10);
        QuestProgress started = Progress(70);
        _state.Ready.Add(priority.Id);

        Assert.Equal(EQuestSource.Journal, ChooseWaiting(Slots(started: started), priority).Source);
        _state.Complete.Add(started.Quest.Id);
        _state.Accepted.Add(started.Quest.Id);
        Assert.Equal(EQuestSource.Journal, ChooseWaiting(Slots(started: started), priority).Source);
        _state.Accepted.Remove(started.Quest.Id);
        Assert.Equal(EQuestSource.Priority, ChooseWaiting(Slots(started: started), priority).Source);
    }

    [Fact]
    public void NoInterrupt_KeepsRunningPriority()
    {
        Quest priority = NewQuest(10);
        _state.Accepted.Add(priority.Id);

        Assert.Equal(EQuestSource.Priority, ChooseWaiting(Slots(started: new(priority, 1)), priority).Source);
    }

    [Fact]
    public void NoInterrupt_AcceptedMsqBeatsPriority()
    {
        Quest priority = NewQuest(10);
        var msq = new QuestId(70);
        _state.Ready.Add(priority.Id);
        _state.Accepted.Add(msq);
        _state.Current = new QuestReference(priority.Id, 0, MainScenarioQuestState.Available);
        _state.WithoutPriority = new QuestReference(msq, 1, MainScenarioQuestState.Available);

        QuestChoice waiting = ChooseWaiting(Slots(), priority);
        Assert.Equal(EQuestSource.Journal, waiting.Source);
        Assert.Equal(msq, waiting.QuestId);
        Assert.Equal(EQuestSource.Priority, Choose(Slots(), priority: priority).Source);
    }

    [Fact]
    public void NoInterrupt_PickedPriorityYieldsToMsq()
    {
        Quest priority = NewQuest(10);
        var msq = new QuestId(70);
        _state.Ready.Add(priority.Id);
        _state.Accepted.Add(msq);
        _state.WithoutPriority = new QuestReference(msq, 1, MainScenarioQuestState.Available);

        QuestChoice waiting = ChooseWaiting(Slots(started: new(priority, 0)), priority);
        Assert.Equal(EQuestSource.Journal, waiting.Source);
        Assert.Equal(msq, waiting.QuestId);
    }

    [Fact]
    public void NoInterrupt_AfterStopWaitsForJournal()
    {
        Quest priority = NewQuest(10);
        _state.Ready.Add(priority.Id);
        _state.Current = new QuestReference(new QuestId(70), 1, MainScenarioQuestState.Available);

        Assert.Equal(EQuestSource.Priority, ChooseWaiting(Slots(), priority).Source);
        _state.Accepted.Add(new QuestId(70));
        Assert.Equal(EQuestSource.Journal, ChooseWaiting(Slots(), priority).Source);
    }

    [Theory]
    [InlineData((int)EAutomationType.Automatic, false, true)]
    [InlineData((int)EAutomationType.Automatic, true, true)]
    [InlineData((int)EAutomationType.Manual, false, true)]
    [InlineData((int)EAutomationType.Manual, true, false)]
    [InlineData((int)EAutomationType.SingleQuestA, true, false)]
    public void AcceptOnlyQueue_RunsIfAutoOrIdle(int automation, bool started, bool expected)
    {
        Assert.Equal(expected, QuestSelectionController.ShouldQueueAcceptOnly(Slots(started: started ? Progress(1) : null),
            (EAutomationType)automation));
    }

    [Fact]
    public void AcceptOnlyQueue_WaitsForOtherSlots()
    {
        Assert.False(QuestSelectionController.ShouldQueueAcceptOnly(Slots(next: Progress(1)), EAutomationType.Automatic));
        Assert.False(QuestSelectionController.ShouldQueueAcceptOnly(Slots(simulated: Progress(1)), EAutomationType.Automatic));
    }

    [Fact]
    public void AcceptOnly_TakesDisabledSociety()
    {
        Quest disabled = NewQuest(1336);
        disabled.Info.AlliedSociety.Returns(EAlliedSociety.Kobolds);
        disabled.Root.Disabled = true;
        _state.ReadyIgnoringLevel.Add(disabled.Id);
        _state.ClassJob.Add(disabled.Id);

        Assert.Same(disabled, QuestSelectionController.PickAcceptOnly([disabled], _state));
    }

    [Fact]
    public void AcceptOnly_KeepsOtherQuestPolicy()
    {
        Quest quest = NewQuest(200);
        quest.Root.Disabled = true;
        _state.ReadyIgnoringLevel.Add(quest.Id);
        _state.ClassJob.Add(quest.Id);

        Assert.Same(quest, QuestSelectionController.PickAcceptOnly([quest], _state));
    }

    [Fact]
    public void AcceptOnly_PicksFirstReadyForClass()
    {
        Quest wrongClass = NewQuest(10);
        Quest notReady = NewQuest(11);
        Quest pick = NewQuest(12);
        _state.ReadyIgnoringLevel.UnionWith([wrongClass.Id, pick.Id]);
        _state.ClassJob.UnionWith([notReady.Id, pick.Id]);

        Assert.Same(pick, QuestSelectionController.PickAcceptOnly([wrongClass, notReady, pick], _state));
        Assert.Null(QuestSelectionController.PickAcceptOnly([wrongClass, notReady], _state));
    }

    [Fact]
    public void AcceptOnly_PrefersThisZone()
    {
        Quest elsewhere = QuestTestData.CreateQuest(new QuestId(13),
            QuestTestData.Seq(0, new QuestStep(EInteractionType.AcceptQuest, 1, null, 140)));
        Quest here = QuestTestData.CreateQuest(new QuestId(14),
            QuestTestData.Seq(0, new QuestStep(EInteractionType.AcceptQuest, 2, null, 146)));
        _state.ReadyIgnoringLevel.UnionWith([elsewhere.Id, here.Id]);
        _state.ClassJob.UnionWith([elsewhere.Id, here.Id]);

        Assert.Same(here, QuestSelectionController.PickAcceptOnly([elsewhere, here], _state, 146));
        Assert.Same(elsewhere, QuestSelectionController.PickAcceptOnly([elsewhere, here], _state, 999));
    }

    [Fact]
    public void AcceptOnly_HighestRankFirst()
    {
        Quest Ranked(ushort id, EAlliedSocietyRank rank, uint territory) => new()
        {
            Id = new QuestId(id),
            Source = Quest.ESource.Assembly,
            Root = new QuestRoot { QuestSequence = [QuestTestData.Seq(0, new QuestStep(EInteractionType.AcceptQuest, id, null, territory))] },
            Info = TestQuestInfo.Create(id).With(nameof(QuestInfo.AlliedSocietyRank), rank),
        };
        Quest neutralHere = Ranked(1494, EAlliedSocietyRank.Neutral, 146);
        Quest honored = Ranked(1521, EAlliedSocietyRank.Honored, 140);
        _state.ReadyIgnoringLevel.UnionWith([neutralHere.Id, honored.Id]);
        _state.ClassJob.UnionWith([neutralHere.Id, honored.Id]);

        Assert.Same(honored, QuestSelectionController.PickAcceptOnly([neutralHere, honored], _state, 146));
    }

    [Theory]
    [InlineData(true, true, false, (int)EStopPoint.Configured)]
    [InlineData(true, true, true, (int)EStopPoint.Configured)]
    [InlineData(false, true, true, (int)EStopPoint.AfterCurrentQuest)]
    [InlineData(true, false, true, (int)EStopPoint.AfterCurrentQuest)]
    [InlineData(false, true, false, null)]
    public void StopPointNeedsTheQuestDoneAndGone(bool enabled, bool listed, bool stopAfterCurrent, int? expected)
    {
        QuestProgress started = Progress(70);
        _configuration.Stop.Enabled = enabled;
        if (listed)
            _configuration.Stop.QuestsToStopAfter.Add(started.Quest.Id);
        _state.Complete.Add(started.Quest.Id);

        Assert.Equal((EStopPoint?)expected, _selection.GetStopPoint(started, stopAfterCurrent, _state));
    }

    [Fact]
    public void ReachedStop_AcceptedOrDone()
    {
        Quest accept = NewQuest(80), after = NewQuest(81), preset = NewQuest(82);
        _configuration.Stop.QuestsToStopWhenAccepted.Add(accept.Id);
        _configuration.Stop.QuestsToStopAfter.Add(after.Id);
        _configuration.Stop.QuestsToStopAfter.Add(preset.Id);
        _configuration.Stop.SetPreset(preset.Id, "next list");
        _state.Complete.Add(preset.Id);

        Assert.Null(_selection.ReachedStopQuest(_state));
        _configuration.Stop.Enabled = true;
        Assert.Null(_selection.ReachedStopQuest(_state));

        _state.Accepted.Add(after.Id);
        Assert.Null(_selection.ReachedStopQuest(_state));
        _state.Complete.Add(after.Id);
        Assert.Null(_selection.ReachedStopQuest(_state));
        _state.Accepted.Remove(after.Id);
        Assert.Equal(after.Id, _selection.ReachedStopQuest(_state));

        _state.Accepted.Add(accept.Id);
        Assert.Equal(accept.Id, _selection.ReachedStopQuest(_state));
    }

    [Fact]
    public void StopPoint_NotWhileQuestUnfinished()
    {
        QuestProgress started = Progress(70);
        _configuration.Stop.Enabled = true;
        _configuration.Stop.QuestsToStopAfter.Add(started.Quest.Id);

        Assert.Null(_selection.GetStopPoint(started, stopAfterCurrentQuest: true, _state));
        _state.Complete.Add(started.Quest.Id);
        _state.Accepted.Add(started.Quest.Id);
        Assert.Null(_selection.GetStopPoint(started, stopAfterCurrentQuest: true, _state));
        Assert.Null(_selection.GetStopPoint(null, stopAfterCurrentQuest: true, _state));
    }

    [Theory]
    [InlineData(34, 35, true)]
    [InlineData(35, 35, false)]
    [InlineData(36, 35, false)]
    public void LevelIsTooHighOnlyBelowTheQuestLevel(int playerLevel, int questLevel, bool expected)
    {
        Assert.Equal(expected, QuestSelectionController.IsLevelTooHigh(playerLevel, NewQuest(10, questLevel)));
    }

    [Theory]
    [InlineData(0.2, true)]
    [InlineData(1.5, false)]
    public void IsSettling_OneSecond(double seconds, bool expected)
    {
        DateTime since = new(2026, 11, 22, 17, 1, 25);
        Assert.Equal(expected, QuestSelectionController.IsSettling(since, since.AddSeconds(seconds)));
    }

    [Fact]
    public void BestLevel_UsesHighestAllowedGearSet()
    {
        (Job, short, short)[] sets =
            [(Job.WHM, 70, 0), (Job.CRP, 90, 0), (Job.DRK, 30, 0)];

        Assert.Equal(70, QuestSelectionController.BestLevel(30,
            [Job.WHM, Job.DRK], sets));
        Assert.Equal(90, QuestSelectionController.BestLevel(30, [], sets));
        Assert.Equal(30, QuestSelectionController.BestLevel(30, [Job.BLU], sets));
    }

    [Theory]
    [InlineData(50, true, false, true)]
    [InlineData(51, true, false, true)]
    [InlineData(49, true, false, false)]
    [InlineData(50, false, false, false)]
    [InlineData(50, true, true, false)]
    public void LevelStop_WaitsWhileBusy(int level, bool running, bool busy, bool expected) =>
        Assert.Equal(expected, QuestSelectionController.IsLevelStopDue(level, 50, running, busy));

    [Theory]
    [InlineData(128u, 129u, true)]
    [InlineData(131u, 130u, true)]
    [InlineData(128u, 130u, false)]
    [InlineData(140u, 140u, true)]
    public void SameCity_CoversBothHalves(uint a, uint b, bool expected) =>
        Assert.Equal(expected, QuestSelectionController.IsSameCity(a, b));

    [Fact]
    public void StartedQuest_HeldOnlyWhileLoading()
    {
        Assert.True(QuestSelectionController.ShouldHoldStartedQuest(Progress(10), betweenAreas: true));
        Assert.False(QuestSelectionController.ShouldHoldStartedQuest(Progress(10), betweenAreas: false));
        Assert.False(QuestSelectionController.ShouldHoldStartedQuest(null, betweenAreas: true));
    }

    [Fact]
    public void SwitchBack_ResumesDisplacedStep()
    {
        QuestProgress displaced = new(NewQuest(10), 255, step: 1);

        QuestProgress resumed = QuestSelectionController.ResumeOrStart(displaced, displaced.Quest, 255);
        Assert.Equal(1, resumed.Step);

        Assert.Equal(0, QuestSelectionController.ResumeOrStart(displaced, displaced.Quest, 2).Step);
        Assert.Equal(0, QuestSelectionController.ResumeOrStart(displaced, NewQuest(11), 255).Step);
        Assert.Equal(0, QuestSelectionController.ResumeOrStart(null, displaced.Quest, 255).Step);
    }

    private static (QuestProgress Progress, ECurrentQuestType Type)? Details(ushort id = 500, bool interruptible = true,
        byte sequence = 1, int step = 0, EAlliedSociety society = EAlliedSociety.None, uint previousZone = 100,
        ushort? previousTarget = null, ECurrentQuestType type = ECurrentQuestType.Normal)
    {
        QuestStep NewStep() => new() { TerritoryId = 200 };

        QuestSequence current = QuestTestData.Seq(sequence, NewStep(), NewStep());
        QuestSequence[] sequences = sequence == 0
            ? [current]
            : [QuestTestData.Seq((byte)(sequence - 1),
                new QuestStep { TerritoryId = previousZone, TargetTerritoryId = previousTarget }), current];
        Quest quest = QuestTestData.CreateQuest(new QuestId(id), sequences);
        quest.Root.Interruptible = interruptible;
        quest.Info.AlliedSociety.Returns(society);
        return (new QuestProgress(quest, sequence, step), type);
    }

    private static bool Interruptible((QuestProgress Progress, ECurrentQuestType Type)? details,
        EAutomationType automation = EAutomationType.Automatic, bool hasExternalOperation = false,
        bool isPriority = false) =>
        QuestSelectionController.IsInterruptible(details, automation, hasExternalOperation, _ => isPriority);

    [Fact]
    public void Interruptible_FirstStepLeavesZone()
    {
        Assert.True(Interruptible(Details()));
    }

    [Fact]
    public void Interruptible_FalseForEachBlocker()
    {
        Assert.False(Interruptible(Details(), hasExternalOperation: true));
        Assert.False(Interruptible(Details(), EAutomationType.SingleQuestA));
        Assert.False(Interruptible(Details(), EAutomationType.SingleQuestB));
        Assert.False(Interruptible(null));
        Assert.False(Interruptible(Details(type: ECurrentQuestType.Simulated)));
        Assert.False(Interruptible(Details(interruptible: false)));
        Assert.False(Interruptible(Details(sequence: 0)));
        Assert.False(Interruptible(Details(), isPriority: true));
        Assert.False(Interruptible(Details(id: 1048)));
        Assert.False(Interruptible(Details(society: EAlliedSociety.Amaljaa)));
        Assert.False(Interruptible(Details(step: 1)));
        Assert.False(Interruptible(Details(previousZone: 200)));
    }

    [Fact]
    public void Interruptible_FalseAfterDoorIntoZone() =>
        Assert.False(Interruptible(Details(previousTarget: 200)));

    [Fact]
    public void Pick_FirstAvailablePriority()
    {
        ElementId? picked = QuestSelectionController.PickPriorityQuest(Slots(), false,
            () => [new PriorityQuestInfo(new QuestId(1), "locked"), new PriorityQuestInfo(new QuestId(2)), new PriorityQuestInfo(new QuestId(3))]);

        Assert.Equal(new QuestId(2), picked);
    }

    [Fact]
    public void Pick_NoneAvailable_ReturnsNull()
    {
        Assert.Null(QuestSelectionController.PickPriorityQuest(Slots(), false,
            () => [new PriorityQuestInfo(new QuestId(1), "locked")]));
    }

    [Fact]
    public void Pick_SameAsStarted_ReturnsNull()
    {
        Assert.Null(QuestSelectionController.PickPriorityQuest(Slots(started: Progress(2)), false,
            () => [new PriorityQuestInfo(new QuestId(2))]));
    }

    [Fact]
    public void Pick_BlockedNeverReadsList()
    {
        IEnumerable<PriorityQuestInfo> Unread() => throw new InvalidOperationException();

        Assert.Null(QuestSelectionController.PickPriorityQuest(Slots(next: Progress(2)), false, Unread));
        Assert.Null(QuestSelectionController.PickPriorityQuest(Slots(simulated: Progress(2)), false, Unread));
        Assert.Null(QuestSelectionController.PickPriorityQuest(Slots(), true, Unread));
    }

    private sealed class FakeState : IQuestSelectionState
    {
        public bool InDuty { get; set; }
        public bool BetweenAreas { get; set; }
        public HashSet<ElementId> Accepted { get; } = [];
        public HashSet<ElementId> Hidden { get; } = [];
        public HashSet<ElementId> Collecting { get; } = [];
        public HashSet<ElementId> StoryLocked { get; } = [];
        public HashSet<ElementId> Complete { get; } = [];
        public HashSet<ElementId> Ready { get; } = [];
        public HashSet<ElementId> ReadyIgnoringLevel { get; } = [];
        public HashSet<ElementId> Redo { get; } = [];
        public HashSet<ElementId> ClassJob { get; } = [];
        public Dictionary<ElementId, byte> Sequences { get; } = [];
        public QuestReference Current { get; set; } = QuestReference.NoQuest(MainScenarioQuestState.Available);
        public QuestReference? WithoutPriority { get; set; }
        public int CurrentQueries { get; private set; }
        public bool? LastAllowNewMainScenario { get; private set; }

        public bool IsAccepted(ElementId questId) => Accepted.Contains(questId);
        public bool IsHidden(ElementId questId) => Hidden.Contains(questId);
        public bool StillCollecting(ElementId questId) => Collecting.Contains(questId);
        public bool WaitsForStory(ElementId questId) => StoryLocked.Contains(questId);
        public bool IsComplete(ElementId questId) => Complete.Contains(questId);

        public bool IsReadyToAccept(ElementId questId, bool ignoreLevel = false) =>
            Ready.Contains(questId) || (ignoreLevel && ReadyIgnoringLevel.Contains(questId));

        public bool CanRedo(ElementId questId) => Redo.Contains(questId);
        public bool HasClassJobAtQuestLevel(ElementId questId) => ClassJob.Contains(questId);
        public byte GetSequence(ElementId questId) => Sequences.GetValueOrDefault(questId);

        public QuestReference GetCurrentQuest(bool allowNewMsq, bool skipPriority = false)
        {
            CurrentQueries++;
            LastAllowNewMainScenario = allowNewMsq;
            return skipPriority && WithoutPriority != null ? WithoutPriority : Current;
        }
    }
}
