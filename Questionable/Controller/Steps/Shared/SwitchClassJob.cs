using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Interactions;
namespace Questionable.Controller.Steps.Shared;

internal static class SwitchClassJob
{
    internal sealed class Factory(ClassJobUtils classJobUtils) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.SwitchClass)
                yield break;

            Job classJob = classJobUtils.AsIndividualJobs(step.TargetClass, quest.Id).Single();
            if (ClassJobUtils.ClassToJobStone(classJob) is (Job job, ushort jobStone))
            {
                yield return new Task(job);
                yield return new UnequipItem.Task(jobStone);
                yield break;
            }
            yield return new Task(classJob);
        }
    }

    internal static QuestStep? EarlierSwitch(QuestSequence sequence, QuestStep step) =>
        step.InteractionType == EInteractionType.SwitchClass
            ? null
            : sequence.Steps.Take(sequence.Steps.IndexOf(step)).LastOrDefault(x => x.InteractionType == EInteractionType.SwitchClass);

    internal static unsafe bool IsCurrentJob(Job job) => PlayerState.Instance()->CurrentClassJobId == (uint)job;

    internal static unsafe Job? AcceptedJob(ElementId id, IReadOnlyList<Job> questJobs, int questLevel, bool fights = false)
    {
        if (id is not QuestId questId || !QuestManager.Instance()->IsQuestAccepted(questId.Value))
            return null;

        Job accepted = (Job)QuestManager.Instance()->GetQuestById(questId.Value)->AcceptClassJob;
        Job current = (Job)PlayerState.Instance()->CurrentClassJobId;
        return NeedsSwitch(accepted, current, questJobs, Level(current), Level(accepted), questLevel, fights) ? accepted : null;
    }

    // A quest any job can do still needs a high enough job (2012 accepted as SGE, then an ARC unlock left the player on ARC 4).
    // Its fights also need a combat job: a crafting quest in between left the player on WVR for 661's fight.
    internal static bool NeedsSwitch(Job accepted, Job current, IReadOnlyList<Job> questJobs, int currentLevel,
        int acceptedLevel, int questLevel, bool fights = false) =>
        accepted != Job.ADV && accepted != current && questJobs.Count > 0 &&
        (!questJobs.Contains(current) || (currentLevel < questLevel && acceptedLevel >= questLevel) ||
         (fights && IsHandOrLand(current) && !IsHandOrLand(accepted)));

    private static bool IsHandOrLand(Job job) => job is >= Job.CRP and <= Job.FSH;

    private static unsafe int Level(Job job)
    {
        PlayerState* playerState = PlayerState.Instance();
        int index = job.GetData().ExpArrayIndex;
        return playerState != null && index >= 0 && index < playerState->ClassJobLevels.Length
            ? playerState->ClassJobLevels[index]
            : 0;
    }

    internal sealed record Task(Job ClassJob) : ITask
    {
        public override string ToString() => $"SwitchJob({ClassJob})";
    }

    internal sealed class Executor(ClassJobUtils classJobUtils) : DelayedTaskExecutor<Task>(TimeSpan.Zero)
    {
        protected override unsafe bool StartInternal()
        {
            if (!classJobUtils.SwitchJob(Task.ClassJob))
                throw new NeedsPlayerException($"No gearset found for {Task.ClassJob}");
            return true;
        }

        private DateTime? _giveUpAt;

        protected unsafe override ETaskResult UpdateInternal()
        {
            if (PlayerState.Instance()->CurrentClassJobId == (uint)Task.ClassJob)
                return ETaskResult.TaskComplete;
            // A shop or event still closing isn't a failed switch.
            if (!ClassJobUtils.CanSwitchJob)
            {
                _giveUpAt = null;
                return ETaskResult.StillRunning;
            }
            _giveUpAt ??= DateTime.Now.AddSeconds(15);
            if (DateTime.Now > _giveUpAt)
                throw new TaskException($"Could not switch to {Task.ClassJob}");
            if (EzThrottler.Throttle("SwitchJob"))
                StartInternal();
            return ETaskResult.StillRunning;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
