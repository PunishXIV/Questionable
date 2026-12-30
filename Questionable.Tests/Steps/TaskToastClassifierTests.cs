using System.Text.RegularExpressions;
using Questionable.Controller;
using Questionable.Controller.Steps.Interactions;
using Questionable.Utils;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TaskToastClassifierTests
{
    [Theory]
    [InlineData(" Event canceled. ", true)]
    [InlineData("<icon(69)>Event canceled.", true)]
    [InlineData("Commande impossible - état anormal.", true)]
    [InlineData("Event Canceled.", false)]
    [InlineData("Unrelated message", false)]
    public void EventAndStatus_KeepTextNormalization(string text, bool expected)
    {
        var classifier = new TaskToastClassifier("Event canceled.", new Regex("^Action canceled\\.$"),
            "<italic>Commande impossible – état anormal.</italic>");

        Assert.Equal(expected, classifier.IsBlockedOrCancelled(text));
    }

    [Theory]
    [InlineData("Event canceled. You are unable to carry any more items.", true)]
    [InlineData("Event canceled.", false)]
    public void FullBags_OnlyItsOwnText(string text, bool expected)
    {
        var classifier = new TaskToastClassifier("Event canceled.", new Regex("^Action canceled\\.$"), null,
            bagsFullText: "Event canceled. You are unable to carry any more items.");

        Assert.Equal(expected, classifier.IsBagsFull(text));
        Assert.False(classifier.IsBlockedOrCancelled("Event canceled. You are unable to carry any more items."));
    }

    [Theory]
    [InlineData("Action canceled. You are under attack.", true)]
    [InlineData(" Action canceled. You are under attack. ", false)]
    [InlineData("Event canceled.", false)]
    public void ActionCancellationKeepsRegexSemantics(string text, bool expected) =>
        Assert.Equal(expected, TaskRunnerFixture.CreateToasts().IsActionCancellation(text));

    [Fact]
    public void MissingRows_ClassifyNothing()
    {
        var classifier = new TaskToastClassifier(null, new Regex("^Action canceled\\.$"), null);

        Assert.False(classifier.IsBlockedOrCancelled("anything"));
        Assert.True(classifier.IsActionCancellation("Action canceled."));
    }

    [Theory]
    [InlineData("Too far away.", true)]
    [InlineData("Trop loin.", true)]
    [InlineData("Target not in line of sight.", false)]
    public void TooFarAway_MatchesAnyRow(string text, bool expected)
    {
        var classifier = new TaskToastClassifier(null, new Regex("^Action canceled\\.$"), null,
            [null, "Too far away.", "Trop loin."]);

        Assert.Equal(expected, classifier.IsTooFarAway(text));
    }

    [Theory]
    [InlineData("Target not in line of sight.", true)]
    [InlineData("Too far away.", false)]
    public void OutOfSight_IsItsOwnRow(string text, bool expected) =>
        Assert.Equal(expected, new TaskToastClassifier(null, new Regex("^Action canceled\\.$"), null,
            outOfSightText: "Target not in line of sight.").IsOutOfSight(text));

    [Fact]
    public void NoTooFarRows_MatchNothing() =>
        Assert.False(TaskRunnerFixture.CreateToasts().IsTooFarAway("Too far away."));

    [Theory]
    [InlineData(true, 0.0, true)]
    [InlineData(true, 2.5, false)]
    [InlineData(false, 0.0, false)]
    public void InteractRefusal_OnlyRightAfterTrigger(bool triggered, double secondsLater, bool expected)
    {
        DateTime at = new(2026, 11, 22, 14, 32, 50);
        Assert.Equal(expected, Interact.Executor.IsRefusal(triggered, at, at.AddSeconds(secondsLater)));
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData(null, "", false)]
    [InlineData("", null, false)]
    [InlineData("<icon(69)> First\r\nSecond – line ", "First\nSecond - line", true)]
    [InlineData("First  second", "First second", false)]
    [InlineData("First", "first", false)]
    public void GameTextComparison_KeepsNullAndCaseRules(string? left, string? right, bool expected) =>
        Assert.Equal(expected, GameStringComparison.AreEqual(left, right));

    [Theory]
    [InlineData("Cannot execute at this time.", true)]
    [InlineData("Too far away.", false)]
    public void BusyRefusal_OnlyItsOwnTexts(string text, bool expected)
    {
        var classifier = new TaskToastClassifier("Event canceled.", new Regex("^Action canceled\\.$"), null,
            busyTexts: ["Cannot execute at this time.", "Target is preoccupied. Unable to interact."]);

        Assert.Equal(expected, classifier.IsBusy(text));
    }

    [Theory]
    [InlineData("Target is preoccupied. Unable to interact.", true)]
    [InlineData("Cannot execute at this time.", false)]
    public void WalkingNpc_OnlyItsOwnText(string text, bool expected)
    {
        var classifier = new TaskToastClassifier(null, new Regex("^Action canceled\\.$"), null,
            walkingText: "Target is preoccupied. Unable to interact.");

        Assert.Equal(expected, classifier.IsWalking(text));
    }

    [Theory]
    [InlineData("Unable to use the set of gladiator's plundered arms (Lv. 15). You cannot carry more than one plundered falchion.", true)]
    [InlineData("Unable to use at this time.", false)]
    public void ItemRefusal_OnlyItsOwnTexts(string text, bool expected)
    {
        var classifier = new TaskToastClassifier(null, new Regex("^Action canceled\\.$"), null,
            itemRefusedRegexes: [null, new Regex(@"Unable to use (.*)\. You cannot carry more than one (.*)\.")]);

        Assert.Equal(expected, classifier.IsItemRefused(text));
    }
}
