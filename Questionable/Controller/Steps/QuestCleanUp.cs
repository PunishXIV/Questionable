using FFXIVClientStructs.FFXIV.Component.GUI;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Questionable.Controller.Steps.Shared;
namespace Questionable.Controller.Steps;

internal static class QuestCleanUp
{
    internal static bool UsesSocietyMount(Quest quest, int from = 0) =>
        quest.AllSteps().Any(x => x.Sequence.Sequence >= from &&
            ((x.Step.Action is { } action && action.RequiresMount()) ||
             (x.Step.InteractionType == EInteractionType.Combat && x.Step.KillEnemyDataIds.Contains(8593))));

    // Other quests can put you on the same mount (4279).
    internal static bool MissedIssuer(Quest quest, QuestSequence sequence, IEnumerable<uint> issuers) =>
        quest.Info.AlliedSociety != EAlliedSociety.None && Issuer(quest, sequence, issuers) == null;

    internal static QuestStep? Issuer(Quest quest, QuestSequence sequence, IEnumerable<uint> issuers) =>
        quest.AllSequences()
            .Where(x => x.Sequence > 0 && x.Sequence < sequence.Sequence)
            .SelectMany(x => x.Steps)
            .LastOrDefault(x => x.DataId is { } id && issuers.Contains(id));

    internal sealed class CheckAlliedSocietyMount(AetheryteData aetheryteData, AlliedSocietyData alliedSocietyData, ILogger<CheckAlliedSocietyMount> logger) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (OnMount(quest, sequence, step) is { } task)
                return [task];

            if (OnSocietyMount(alliedSocietyData) || step.Action is not { } action || !action.RequiresMount() ||
                Issuer(quest, sequence, alliedSocietyData.Mounts.Values.SelectMany(x => x.IssuerDataIds)) is not { DataId: { } issuer } issuerStep)
                return [];

            logger.LogInformation("Not on the society mount for {Action}, talking to {Issuer} again", action, issuer);
            return
            [
                new Travel.Task(issuerStep.TerritoryId, issuerStep.Position, issuer),
                new Interact.Task(issuer, quest, EInteractionType.None, SkipMarkerCheck: true),
                new WaitForMount(),
            ];
        }

        private ITask? OnMount(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (sequence.Sequence == 0)
                return null;

            if (GameFunctions.GetMountId() is { } mountId &&
                alliedSocietyData.Mounts.TryGetValue(mountId, out AlliedSocietyMount? mountConfiguration))
            {
                if (quest.Id.Value == 4349)
                {
                    logger.LogInformation("Quest 4349 reuses this Moogle society mount; carrying on");
                    return null;
                }

                EAetheryteLocation targetAetheryte = mountConfiguration.ClosestAetheryte;
                ITask leaveMount = MappingTheRealmIpc.ReplacesVnavmesh
                    ? new MountStep.UnmountTask()
                    : new AetheryteShortcut.Task(quest.Id, targetAetheryte, aetheryteData.TerritoryIds[targetAetheryte]);

                // The turn-in can't be done on a society mount.
                if (sequence.Sequence == 255)
                {
                    logger.LogInformation("Mount can't be used to finish quest; {Task}", leaveMount);
                    return leaveMount;
                }

                if (!UsesSocietyMount(quest))
                {
                    logger.LogInformation("Quest doesn't use any mount actions, unmounting");
                    return new MountStep.UnmountTask();
                }

                if (MissedIssuer(quest, sequence, mountConfiguration.IssuerDataIds))
                {
                    logger.LogInformation("Haven't talked to mount NPC for this allied society quest; {Task}", leaveMount);
                    return leaveMount;
                }
            }

            return null;
        }
    }

    private static bool OnSocietyMount(AlliedSocietyData alliedSocietyData) =>
        GameFunctions.GetMountId() is { } mountId && alliedSocietyData.Mounts.ContainsKey(mountId);

    // Travelling before you're on the mount lets MappingTheRealm teleport, which loses it (2200).
    internal sealed record WaitForMount : ITask
    {
        public override string ToString() => "WaitForMount";
    }

    internal sealed class WaitForMountExecutor(AlliedSocietyData alliedSocietyData) : TaskExecutor<WaitForMount>
    {
        private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(10);
        private DateTime _giveUpAt;

        protected override bool Start()
        {
            _giveUpAt = DateTime.Now + GiveUpAfter;
            return !OnSocietyMount(alliedSocietyData);
        }

        public override ETaskResult Update()
        {
            if (OnSocietyMount(alliedSocietyData))
                return ETaskResult.TaskComplete;
            if (DateTime.Now > _giveUpAt)
                throw new TaskException(_LE("Talking to the quest NPC again didn't put you back on the mount this quest needs"));
            return ETaskResult.StillRunning;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed class CloseAddonFactory(GameGuiAdapter gameGui) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (IsAddonOpen("GatheringMasterpiece"))
                yield return new CloseAddonTask("GatheringMasterpiece");

            if (IsAddonOpen("Gathering"))
                yield return new CloseAddonTask("Gathering");
        }

        private unsafe bool IsAddonOpen(string name) => gameGui.TryGetAddonByName(name, out AtkUnitBase* addon) && addon->IsVisible;
    }

    internal sealed record CloseAddonTask(string AddonName) : ITask
    {
        public override string ToString() => $"CloseAddon({AddonName})";
    }

    internal sealed class CloseAddonExecutor(GameGuiAdapter gameGui) : TaskExecutor<CloseAddonTask>
    {
        protected override unsafe bool Start()
        {
            if (gameGui.TryGetAddonByName(Task.AddonName, out AtkUnitBase* addon))
            {
                addon->FireCallbackInt(-1);
                return true;
            }

            return false;
        }

        public override ETaskResult Update() => ETaskResult.TaskComplete;

        public override bool ShouldInterruptOnDamage() => false;
    }
}
