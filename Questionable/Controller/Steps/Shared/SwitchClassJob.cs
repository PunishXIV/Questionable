using Dalamud.Game.Text.SeStringHandling;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Questionable.Controller.Steps.Interactions;
using LogMessage = Lumina.Excel.Sheets.LogMessage;
namespace Questionable.Controller.Steps.Shared;

internal static class SwitchClassJob
{
    internal sealed class Factory(ClassJobUtils classJobUtils) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.SwitchClass)
                yield break;

            // The game doesn't always know which job took the quest (1512).
            if (classJobUtils.AsIndividualJobs(step.TargetClass, quest.Id, quest.Info.Level).ToList() is not [var classJob])
                yield break;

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

    // Crafters die to the enemies on the way (1503), and only these two steps need one.
    internal static bool NeedsQuestJob(EAlliedSociety society, QuestStep step) =>
        society != EAlliedSociety.Ixal || step.InteractionType is EInteractionType.Craft or EInteractionType.CompleteQuest;

    internal static Job? ReturnJob(Quest quest, QuestSequence sequence, QuestStep step) =>
        sequence.Sequence > 0 && NeedsQuestJob(quest.Info.AlliedSociety, step)
            ? AcceptedJob(quest.Id, quest.Info.ClassJobs, quest.Info.Level,
                sequence.Steps.Any(x => x.InteractionType is EInteractionType.Combat or EInteractionType.SinglePlayerDuty or EInteractionType.Duty))
            : null;

    internal static unsafe Job? AcceptedJob(ElementId id, IReadOnlyList<Job> questJobs, int questLevel, bool fights = false)
    {
        if (id is not QuestId questId || !QuestManager.Instance()->IsQuestAccepted(questId.Value))
            return null;

        Job accepted = (Job)QuestManager.Instance()->GetQuestById(questId.Value)->AcceptClassJob;
        Job current = (Job)PlayerState.Instance()->CurrentClassJobId;
        return NeedsSwitch(accepted, current, questJobs, current.Level(), accepted.Level(), questLevel, fights,
            AnimaWeapon.LocksJob(id)) ? accepted : null;
    }

    // Any-job quests still need a high enough combat job (2012, 661).
    internal static bool NeedsSwitch(Job accepted, Job current, IReadOnlyList<Job> questJobs, int currentLevel,
        int acceptedLevel, int questLevel, bool fights = false, bool jobLocked = false) =>
        accepted != Job.ADV && accepted != current && questJobs.Count > 0 &&
        (jobLocked || !questJobs.Contains(current) || (currentLevel < questLevel && acceptedLevel >= questLevel) ||
         (fights && IsHandOrLand(current) && !IsHandOrLand(accepted)));

    private static bool IsHandOrLand(Job job) => job is >= Job.CRP and <= Job.FSH;

    internal sealed record Task(Job ClassJob) : ITask
    {
        public override string ToString() => $"SwitchJob({ClassJob})";
    }

    internal sealed class Attempt(Job job, IDataManager dataManager)
    {
        // "Insufficient Armoury Chest space."
        private static readonly uint[] ArmoryFullMessages = [722, 759];
        // "Unable to equip “<gear set>.” One or more items missing."
        private const uint ItemsMissingMessage = 760;
        private bool _armoryFull;
        private bool _itemsMissing;
        private DateTime? _giveUpAt;

        public Job Job => job;

        public void ThrowIfRefused()
        {
            if (!ClassJobUtils.CanSwitchJob)
                _giveUpAt = null;
            else
                _giveUpAt ??= DateTime.Now.AddSeconds(15);

            if (Refusal(job, _armoryFull, _itemsMissing, DateTime.Now > _giveUpAt, ClassJobUtils.CanEquip) is { } refusal)
                throw refusal;
        }

        internal static Exception? Refusal(Job job, bool armoryFull, bool itemsMissing, bool timedOut, Func<Job, bool> canEquip)
        {
            if (armoryFull)
                return new NeedsPlayerException(_LE("The Armoury Chest is full, so the game won't switch to {0}. Make room in it, then restart Questionable.", job));
            if (itemsMissing || timedOut && !canEquip(job))
                return new NeedsPlayerException(_LE("The {0} gearset is missing items, so the game won't switch to it. Update the gearset, then restart Questionable.", job));
            return timedOut ? new TaskException(_LE("Could not switch to {0}", job)) : null;
        }

        public void OnErrorToast(string text)
        {
            _armoryFull |= ArmoryFullMessages.Any(id =>
                GameFunctions.GameStringEquals(text, dataManager.GetString<LogMessage>(id, x => x.Text)));
            _itemsMissing |= GameFunctions.GameStringEquals(text,
                dataManager.GetString<LogMessage>(ItemsMissingMessage, x => x.Text));
        }
    }

    internal sealed class Executor(ClassJobUtils classJobUtils, IDataManager dataManager)
        : DelayedTaskExecutor<Task>(TimeSpan.Zero), IToastAware
    {
        private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);
        private Attempt? _attempt;
        private bool _switching;
        private DateTime? _settledAt;

        protected override bool StartInternal()
        {
            _switching |= !IsCurrentJob(Task.ClassJob);
            _attempt ??= new(Task.ClassJob, dataManager);
            if (!classJobUtils.SwitchJob(Task.ClassJob))
                throw new NeedsPlayerException(_LE("No gearset found for {0}", Task.ClassJob));
            return true;
        }

        protected override ETaskResult UpdateInternal()
        {
            // A teleport right after a job switch often fails.
            if (IsCurrentJob(Task.ClassJob))
                return _switching && DateTime.Now < (_settledAt ??= DateTime.Now + Settle)
                    ? ETaskResult.StillRunning
                    : ETaskResult.TaskComplete;

            _attempt?.ThrowIfRefused();
            if (ClassJobUtils.CanSwitchJob && EzThrottler.Throttle("SwitchJob"))
                StartInternal();
            return ETaskResult.StillRunning;
        }

        public bool OnErrorToast(SeString message)
        {
            _attempt?.OnErrorToast(message.TextValue);
            return false;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
