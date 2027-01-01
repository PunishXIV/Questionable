using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using Questionable.Controller.Steps.Common;
using Questionable.Controller.Steps.Shared;
using EventHandler = FFXIVClientStructs.FFXIV.Client.Game.Event.EventHandler;
namespace Questionable.Controller.Steps.Interactions;

internal static class FieldZone
{
    internal const uint Bozja = 920;
    internal const uint Zadnor = 975;
    internal const uint Gangos = 915;
    internal const uint Sjeros = 1032080;

    private static readonly uint[] Eureka = [732, 763, 795, 827];

    private const uint EntranceTalk = 721601; // CtsMycEntranceNormal
    private const uint DelubrumContent = 30;
    private const uint ZadnorContent = 33;
    private const ushort RankQuest = 3943;
    private const ushort DelubrumQuest = 4026;

    internal static bool IsEntrance(QuestStep step) =>
        step is { DataId: Sjeros, TargetTerritoryId: (ushort)Bozja or (ushort)Zadnor };

    // Sjeros lists only what is unlocked. A count that doesn't fit means another menu, so nothing is picked.
    internal static int? Option(bool zadnor, bool delubrumOpen, bool zadnorOpen, bool showsRank, int count)
    {
        if (!delubrumOpen)
            return !zadnor && count == (showsRank ? 4 : 3) ? 0 : null;
        if (count == (zadnor ? 2 : 3))
            return 0;
        if (count != (zadnorOpen ? 5 : 4) || (zadnor && !zadnorOpen))
            return null;
        return zadnor ? 0 : zadnorOpen ? 2 : 1;
    }

    internal static bool CanCommence(uint territoryId, uint popped) =>
        popped == 0 || popped == (territoryId == Zadnor ? 778u : 735u);

    internal static bool CanLeave(uint territoryId, bool inCombat) =>
        !inCombat && (territoryId is Bozja or Zadnor || Eureka.Contains(territoryId));

    internal sealed class Factory(ClassJobUtils classJobUtils) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (!IsEntrance(step))
                yield break;

            if (classJobUtils.StoryJobToSwitchTo() is { } combatJob)
                yield return new SwitchClassJob.Task(combatJob);
            yield return new Enter(step.TargetTerritoryId!.Value);
        }
    }

    internal sealed record Enter(uint TerritoryId) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;

        public override string ToString() => $"EnterFieldZone({TerritoryId})";
    }

    internal sealed class EnterExecutor(GameFunctions gameFunctions, ICondition condition, IClientState clientState,
        TerritoryData territoryData, ILogger<EnterExecutor> logger) : TaskExecutor<Enter>
    {
        private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(60);
        private DateTime _giveUpAt;
        private DateTime _nextTry;

        protected override bool Start()
        {
            _giveUpAt = DateTime.Now + GiveUpAfter;
            _nextTry = DateTime.MinValue;
            return true;
        }

        public override ETaskResult Update()
        {
            if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
                return ETaskResult.StillRunning;

            if (clientState.TerritoryType == Task.TerritoryId)
                return ETaskResult.TaskComplete;

            if (DateTime.Now > _giveUpAt)
                throw CouldNotEnter();

            if (DateTime.Now < _nextTry)
                return ETaskResult.StillRunning;
            _nextTry = DateTime.Now.AddSeconds(1);

            if (!Commence() && !PickTalk() && !PickOption())
                NpcVisit.Talk(Sjeros, gameFunctions, condition, ref _nextTry);
            return ETaskResult.StillRunning;
        }

        private unsafe bool Commence()
        {
            if (!GenericHelpers.TryGetAddonMaster(out AddonMaster.ContentsFinderConfirm confirm) || !confirm.IsAddonReady)
                return false;

            ContentsFinder* finder = ContentsFinder.Instance();
            if (finder != null && CanCommence(Task.TerritoryId, finder->QueueInfo.PoppedQueueEntry.Id))
                confirm.Commence();
            return true;
        }

        private static unsafe bool PickTalk()
        {
            if (!GenericHelpers.TryGetAddonMaster(out AddonMaster.SelectIconString menu) || !menu.IsAddonReady)
                return false;

            EventHandlerSelector* selector = EventHandlerSelector.Instance();
            EventFramework* events = EventFramework.Instance();
            if (selector == null || events == null || selector->Target == null)
                return true;

            for (int i = 0; i < Math.Min(selector->OptionsCount, selector->Options.Length); i++)
            {
                EventHandler* handler = selector->Options[i].Handler;
                if (handler == null || handler->Info.EventId.Id != EntranceTalk)
                    continue;

                events->InteractWithHandlerFromSelector(i);
                break;
            }

            return true;
        }

        private unsafe bool PickOption()
        {
            if (!GenericHelpers.TryGetAddonByName("SelectString", out AddonSelectString* menu) ||
                !GenericHelpers.IsAddonReady(&menu->AtkUnitBase))
                return false;

            EventFramework* events = EventFramework.Instance();
            EventHandler* talk = events == null ? null : events->GetEventHandlerById(EntranceTalk);
            if (talk == null || talk->Scene < 0)
                return true;

            bool delubrumOpen = UIState.IsPublicContentUnlocked(DelubrumContent) &&
                (QuestManager.IsQuestComplete(DelubrumQuest) || QuestManager.GetQuestSequence(DelubrumQuest) >= 3);
            int count = menu->PopupMenu.PopupMenu.EntryCount;
            int? option = Option(Task.TerritoryId == Zadnor, delubrumOpen, UIState.IsPublicContentUnlocked(ZadnorContent),
                QuestManager.IsQuestComplete(RankQuest), count);
            logger.LogInformation("Entrance menu with {Count} options, picking {Option}", count, option);
            if (option == null)
                throw CouldNotEnter();

            menu->AtkUnitBase.FireCallbackInt(option.Value);
            return true;
        }

        private NeedsPlayerException CouldNotEnter() =>
            new(_LE("Questionable couldn't get you into {0}. Enter it yourself, then start Questionable again.",
                territoryData.GetName(Task.TerritoryId) ?? Task.TerritoryId.ToString(CultureInfo.InvariantCulture)));

        public override bool ShouldInterruptOnDamage() => false;
    }
}
