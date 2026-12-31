using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Interactions;
using static Questionable.Controller.Steps.ITaskExecutor;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Shared;

internal static class Meld
{
    private static readonly QuestId ForgingTheSpirit = new(638);
    private static readonly QuestId WakingTheSpirit = new(639);

    // Materia by item id. AnyOf counts only when no materia is named.
    internal sealed record Wish(uint ItemId, bool HighQuality, IReadOnlyList<uint> Named, IReadOnlyList<uint> AnyOf)
    {
        internal IReadOnlyList<uint> Left(IReadOnlyList<uint> melded)
        {
            if (Named.Count == 0)
                return melded.Count > 0 ? [] : AnyOf;

            List<uint> left = [.. Named];
            foreach (uint materia in melded)
                left.Remove(materia);
            return left;
        }

        // Item 0 is any one of AnyOf.
        internal IReadOnlyList<(uint ItemId, int Amount)> Missing(bool hasGear, IReadOnlyList<uint> left, Func<uint, int> owned)
        {
            List<(uint, int)> missing = [];
            if (!hasGear)
                missing.Add((ItemId, 1));
            if (Named.Count > 0)
                missing.AddRange(left.GroupBy(x => x).Select(x => (x.Key, Amount: x.Count() - owned(x.Key))).Where(x => x.Amount > 0));
            else if (left.Count > 0 && !left.Any(x => owned(x) > 0))
                missing.Add((0, 1));
            return missing;
        }
    }

    internal static bool IsHandIn(QuestStep step, uint npcId) =>
        step.InteractionType is EInteractionType.Interact or EInteractionType.CompleteQuest && (npcId == 0 || step.DataId == npcId);

    internal static Wish WishFor(StageTargets.StageItem item, Lumina.Excel.ExcelSheet<Materia> materia, uint itemLevel) => new(item.ItemId, item.HighQuality,
        [.. item.Materia!.Select(x => materia.GetRow(x.Row).Item[x.Grade].RowId)],
        // Item level 17-20 gear only takes grade I (142).
        [.. materia.Select(x => x.Item[0]).Where(x => x.RowId != 0 && x.Value.LevelItem.RowId <= itemLevel).Select(x => x.RowId)]);

    internal sealed class Factory(StageTargets stageTargets, IDataManager dataManager) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (quest.Id is not QuestId { Value: var id })
                return [];

            var materia = dataManager.GetExcelSheet<Materia>();
            return
            [
                .. stageTargets.MeldsFor(id, sequence.Sequence)
                    .Where(x => IsHandIn(step, x.NpcId))
                    .Select(x => WishFor(x, materia, dataManager.GetExcelSheet<Item>().GetRow(x.ItemId).LevelItem.RowId))
                    .Where(x => !IsDone(x, materia))
                    .SelectMany(x => (ITask[])[new MountStep.UnmountTask(), new Task(quest, sequence.Sequence, x)]),
            ];
        }
    }

    private static unsafe bool IsDone(Wish wish, Lumina.Excel.ExcelSheet<Materia> materia)
    {
        InventoryItem* gear = MeldWindow.Find(wish, materia);
        return gear != null && wish.Left(MeldWindow.MateriaIn(gear, materia)).Count == 0;
    }

    internal static unsafe IReadOnlyList<(uint ItemId, int Amount)> MissingFor(Wish wish, Lumina.Excel.ExcelSheet<Materia> materia)
    {
        InventoryItem* gear = MeldWindow.Find(wish, materia);
        return wish.Missing(gear != null, wish.Left(MeldWindow.MateriaIn(gear, materia)), x => Inventory.Count(x));
    }

    internal sealed record Task(Quest Quest, byte Sequence, Wish Wish, bool Restocked = false) : ITask
    {
        public bool ShouldRedoOnInterrupt() => true;

        public override string ToString() => $"Meld({Wish.ItemId})";
    }

    internal sealed class Executor(
        QuestController questController,
        QuestFunctions questFunctions,
        QuestRegistry questRegistry,
        QuestPriorityManager priorityManager,
        ClassJobUtils classJobUtils,
        GameFunctions gameFunctions,
        MogVaultIpc mogVault,
        AutoRetainerIpc autoRetainer,
        Configuration configuration,
        IDataManager dataManager,
        ICondition condition,
        IChatGui chatGui,
        ILogger<Executor> logger) : TaskExecutor<Task>, IExtraTaskCreator, IStoppable
    {
        private MeldWindow? _window;
        private MeldRun? _run;
        private List<ITask>? _first;

        protected override bool Start()
        {
            (_window, _run, _first) = (null, null, null);
            if (IsDone(Task.Wish, dataManager.GetExcelSheet<Materia>()))
                return false;

            Item gear = dataManager.GetExcelSheet<Item>().GetRow(Task.Wish.ItemId);
            if (!MeldWindow.IsUnlocked)
                UnlockFirst();
            else if (BestCrafter() < gear.LevelEquip)
                SetAside(_LE("Melding {0} needs a crafter at level {1}", gear.Name.ExtractText(), gear.LevelEquip), () => BestCrafter() >= gear.LevelEquip);
            else if (Missing() is { Count: > 0 } missing)
            {
                _first = FromRetainers(missing);
                if (_first == null)
                    SetAside(_LE("You still need {0}", string.Join(", ", missing.Select(Name))), () => Missing().Count == 0);
            }
            else
            {
                _window = new(Task.Wish, dataManager.GetExcelSheet<Materia>(), gameFunctions, condition);
                _run = new(_window, TimeProvider.System);
            }

            return true;
        }

        public override ETaskResult Update()
        {
            if (_first != null)
                return ETaskResult.CreateNewTasks;

            MeldRun.EResult result = _run?.Update() ?? MeldRun.EResult.Running;
            if (result == MeldRun.EResult.Running)
                return ETaskResult.StillRunning;

            logger.LogInformation("Melding {ItemId}: {Result}", Task.Wish.ItemId, result);
            string gear = dataManager.ItemName(Task.Wish.ItemId);
            return result switch
            {
                MeldRun.EResult.Done => ETaskResult.TaskComplete,
                MeldRun.EResult.NotCertain => throw new NeedsPlayerException(_LE("Melding {0} could fail, so Questionable leaves it to you. Meld it, then restart Questionable.", gear)),
                MeldRun.EResult.NotOpened => throw new NeedsPlayerException(_LE("The melding window for {0} didn't open. Meld it yourself, then restart Questionable.", gear)),
                _ => throw new NeedsPlayerException(_LE("Couldn't meld {0}. Meld it yourself, then restart Questionable.", gear)),
            };
        }

        public IEnumerable<ITask> CreateExtraTasks() => [.. _first!, new MountStep.UnmountTask(), Task with { Restocked = true }];

        public void StopNow()
        {
            if (_run != null)
                _window?.Close();
        }

        public override bool ShouldInterruptOnDamage() => true;

        private IReadOnlyList<(uint ItemId, int Amount)> Missing() => MissingFor(Task.Wish, dataManager.GetExcelSheet<Materia>());

        private List<ITask>? FromRetainers(IReadOnlyList<(uint ItemId, int Amount)> missing)
        {
            // AutoRetainer only opens the bell on the home world.
            if (Task.Restocked || !SummoningBell.CanRestock || !ECommons.GameHelpers.Player.IsInHomeWorld || !autoRetainer.CanWithdraw)
                return null;

            (uint ItemId, int Amount)[] items =
                [.. missing.Select(x => x.ItemId != 0 ? x : (Task.Wish.AnyOf.FirstOrDefault(y => mogVault.InRetainers(y) > 0), 1))];
            if (items.Any(x => x.ItemId == 0 || mogVault.InRetainers(x.ItemId) < x.Amount))
                return null;

            chatGui.Print(_LF("Getting materials for {0} first.", dataManager.ItemName(Task.Wish.ItemId)), CommandHandler.MessageTag, CommandHandler.TagColor);
            return
            [
                SummoningBell.GoTo(configuration.General.RetainerBell, out uint[] bellIds),
                new SummoningBell.Restock(bellIds, items),
                new SummoningBell.RestockDone(),
            ];
        }

        private void UnlockFirst()
        {
            QuestId next = questFunctions.IsQuestComplete(ForgingTheSpirit) ? WakingTheSpirit : ForgingTheSpirit;
            if (!questRegistry.TryGetQuest(next, out Quest? quest))
                throw new NeedsPlayerException(_LE("Melding isn't unlocked yet. Unlock it, then restart Questionable."));

            LocalText reason = _LE("Melding isn't unlocked yet. '{0}' unlocks it and needs a crafter at level {1}", dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRow(0x10000u + WakingTheSpirit.Value).Name.ExtractText(), quest.Info.Level);
            Job? crafter = classJobUtils.GetJobGearSets(combatOnly: false).Where(x => x.ClassJob.IsCrafter() && x.Level >= quest.Info.Level)
                .Select(x => (Job?)x.ClassJob).FirstOrDefault();
            bool accepted = questFunctions.IsQuestAccepted(next);
            if (questController.AutomationType != QuestController.EAutomationType.Automatic || crafter == null ||
                !accepted && !questFunctions.IsReadyToAcceptQuest(next, ignoreLevel: true))
            {
                SetAside(reason, () => MeldWindow.IsUnlocked);
                return;
            }

            // The NPC only offers it to a crafter at its level.
            if (!accepted && !questFunctions.IsReadyToAcceptQuest(next))
            {
                _first = [new SwitchClassJob.Task(crafter.Value)];
                return;
            }

            logger.LogInformation("Doing {Next} before {QuestId} to unlock melding", next, Task.Quest.Id);
            chatGui.Print(_LF("Unlocking melding first, then back to '{0}'.", Task.Quest.Info.Name), CommandHandler.MessageTag, CommandHandler.TagColor);
            SetAsideQuests.Add(Task.Quest.Id, Task.Sequence, reason.Shown, () => questFunctions.IsQuestComplete(next));
            // Runs it even when the journal tracks another quest, and the switch ends this task.
            priorityManager.Insert(0, next);
        }

        private void SetAside(LocalText reason, Func<bool> canContinue)
        {
            // A run for just this quest would end as finished.
            if (questController.AutomationType != QuestController.EAutomationType.Automatic)
                throw new NeedsPlayerException(reason);

            logger.LogInformation("Setting {QuestId} aside: {Reason}", Task.Quest.Id, reason.English);
            SetAsideQuests.Add(Task.Quest.Id, Task.Sequence, reason.Shown, canContinue);
            chatGui.Print(_LF("Setting '{0}' aside: {1}. Questionable carries on with other quests and comes back once that's sorted.", Task.Quest.Info.Name, reason.Shown),
                CommandHandler.MessageTag, CommandHandler.TagColor);
        }

        private static int BestCrafter() => Enumerable.Range((int)Job.CRP, 8).Max(x => ((Job)x).Level());

        private string Name((uint ItemId, int Amount) item) => item.ItemId == 0
            ? _L("1 grade I materia of any kind")
            : string.Create(CultureInfo.InvariantCulture, $"{item.Amount} {dataManager.ItemName(item.ItemId)}");
    }
}
