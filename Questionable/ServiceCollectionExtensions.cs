using JetBrains.Annotations;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Questionable.Controller.Steps.Shared;

namespace Questionable;

internal static class ServiceCollectionExtensions
{
    public static void AddTaskFactory<
        [MeansImplicitUse(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    TFactory>(
            this IServiceCollection serviceCollection)
    where TFactory : class, ITaskFactory
    {
        serviceCollection.AddSingleton<ITaskFactory, TFactory>();
        serviceCollection.AddSingleton<TFactory>();
    }

    public static void AddTaskExecutor<T,
        [MeansImplicitUse(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    TExecutor>(
            this IServiceCollection serviceCollection)
    where T : class, ITask
    where TExecutor : TaskExecutor<T>
    {
        serviceCollection.AddKeyedTransient<ITaskExecutor, TExecutor>(typeof(T));
        serviceCollection.AddTransient<TExecutor>();
    }

    public static void AddTaskFactoryAndExecutor<T,
        [MeansImplicitUse(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    TFactory,
        [MeansImplicitUse(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
    TExecutor>(
            this IServiceCollection serviceCollection)
    where TFactory : class, ITaskFactory
    where T : class, ITask
    where TExecutor : TaskExecutor<T>
    {
        serviceCollection.AddTaskFactory<TFactory>();
        serviceCollection.AddTaskExecutor<T, TExecutor>();
    }

    [RegisterServices]
    public static void AddTaskRegistrations(IServiceCollection serviceCollection)
    {
        serviceCollection.AddTaskFactory<QuestCleanUp.CheckAlliedSocietyMount>();
        serviceCollection.AddTaskExecutor<QuestCleanUp.WaitForMount, QuestCleanUp.WaitForMountExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<QuestCleanUp.CloseAddonTask, QuestCleanUp.CloseAddonFactory, QuestCleanUp.CloseAddonExecutor>();
        serviceCollection.AddTaskExecutor<AbandonQuest.Task, AbandonQuest.Executor>();
        serviceCollection.AddTaskFactory<CleanUpOtherQuests.Factory>();
        serviceCollection
            .AddTaskFactoryAndExecutor<SkipCondition.Task, SkipCondition.Factory, SkipCondition.Executor>();
        // Before the reward redeem: the step is planned again after the trip.
        serviceCollection.AddTaskFactory<JobGear.Factory>();
        serviceCollection.AddTaskExecutor<JobGear.Take, JobGear.TakeExecutor>();
        serviceCollection.AddTaskExecutor<JobGear.Done, JobGear.DoneExecutor>();
        serviceCollection.AddTaskFactory<Repair.Factory>();
        serviceCollection.AddTaskExecutor<Repair.Take, Repair.TakeExecutor>();
        serviceCollection.AddTaskExecutor<Repair.Done, Repair.DoneExecutor>();
        serviceCollection.AddTaskFactory<Mail.Factory>();
        serviceCollection.AddTaskExecutor<Mail.Take, Mail.TakeExecutor>();
        serviceCollection.AddTaskExecutor<Mail.Done, Mail.DoneExecutor>();
        serviceCollection.AddTaskFactory<NoviceHall.Factory>();
        serviceCollection.AddTaskExecutor<NoviceHall.Done, NoviceHall.DoneExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Ventures.Task, Ventures.Factory, Ventures.Executor>();
        serviceCollection.AddTaskExecutor<SummoningBell.Reach, SummoningBell.ReachExecutor>();
        serviceCollection.AddTaskExecutor<SummoningBell.Send, SummoningBell.SendExecutor>();
        serviceCollection.AddTaskExecutor<SummoningBell.Restock, SummoningBell.RestockExecutor>();
        serviceCollection.AddTaskExecutor<SummoningBell.RestockDone, SummoningBell.RestockDoneExecutor>();
        serviceCollection.AddTaskExecutor<SummoningBell.Done, SummoningBell.DoneExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<RedeemRewardItems.Task, RedeemRewardItems.Factory, RedeemRewardItems.Executor>();
        // Before class changes and travel, while still on foot.
        serviceCollection
            .AddTaskFactoryAndExecutor<SummonChocobo.Task, SummonChocobo.Factory, SummonChocobo.Executor>();
        serviceCollection.AddTaskExecutor<SummonChocobo.Restocked, SummonChocobo.RestockedExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<SwitchClassJob.Task, SwitchClassJob.Factory,
            SwitchClassJob.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<CreateGearset.Task, CreateGearset.Factory,
            CreateGearset.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<UpdateGearset.Task, UpdateGearset.Factory,
            UpdateGearset.Executor>();
        serviceCollection.AddTaskExecutor<MountStep.UnmountTask, MountStep.UnmountExecutor>();

        serviceCollection
            .AddTaskFactoryAndExecutor<StepDisabled.Task, StepDisabled.Factory,
                StepDisabled.Executor>();
        serviceCollection.AddTaskFactory<EquipRecommended.BeforeDutyOrInstance>();
        serviceCollection.AddTaskFactoryAndExecutor<Gather.Task, Gather.Factory, Gather.Executor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<WaitAtStart.WaitDelay, WaitAtStart.Factory, WaitAtStart.WaitDelayExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Meld.Task, Meld.Factory, Meld.Executor>();
        serviceCollection.AddTaskFactory<AttuneNearby.Factory>();
        serviceCollection.AddTaskExecutor<AttuneNearby.CheckWalk, AttuneNearby.CheckWalkExecutor>();
        serviceCollection.AddTaskExecutor<AttuneNearby.Done, AttuneNearby.DoneExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<MoveTo.Task, MoveTo.Factory, MoveTo.Executor>();
        serviceCollection.AddTaskExecutor<Travel.Task, Travel.Executor>();
        serviceCollection.AddTaskExecutor<MoveTo.WaitNearTask, MoveTo.WaitNearExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<SendNotification.Task, SendNotification.Factory, SendNotification.Executor>();

        serviceCollection
            .AddTaskFactoryAndExecutor<NextQuest.SetQuestTask, NextQuest.Factory, NextQuest.SetQuestExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<AetherCurrent.Attune, AetherCurrent.Factory, AetherCurrent.AttuneExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<AethernetShard.Attune, AethernetShard.Factory, AethernetShard.AttuneExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Aetheryte.Attune, Aetheryte.Factory, Aetheryte.AttuneExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<AetheryteFreeOrFavored.Register, AetheryteFreeOrFavored.Factory,
                AetheryteFreeOrFavored.RegisterExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Combat.Task, Combat.Factory, Combat.Executor>();
        serviceCollection.AddTaskExecutor<Combat.Recheck, Combat.RecheckExecutor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<Duty.OpenDutyFinderTask, Duty.Factory, Duty.OpenDutyFinderExecutor>();
        serviceCollection.AddTaskExecutor<Duty.StartAutoDutyTask, Duty.StartAutoDutyExecutor>();
        serviceCollection.AddTaskExecutor<Duty.OpenVariantDFTask, Duty.OpenVariantDFExecutor>();
        serviceCollection.AddTaskExecutor<Duty.SetAsideTask, Duty.SetAsideExecutor>();
        serviceCollection.AddTaskExecutor<Duty.GroupStopTask, Duty.GroupStopExecutor>();
        serviceCollection.AddTaskExecutor<StoryCatchUp.Replan, StoryCatchUp.ReplanExecutor>();
        serviceCollection.AddTaskFactory<Emote.Factory>();
        serviceCollection.AddTaskExecutor<Emote.UseOnObject, Emote.UseOnObjectExecutor>();
        serviceCollection.AddTaskExecutor<Emote.UseOnSelf, Emote.UseOnSelfExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<ActionStep.UseOnObject, ActionStep.Factory, ActionStep.UseOnObjectExecutor>();
        serviceCollection.AddTaskExecutor<ActionStep.UseMudraOnObject, ActionStep.UseMudraOnObjectExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<StatusOff.Task, StatusOff.Factory, StatusOff.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<FillGauge.Task, FillGauge.Factory, FillGauge.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<AssignBattlehorn.Task, AssignBattlehorn.Factory, AssignBattlehorn.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<Capture.Task, Capture.Factory, Capture.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<FieldZone.Enter, FieldZone.Factory, FieldZone.EnterExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Interact.Task, Interact.Factory, Interact.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<Say.Task, Say.Factory, Say.Executor>();
        serviceCollection.AddTaskFactory<UseItem.Factory>();
        serviceCollection.AddTaskExecutor<UseItem.UseOnGround, UseItem.UseOnGroundExecutor>();
        serviceCollection.AddTaskExecutor<UseItem.UseOnPosition, UseItem.UseOnPositionExecutor>();
        serviceCollection.AddTaskExecutor<UseItem.UseOnObject, UseItem.UseOnObjectExecutor>();
        serviceCollection.AddTaskExecutor<UseItem.UseOnSelf, UseItem.UseOnSelfExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<EquipItem.Task, EquipItem.Factory, EquipItem.Executor>();
        serviceCollection.AddTaskFactoryAndExecutor<UnequipItem.Task, UnequipItem.Factory, UnequipItem.Executor>();
        serviceCollection
            .AddTaskFactoryAndExecutor<EquipRecommended.EquipTask, EquipRecommended.Factory,
                EquipRecommended.EquipExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Craft.Task, Craft.Factory, Craft.Executor>();
        serviceCollection.AddTaskExecutor<Craft.WaitTask, Craft.WaitExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Purchase.BuyTask, Purchase.Factory, Purchase.BuyExecutor>();
        serviceCollection.AddTaskFactoryAndExecutor<Fish.Task, Fish.Factory, Fish.Executor>();
        serviceCollection.AddTaskExecutor<CustomDelivery.Task, CustomDelivery.Executor>();

        serviceCollection.AddSingleton<QuestBattle.RetryCounter>();
        serviceCollection.AddTaskFactory<QuestBattle.Factory>();
        serviceCollection.AddTaskExecutor<QuestBattle.LeaveParty, QuestBattle.LeavePartyExecutor>();
        serviceCollection
            .AddTaskExecutor<QuestBattle.Start, QuestBattle.StartExecutor>();
        serviceCollection.AddTaskExecutor<QuestBattle.EnableAi, QuestBattle.EnableAiExecutor>();
        serviceCollection
            .AddTaskExecutor<QuestBattle.WaitForExit, QuestBattle.WaitForExitExecutor>();
        serviceCollection
            .AddTaskExecutor<QuestBattle.WaitForOutcome,
                QuestBattle.WaitForOutcomeExecutor>();
        serviceCollection.AddTaskExecutor<QuestBattle.DisableAi, QuestBattle.DisableAiExecutor>();

        serviceCollection.AddTaskExecutor<WaitCondition.Task, WaitCondition.Executor>();
        serviceCollection.AddTaskFactory<WaitAtEnd.Factory>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.WaitDelay, WaitAtEnd.WaitDelayExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.StepOrSequence, WaitAtEnd.StepOrSequenceExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.CompletionFlags, WaitAtEnd.CompletionFlagsExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.ObjectAtPosition, WaitAtEnd.ObjectAtPositionExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.QuestAccepted, WaitAtEnd.QuestAcceptedExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.QuestCompleted, WaitAtEnd.QuestCompletedExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.TerritoryEntered, WaitAtEnd.TerritoryEnteredExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.NextStep, WaitAtEnd.NextStepExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.EndAutomation, WaitAtEnd.EndAutomationExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.Unfilled, WaitAtEnd.UnfilledExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.ConditionActive, WaitAtEnd.ConditionActiveExecutor>();
        serviceCollection.AddTaskExecutor<WaitAtEnd.ConditionCleared, WaitAtEnd.ConditionClearedExecutor>();
    }
}
