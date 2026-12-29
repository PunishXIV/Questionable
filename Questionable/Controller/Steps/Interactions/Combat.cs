using Questionable.Controller.CombatModules;
using Questionable.Controller.Steps.Shared;
namespace Questionable.Controller.Steps.Interactions;

internal static class Combat
{
    internal sealed class Factory(ExcelFunctions excelFunctions) : ITaskFactory
    {
        private const ushort Mount147Id = 147;

        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.Combat)
                yield break;
            if (!step.EnemySpawnType.HasValue)
                throw new ArgumentException($"{nameof(step.EnemySpawnType)} is missing", nameof(step));

            if (GameFunctions.GetMountId() != MagitekArmorModule.MountId &&
                GameFunctions.GetMountId() != Mount147Id)
            {
                yield return new MountStep.UnmountTask();
            }

            if (step.CombatDelaySecondsAtStart != null)
                yield return new WaitAtStart.WaitDelay(TimeSpan.FromSeconds(step.CombatDelaySecondsAtStart.Value));

            double delayAfter = 1.5f;
            switch (step.EnemySpawnType)
            {
                case EEnemySpawnType.AfterInteraction:
                    if (!step.DataId.HasValue)
                        throw new ArgumentException($"{nameof(step.DataId)} is missing", nameof(step));

                    yield return Opener(excelFunctions, quest, step);
                    yield return new WaitAtEnd.WaitDelay(TimeSpan.FromSeconds(delayAfter));
                    yield return CreateTask(quest, sequence, step);
                    break;

                case EEnemySpawnType.AfterItemUse:
                    if (!step.ItemId.HasValue)
                        throw new ArgumentException($"{nameof(step.ItemId)} is missing", nameof(step));

                    if (step.GroundTarget == true)
                    {
                        if (step.DataId != null)
                        {
                            yield return new UseItem.UseOnGround(quest.Id, step.DataId.Value, step.ItemId.Value,
                                step.CompletionQuestVariablesFlags, StartingCombat: true);
                        }
                        else
                        {
                            if (!step.Position.HasValue)
                                throw new ArgumentException($"{nameof(step.Position)} is missing", nameof(step));

                            yield return new UseItem.UseOnPosition(quest.Id, step.Position.Value, step.ItemId.Value,
                                step.CompletionQuestVariablesFlags, StartingCombat: true);
                        }
                    }
                    else if (step.DataId != null)
                    {
                        yield return new UseItem.UseOnObject(quest.Id, step.DataId.Value, step.ItemId.Value,
                            step.CompletionQuestVariablesFlags, StartingCombat: true);
                    }
                    else
                    {
                        yield return new UseItem.UseOnSelf(quest.Id, step.ItemId.Value,
                            step.CompletionQuestVariablesFlags, StartingCombat: true);
                    }

                    yield return new WaitAtEnd.WaitDelay(TimeSpan.FromSeconds(delayAfter));
                    yield return CreateTask(quest, sequence, step);
                    break;

                case EEnemySpawnType.AfterAction:
                    if (!step.DataId.HasValue)
                        throw new ArgumentException($"{nameof(step.DataId)} is missing", nameof(step));
                    if (!step.Action.HasValue)
                        throw new ArgumentException($"{nameof(step.Action)} is missing", nameof(step));

                    if (!step.Action.Value.RequiresMount())
                        yield return new MountStep.UnmountTask();
                    yield return new ActionStep.UseOnObject(step.DataId.Value, Quest: null, step.Action.Value, CompletionFlags: null);
                    yield return new WaitAtEnd.WaitDelay(TimeSpan.FromSeconds(delayAfter));
                    yield return CreateTask(quest, sequence, step);
                    break;

                case EEnemySpawnType.AfterEmote:
                    if (!step.Emote.HasValue)
                        throw new ArgumentException($"{nameof(step.Emote)} is missing", nameof(step));

                    yield return new MountStep.UnmountTask();
                    if (step.DataId != null)
                        yield return new Emote.UseOnObject(step.Emote.Value, step.DataId.Value);
                    else
                        yield return new Emote.UseOnSelf(step.Emote.Value);
                    yield return new WaitAtEnd.WaitDelay(TimeSpan.FromSeconds(delayAfter));
                    yield return CreateTask(quest, sequence, step);
                    break;

                case EEnemySpawnType.AutoOnEnterArea:
                    if (step.CombatDelaySecondsAtStart == null)
                        yield return new WaitAtEnd.WaitDelay(TimeSpan.FromSeconds(delayAfter));

                    yield return CreateTask(quest, sequence, step);
                    break;

                case EEnemySpawnType.OverworldEnemies:
                case EEnemySpawnType.FateEnemies:
                case EEnemySpawnType.FinishCombatIfAny:
                    yield return CreateTask(quest, sequence, step);
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(step), $"Unknown spawn type {step.EnemySpawnType}");
            }
        }

        internal static ITask Opener(ExcelFunctions excelFunctions, Quest quest, QuestStep step) =>
            step.ChatMessage is { } message
                ? Say.CreateTask(excelFunctions, quest, message)
                : new Interact.Task(step.DataId!.Value, quest, EInteractionType.None, SkipMarkerCheck: true);

        private static Task CreateTask(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (!step.EnemySpawnType.HasValue)
                throw new ArgumentException($"{nameof(step.EnemySpawnType)} is missing", nameof(step));

            bool isLastStep = sequence.Steps[^1] == step;
            return CreateTask(quest.Id,
                sequence.Sequence,
                isLastStep,
                step.EnemySpawnType.Value,
                step.KillEnemyDataIds,
                step.CompletionQuestVariablesFlags,
                step.ComplexCombatData,
                step.CombatItemUse);
        }

        internal static Task CreateTask(ElementId? elementId,
            int sequence,
            bool isLastStep,
            EEnemySpawnType enemySpawnType,
            IList<uint> killEnemyDataIds,
            IList<QuestWorkValue?> completionFlags,
            IList<ComplexCombatData> complexCombatData,
            CombatItemUse? combatItemUse)
        {
            return new(new()
            {
                ElementId = elementId,
                Sequence = sequence,
                CompletionQuestVariablesFlags = completionFlags,
                SpawnType = enemySpawnType,
                KillEnemyDataIds = killEnemyDataIds.ToList(),
                ComplexCombatDatas = complexCombatData.ToList(),
                CombatItemUse = combatItemUse,
            }, completionFlags, isLastStep);
        }
    }

    internal sealed record Recheck : ITask
    {
        public override string ToString() => "Check combat after interruption";
    }

    internal sealed class RecheckExecutor(ICondition condition)
        : TaskExecutor<Recheck>, ITaskExecutor.IExtraTaskCreator
    {
        protected override bool Start() => true;

        public override ETaskResult Update() => ETaskResult.CreateNewTasks;

        public IEnumerable<ITask> CreateExtraTasks()
        {
            if (!condition[ConditionFlag.InCombat])
                yield break;

            if (condition[ConditionFlag.Mounted])
                yield return new MountStep.UnmountTask();

            yield return Factory.CreateTask(elementId: null, -1, isLastStep: false,
                EEnemySpawnType.FinishCombatIfAny, [], [], [], combatItemUse: null);
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed record Task
    (
        CombatController.CombatData CombatData,
        IList<QuestWorkValue?> CompletionFlags,
        bool IsLastStep) : ITask
    {
        public override string ToString()
        {
            if (CombatData.SpawnType == EEnemySpawnType.FinishCombatIfAny)
                return "HandleCombat(wait: not in combat, optional)";
            if (QuestWorkUtils.HasCompletionFlags(CompletionFlags))
                return "HandleCombat(wait: QW flags)";
            if (IsLastStep)
                return "HandleCombat(wait: next sequence)";

            return "HandleCombat(wait: not in combat)";
        }
    }

    internal sealed class Executor
    (
        CombatController combatController,
        IQuestGameState gameState) : TaskExecutor<Task>
    {
        private CombatController.EStatus _status = CombatController.EStatus.NotStarted;

        protected override bool Start() => combatController.Start(Task.CombatData);

        public override ETaskResult Update()
        {
            _status = combatController.Update();
            if (_status != CombatController.EStatus.Complete)
                return ETaskResult.StillRunning;

            if (QuestWorkUtils.HasCompletionFlags(Task.CompletionFlags) &&
                Task.CombatData.ElementId is QuestId questId)
            {
                QuestProgressInfo? questWork = gameState.GetQuestProgressInfo(questId);
                if (questWork == null)
                    return ETaskResult.StillRunning;

                if (QuestWorkUtils.Matches(Task.CompletionFlags, questWork))
                    return ETaskResult.TaskComplete;

                return ETaskResult.StillRunning;
            }

            if (Task.IsLastStep)
                return ETaskResult.StillRunning;

            combatController.Stop("Combat task complete");
            return ETaskResult.TaskComplete;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
