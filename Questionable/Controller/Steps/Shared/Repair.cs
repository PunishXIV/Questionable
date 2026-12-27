using ECommons.ExcelServices;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Common;
using Questionable.Controller.Steps.Movement;
using static Questionable.Controller.Steps.ITaskExecutor;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Shared;

internal static class Repair
{
    private const uint RepairAction = 6;
    private const uint RepairTalk = 720915; // CmnDefNpcRepair
    private const float ConditionPerPercent = 300f;
    private static readonly BetweenQuests.Backoff Retry = new();

    internal static bool Active { get; private set; }

    // The menders named in the script can be locked behind a quest (1008910).
    internal static uint[] FindMenders(IEnumerable<ENpcBase> npcs, CustomTalk talk)
    {
        HashSet<uint> locked = [.. talk.Script.Where(x => x.ScriptInstruction.ExtractText().StartsWith("ENPC_", StringComparison.Ordinal))
            .Select(x => x.ScriptArg)];
        return [.. npcs.Where(x => !locked.Contains(x.RowId) && x.ENpcData.Any(y => y.RowId == talk.RowId)).Select(x => x.RowId)];
    }

    // Many menders list their shops first.
    internal static int RepairEntry(IEnumerable<string> entries, string repairOption) =>
        entries.ToList().FindIndex(x => GameFunctions.GameStringEquals(repairOption, x));

    internal static bool IsWorn(ushort condition, int belowPercent) => condition / ConditionPerPercent < belowPercent;

    private static unsafe List<uint> WornItems(int belowPercent)
    {
        InventoryContainer* equipped = InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        List<uint> worn = [];
        if (equipped == null)
            return worn;

        for (int i = 0; i < equipped->Size; i++)
        {
            InventoryItem item = equipped->Items[i];
            if (item.ItemId != 0 && IsWorn(item.Condition, belowPercent))
                worn.Add(item.ItemId);
        }

        return worn;
    }

    // Needs the repair class within 10 levels of the item, and that Dark Matter grade or better.
    private static unsafe bool CanSelfRepair(IDataManager dataManager, uint itemId)
    {
        if (dataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } item ||
            item.ClassJobRepair.ValueNullable is not { } repairJob ||
            item.ItemRepair.ValueNullable?.Item.RowId is not { } darkMatter)
            return false;

        InventoryManager* inventory = InventoryManager.Instance();
        if (!dataManager.GetExcelSheet<ItemRepairResource>()
                .Any(x => x.Item.RowId >= darkMatter && inventory->GetInventoryItemCount(x.Item.RowId) > 0))
            return false;

        short level = ((Job)repairJob.RowId).Level();
        return level >= Math.Max(item.LevelEquip - 10, 1);
    }

    internal sealed class Factory(
        Configuration configuration,
        QuestFunctions questFunctions,
        GameFunctions gameFunctions,
        ICondition condition,
        IDataManager dataManager,
        QuestPriorityManager priorityManager,
        ILogger<Factory> logger) : ITaskFactory
    {
        private readonly Lazy<uint[]> _menders = new(() => FindMenders(dataManager.GetExcelSheet<ENpcBase>(),
            dataManager.GetExcelSheet<CustomTalk>().GetRow(RepairTalk)));

        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            int belowPercent = configuration.General.RepairBelowPercent;
            if (!configuration.General.RepairGear || Retry.Waiting ||
                !BetweenQuests.CanDetour(quest, step, questFunctions, condition, gameFunctions, priorityManager))
                return [];

            List<uint> worn = WornItems(belowPercent);
            if (worn.Count == 0)
                return [];

            if (worn.TrueForAll(x => CanSelfRepair(dataManager, x)))
            {
                logger.LogInformation("Repairing {Count} worn items with Dark Matter", worn.Count);
                return [new Take([], belowPercent), new Done()];
            }

            logger.LogInformation("Repairing {Count} worn items at the nearest mender", worn.Count);
            return
            [
                new Travel.Task(0, null, null, AnyOf: _menders.Value),
                new Take(_menders.Value, belowPercent),
                new Done(),
            ];
        }
    }

    internal sealed record Take(uint[] Menders, int BelowPercent) : ITask
    {
        public override string ToString() => Menders.Length == 0 ? "SelfRepair" : "Repair(nearest mender)";
    }

    internal sealed class TakeExecutor(GameFunctions gameFunctions, ICondition condition, IObjectTable objectTable,
        IDataManager dataManager, ILogger<TakeExecutor> logger)
        : TaskExecutor<Take>, IStoppable
    {
        private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(60);
        private DateTime _giveUpAt;
        private DateTime _nextTry;

        protected override bool Start()
        {
            Active = true;
            _giveUpAt = DateTime.Now + GiveUpAfter;
            _nextTry = DateTime.MinValue;
            return true;
        }

        public override unsafe ETaskResult Update()
        {
            if (WornItems(Task.BelowPercent).Count == 0)
            {
                logger.LogInformation("Gear repaired");
                Finish();
                return ETaskResult.TaskComplete;
            }

            if (DateTime.Now > _giveUpAt)
            {
                Finish();
                throw new TaskException(_LE("the gear wasn't repaired within {0} seconds", GiveUpAfter.TotalSeconds));
            }

            if (DateTime.Now < _nextTry)
                return ETaskResult.StillRunning;
            _nextTry = DateTime.Now.AddSeconds(1);

            AtkUnitBase* question = YesNoWindow.From(AgentId.Repair);
            if (question != null)
            {
                new AddonMaster.SelectYesno((nint)question).Yes();
                return ETaskResult.StillRunning;
            }

            if (GenericHelpers.TryGetAddonMaster<AddonMaster.Repair>(out var repair) && repair.IsAddonReady)
            {
                repair.RepairAll();
                return ETaskResult.StillRunning;
            }

            if (condition[ConditionFlag.Mounted])
            {
                gameFunctions.Unmount();
                return ETaskResult.StillRunning;
            }

            if (Task.Menders.Length == 0)
            {
                ActionManager.Instance()->UseAction(ActionType.GeneralAction, RepairAction);
                _nextTry = DateTime.Now.AddSeconds(2);
                return ETaskResult.StillRunning;
            }

            if (GenericHelpers.TryGetAddonMaster<AddonMaster.SelectIconString>(out var iconMenu) && iconMenu.IsAddonReady)
            {
                string option = dataManager.GetExcelSheet<CustomTalk>().GetRow(RepairTalk).MainOption.ExtractText();
                int entry = RepairEntry(iconMenu.Entries.Select(x => x.Text), option);
                if (entry >= 0)
                    iconMenu.Entries[entry].Select();
                return ETaskResult.StillRunning;
            }

            if (objectTable[0] is { } player && objectTable.Where(x => Task.Menders.Contains(GameFunctions.GetBaseId(x)))
                    .MinBy(x => Vector3.Distance(x.Position, player.Position)) is { } mender)
                NpcVisit.Talk(GameFunctions.GetBaseId(mender), gameFunctions, condition, ref _nextTry);
            return ETaskResult.StillRunning;
        }

        public void StopNow() => Finish();

        private static unsafe void Finish()
        {
            Active = false;
            if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("Repair", out var repair) && repair->IsVisible)
                repair->Close(true);
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed record Done : IOptionalGroupEnd
    {
        public bool RetryStep => true;

        public void OnFailed(Exception exception)
        {
            Active = false;
            Retry.Failed();
            Svc.Chat.Print(_LF("Couldn't repair your gear: {0}. Carrying on; trying again later.",
                exception.Message.TrimEnd('.')), CommandHandler.MessageTag, CommandHandler.TagColor);
        }

        public override string ToString() => "RepairDone";
    }

    internal sealed class DoneExecutor : TaskExecutor<Done>
    {
        protected override bool Start() => true;
        public override ETaskResult Update() => ETaskResult.RetryStep;
        public override bool ShouldInterruptOnDamage() => false;
    }
}
