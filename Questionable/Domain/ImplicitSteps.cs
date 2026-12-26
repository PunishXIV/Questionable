using Questionable.Controller.Steps.Movement;

namespace Questionable.Domain;

internal static class ImplicitSteps
{
    private static bool IsEmpty(QuestSequence sequence) =>
        sequence.Steps.Count == 0 && (sequence.Sequence is 0 or 255 || sequence.HasSteps);

    internal static QuestRoot EmptyRoot(IReadOnlyList<byte> stages) =>
        new() { QuestSequence = [.. stages.Select(x => new QuestSequence { Sequence = x, Steps = [] })] };

    // Without a position a step doesn't walk at all.
    internal static bool Place(QuestRoot root, Func<uint, uint, Vector3?> spotOf)
    {
        bool placed = true;
        foreach (QuestStep step in root.QuestSequence.SelectMany(x => x.Steps))
        {
            if (step.Position != null || step.DataId is not { } id || Travel.InteractTarget(step) != id)
                continue;

            step.Position = spotOf(id, step.TerritoryId);
            placed &= step.Position != null;
        }

        return placed;
    }

    // An empty sequence means "do what the game says"; a missing one stays missing.
    internal static bool Fill(QuestRoot root, Func<byte, IReadOnlyList<StageTarget>> targetsOf)
    {
        bool filled = true;
        QuestStep? last = null;
        foreach (QuestSequence sequence in root.QuestSequence)
        {
            if (IsEmpty(sequence))
            {
                sequence.Unfilled = !FillStage(sequence, targetsOf(sequence.Sequence), last);
                filled &= !sequence.Unfilled;
            }

            last = sequence.Steps.LastOrDefault(x => x.Position != null || x.TargetTerritoryId != null) ?? last;
        }

        return filled;
    }

    private static bool FillStage(QuestSequence sequence, IReadOnlyList<StageTarget> targets, QuestStep? last)
    {
        QuestStep[] setup = [.. targets.Select(x => x.Setup).OfType<QuestStep>()];
        targets = [.. targets.Where(x => x.Setup == null)];
        // A place or a battle can't say which of several targets it is for.
        if (targets.Count == 0 || (targets.Count > 1 && (sequence.Position != null || sequence.SinglePlayerDutyOptions != null)))
            return false;
        if (sequence.SinglePlayerDutyOptions != null && targets[0].Type is not (EInteractionType.Interact or EInteractionType.UseItem or EInteractionType.WalkTo))
            return false;

        sequence.Steps.AddRange(setup);
        List<StageTarget> left = [.. targets.Select(x => x with { Position = sequence.Position ?? x.Position })];
        targets = [.. left];
        while (left.Count > 0)
        {
            StageTarget next = last == null
                ? left[0]
                : left.OrderBy(x => x.Todo).ThenBy(x => last.Position is { } from && x.TerritoryId == last.TerritoryId
                    ? Vector3.Distance(x.Position, from)
                    : float.MaxValue).First();
            left.Remove(next);
            uint zone = last?.TargetTerritoryId ?? last?.TerritoryId ?? 0;
            last = next.ToStep();
            last.DialogueChoices = sequence.DialogueChoices;
            // The marker is inside the duty; the player queues from where the last step ended.
            if (next.Duty != null)
                last.TerritoryId = zone;
            if (next.EntersZone && zone > 1 && zone != next.TerritoryId)
                (last.TerritoryId, last.TargetTerritoryId, last.Position) = (zone, (ushort)next.TerritoryId, null);
            // Waiting for a bit the target never sets would never end (4395).
            var tick = next.Progress ?? new(5, (byte)(128 >> targets.IndexOf(next)));
            if (targets.Count > 1 && tick.Mask > 0)
                last.CompletionQuestVariablesFlags = [.. Enumerable.Range(0, 6).Select(x => x == tick.Variable ? new QuestWorkValue(tick.Mask) : null)];
            sequence.Steps.Add(last);
        }

        if (sequence.SinglePlayerDutyOptions != null)
        {
            last!.InteractionType = EInteractionType.SinglePlayerDuty;
            last.SinglePlayerDutyOptions = sequence.SinglePlayerDutyOptions;
            sequence.SinglePlayerDutyOptions = null;
        }

        last!.NextQuestId = sequence.NextQuestId;
        sequence.Position = null;
        sequence.DialogueChoices = [];
        sequence.NextQuestId = null;
        sequence.FromGameData = true;
        return true;
    }
}
