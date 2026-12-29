using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Shared;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed class StuckWatch(TimeProvider? timeProvider = null)
{
    internal const float MoveThreshold = 0.5f;
    internal const int MaxTries = 3;
    internal const int DelaySeconds = 30;
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private (ElementId QuestId, byte Sequence, int Step)? _step;
    private ITask? _task;
    private Vector3 _position;
    private long _since;
    private (ElementId QuestId, byte Sequence)? _redone;
    private int _redos;

    public int Tries { get; private set; }

    public EResult Update((ElementId QuestId, byte Sequence, int Step) step, ITask? task, Vector3 position,
        bool paused, int maxTries)
    {
        if (_step != step)
        {
            TrackRedos(step.QuestId, step.Sequence);
            _step = step;
            // A redo passes through every step, so counting per step would redo it forever.
            Tries = step.Step == QuestStepPlanner.CompletedStep ? _redos : 0;
            Restart(task, position);
            return EResult.None;
        }

        if (paused || !ReferenceEquals(task, _task) || Vector3.Distance(position, _position) > MoveThreshold)
        {
            Restart(task, position);
            return EResult.None;
        }

        if (_clock.GetElapsedTime(_since) < TimeSpan.FromSeconds(DelaySeconds))
            return EResult.None;

        Restart(task, position);
        bool stop = ++Tries > maxTries;
        if (step.Step == QuestStepPlanner.CompletedStep)
            _redos = stop ? 0 : Tries;
        return stop ? EResult.Stop : EResult.Retry;
    }

    public bool TryRedo(ElementId questId, byte sequence, int maxTries)
    {
        TrackRedos(questId, sequence);
        if (_redos >= maxTries)
            return false;

        _redos++;
        return true;
    }

    private void TrackRedos(ElementId questId, byte sequence)
    {
        if (_redone != (questId, sequence))
            (_redone, _redos) = ((questId, sequence), 0);
    }

    public void Reset()
    {
        _step = null;
        _task = null;
        Tries = 0;
    }

    internal static bool CanRetry(EInteractionType? stepType, ITask? task) =>
        stepType is { } type && SafeSteps.Contains(type) && IsInteraction(task);

    // An interaction the game didn't count leaves no task to retry.
    internal static bool CanRedoSequence(QuestSequence? sequence) =>
        sequence is { Steps.Count: > 0 } && sequence.Steps.All(x => SafeSteps.Contains(x.InteractionType) || x.EnemySpawnType == EEnemySpawnType.AutoOnEnterArea);

    private static readonly HashSet<EInteractionType> SafeSteps =
    [
        EInteractionType.Interact, EInteractionType.WalkTo, EInteractionType.AcceptQuest,
        EInteractionType.CompleteQuest, EInteractionType.UnlockTaxiStand, EInteractionType.AttuneAetheryte,
        EInteractionType.AttuneAethernetShard, EInteractionType.AttuneAetherCurrent,
        EInteractionType.RegisterFreeOrFavoredAetheryte, EInteractionType.Say, EInteractionType.Emote,
        EInteractionType.EquipRecommended,
    ];

    private static bool IsInteraction(ITask? task) =>
        task is Interact.Task or Aetheryte.Attune or AethernetShard.Attune or AetherCurrent.Attune
            or AetheryteFreeOrFavored.Register or Say.Task or Emote.UseOnObject or Emote.UseOnSelf
            or WaitCondition.Task or WaitAtEnd.TerritoryEntered or WaitAtEnd.CompletionFlags
            or WaitAtEnd.QuestAccepted or WaitAtEnd.QuestCompleted;

    private void Restart(ITask? task, Vector3 position)
    {
        _task = task;
        _position = position;
        _since = _clock.GetTimestamp();
    }

    internal enum EResult
    {
        None,
        Retry,
        Stop,
    }
}
