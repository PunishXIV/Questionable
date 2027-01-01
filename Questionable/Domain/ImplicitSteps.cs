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
        bool afterDuty = false;
        foreach (QuestSequence sequence in root.QuestSequence)
        {
            if (IsEmpty(sequence))
            {
                sequence.Unfilled = !FillStage(sequence, targetsOf(sequence.Sequence), last);
                filled &= !sequence.Unfilled;
                // The game brings the player back into the zone, and its marker is often below the ground (75).
                if (afterDuty && sequence.Steps is [{ InteractionType: EInteractionType.WalkTo, DataId: null } entry])
                    (entry.TargetTerritoryId, entry.Position) = (entry.TargetTerritoryId ?? (ushort)entry.TerritoryId, null);
            }

            afterDuty = sequence.LastStep()?.InteractionType == EInteractionType.Duty;
            last = sequence.Steps.LastOrDefault(x => x.Position != null || x.TargetTerritoryId != null) ?? last;
        }

        return filled;
    }

    private static bool FillStage(QuestSequence sequence, IReadOnlyList<StageTarget> targets, QuestStep? last)
    {
        QuestStep[] setup = [.. targets.Select(x => x.Setup).OfType<QuestStep>()];
        targets = [.. targets.Where(x => x.Setup == null)];
        if (sequence.EnemyPositions is { } spots)
        {
            if (!targets.Where(x => x.Counts != null).SelectMany(x => x.Enemies!).ToHashSet().SetEquals(spots.Keys))
                return false;
            targets = [.. targets.SelectMany(x => x.Counts == null ? [x] : x.Enemies!.Zip(x.Counts, (enemy, count) =>
                x with { Enemies = [enemy], Counts = [count], Position = new(spots[enemy]), Range = null }))];
        }

        // Reaching the area is enough, but for some quests only the talk in it works (447).
        if (sequence.Position != null && targets is [{ InArea: true } inside])
            targets = [new(EInteractionType.WalkTo, 0, inside.TerritoryId, inside.Position)];
        // The middle of the area is often below the ground (2709).
        else if (targets is [{ InArea: true, Type: EInteractionType.WalkTo }])
            return false;

        // A place, a battle or a setting can't say which of several targets it is for.
        if (targets.Count == 0 || (targets.Count > 1 && (sequence.Position != null || sequence.SinglePlayerDutyOptions != null || HasSettings(sequence))))
            return false;
        if (sequence.SinglePlayerDutyOptions != null && targets[0].Type is not (EInteractionType.Interact or EInteractionType.UseItem or EInteractionType.WalkTo or EInteractionType.Emote))
            return false;
        if (sequence.DutyOptions != null && sequence.DutyOptions.ContentFinderConditionId != targets[0].Duty)
            return false;
        if ((sequence.ComplexCombatData.Count > 0 || sequence.CombatItemUse != null) && targets[0].Type != EInteractionType.Combat)
            return false;

        foreach (QuestStep step in setup)
        {
            step.Mount ??= sequence.Mount;
            step.DialogueChoices = [.. step.DialogueChoices, .. sequence.DialogueChoices.Where(x => x.DataId != null && x.DataId == step.DataId)];
        }

        sequence.Steps.AddRange(setup);
        List<StageTarget> left = [.. targets.Select(x => sequence.Position is { } spot ? x with { Position = spot, Range = null } : x)];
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
            last.Mount = sequence.Mount;
            if (targets.Count > 1)
                last.DelaySecondsAtStart = sequence.DelaySecondsAtStart;
            // The marker is inside the duty; the player queues from where the last step ended.
            if (next.Duty != null)
                last.TerritoryId = zone;
            if (next.EntersZone && zone > 1 && zone != next.TerritoryId)
                (last.TerritoryId, last.TargetTerritoryId, last.Position) = (zone, (ushort)next.TerritoryId, null);
            // The rest of them disappear once enough are done (2181).
            last.Enough = next.Spare ? next.Enough : null;
            // Waiting for a bit the target never sets would never end (4395).
            var tick = next.Progress ?? new(5, (byte)(128 >> targets.IndexOf(next)));
            if (targets.Count > 1 && tick.Mask > 0 && next.Counts == null)
            {
                QuestWorkValue?[] flags = [.. Enumerable.Range(0, 6).Select(x => x == tick.Variable ? new QuestWorkValue(tick.Mask) : null)];
                // The wrong one of several people never sets its bit, so waiting for it would never end (2500).
                if (next.Spare && next.Type is EInteractionType.Interact or EInteractionType.Say or EInteractionType.Emote)
                    last.SkipConditions = new() { StepIf = new() { CompletionQuestVariablesFlags = flags } };
                else
                    last.CompletionQuestVariablesFlags = flags;
            }

            sequence.Steps.Add(last);
        }

        if (sequence.SinglePlayerDutyOptions != null)
        {
            last!.InteractionType = EInteractionType.SinglePlayerDuty;
            last.SinglePlayerDutyOptions = sequence.SinglePlayerDutyOptions;
            sequence.SinglePlayerDutyOptions = null;
        }

        MoveSettings(sequence, last!);
        last!.NextQuestId = sequence.NextQuestId;
        sequence.Position = null;
        sequence.EnemyPositions = null;
        sequence.DialogueChoices = [];
        sequence.NextQuestId = null;
        sequence.FromGameData = true;
        return true;
    }

    private static bool HasSettings(QuestSequence sequence) =>
        sequence.TargetTerritoryId != null || sequence.ComplexCombatData.Count > 0 || sequence.CombatItemUse != null || sequence.DutyOptions != null ||
        sequence.SkipConditions != null || sequence.PointMenuChoices.Count > 0;

    private static void MoveSettings(QuestSequence sequence, QuestStep step)
    {
        step.Comment = sequence.Comment ?? step.Comment;
        step.TargetTerritoryId = sequence.TargetTerritoryId ?? step.TargetTerritoryId;
        sequence.Steps[0].DelaySecondsAtStart = sequence.DelaySecondsAtStart;
        step.CombatItemUse = sequence.CombatItemUse ?? step.CombatItemUse;
        step.DutyOptions = sequence.DutyOptions ?? step.DutyOptions;
        step.SkipConditions = sequence.SkipConditions ?? step.SkipConditions;
        step.PointMenuChoices = sequence.PointMenuChoices;
        if (sequence.ComplexCombatData.Count > 0)
            (step.ComplexCombatData, step.KillEnemyDataIds) = (sequence.ComplexCombatData, []);

        sequence.Mount = null;
        sequence.TargetTerritoryId = null;
        sequence.DelaySecondsAtStart = null;
        sequence.ComplexCombatData = [];
        sequence.CombatItemUse = null;
        sequence.DutyOptions = null;
        sequence.SkipConditions = null;
        sequence.PointMenuChoices = [];
    }
}
