using Dalamud.Game.ClientState.Objects.SubKinds;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;
using Quest = Questionable.Domain.Quest;
namespace Questionable.Controller.Steps.Interactions;

internal static class EquipRecommended
{
    internal static IReadOnlyList<uint> QuestItems(Quest quest, int before = int.MaxValue) =>
    [
        .. quest.Root.QuestSequence.Where(x => x.Sequence < before).SelectMany(x => x.Steps)
            .Where(x => x.InteractionType == EInteractionType.EquipItem && x.ItemId != null)
            .Select(x => x.ItemId!.Value).Distinct(),
    ];

    internal static bool WearsAny(ReadOnlySpan<InventoryItem> equipped, IReadOnlyList<uint> items)
    {
        foreach (InventoryItem item in equipped)
            if (item.ItemId != 0 && items.Contains(item.ItemId))
                return true;
        return false;
    }

    // Equipping a job's weapon leaves another job's set marked as current; putting that on switches the job back (22).
    internal static bool PutsSetOn(bool wanted, uint setJob, uint currentJob) => wanted && setJob == currentJob;

    internal enum WeaponAction { Done, Wait, Swap, GiveUp }

    internal static WeaponAction NextWeaponAction(uint held, IReadOnlyList<uint> takeOff, uint recommended, int checks)
    {
        if (!takeOff.Contains(held))
            return WeaponAction.Done;
        if (checks == 0)
            return WeaponAction.Wait;
        // A new job's first weapon stays on (2560).
        if (recommended == 0 || takeOff.Contains(recommended))
            return WeaponAction.Done;
        return checks <= 2 ? WeaponAction.Swap : WeaponAction.GiveUp;
    }

    internal static unsafe bool GearsetMatches(ref RaptureGearsetModule.GearsetEntry saved,
        ReadOnlySpan<InventoryItem> equipped, uint classJob)
    {
        if (saved.ClassJob != classJob || equipped.Length != saved.Items.Length)
            return false;

        for (int i = 0; i < saved.Items.Length; ++i)
        {
            ref readonly InventoryItem item = ref equipped[i];
            ref RaptureGearsetModule.GearsetItem recorded = ref saved.Items[i];
            if (item.IsSymbolic)
                return false;
            uint itemId = item.ItemId;
            if (itemId != 0 && (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0)
                itemId += 1_000_000;
            if (recorded.ItemId != itemId)
                return false;
            if (itemId == 0)
                continue;
            if (recorded.GlamourId != item.GlamourId ||
                recorded.Stain0Id != item.Stains[0] || recorded.Stain1Id != item.Stains[1] ||
                !recorded.Materia.SequenceEqual(item.Materia) ||
                !recorded.MateriaGrades.SequenceEqual(item.MateriaGrades))
                return false;
        }

        return true;
    }

    internal sealed class Factory : SimpleTaskFactory
    {
        public override ITask? CreateTask(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.EquipRecommended)
                return null;

            return new EquipTask(QuestItems(quest), PutSetOn: true, TakeOff: QuestItems(quest, sequence.Sequence));
        }
    }

    internal sealed class BeforeDutyOrInstance(IObjectTable objectTable, IDataManager dataManager, ICondition condition,
        IQuestGameState gameState) : ITaskFactory
    {
        // Putting it back on would undo a stage that takes it off or switches to the plain class (1097).
        internal static bool CanWearCrystal(IReadOnlyList<Job> questJobs, Job job, QuestSequence sequence, bool switches) =>
            !switches && questJobs.Contains(job) &&
            !sequence.Steps.Any(x => x.InteractionType is EInteractionType.UnequipItem or EInteractionType.SwitchClass);

        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            IReadOnlyList<uint> anima = objectTable[0] is IPlayerCharacter wearer
                ? AnimaWeapon.For(dataManager.GetExcelSheet<AnimaWeaponItem>(), quest.Id, AcceptedJob(quest.Id) ?? (Job)wearer.ClassJob.RowId)
                : [];
            if (anima.Count > 0 && AnimaWeapon.IsWorn(quest.Id, sequence.Sequence))
            {
                foreach (uint item in anima)
                    yield return new EquipItem.Task(item);
                yield break;
            }

            // The hand-in wants the weapon in the bags, not in hand.
            if (anima.Count > 0 && sequence.Sequence == 255)
            {
                yield return new EquipTask(anima, PutSetOn: true, TakeOff: anima);
                yield break;
            }

            if (sequence.Steps.Any(x => x.InteractionType is EInteractionType.EquipItem))
                yield break;
            if (objectTable[0] is IPlayerCharacter player &&
                ClassJobUtils.ClassToJobStone((Job)player.ClassJob.Value.RowId) is (Job targetJob, ushort jobStone))
            {
                bool hasJobStone = false;
                unsafe
                {
                    InventoryManager* inventoryManager = InventoryManager.Instance();
                    if (inventoryManager->GetItemCountInContainer(jobStone, InventoryType.ArmorySoulCrystal) != 0)
                        hasJobStone = true;
                }
                if (hasJobStone && !condition[ConditionFlag.InCombat] && !condition[ConditionFlag.BoundByDuty] &&
                    CanWearCrystal(quest.Info.ClassJobs, targetJob, sequence, SwitchClassJob.ReturnJob(quest, sequence, step) != null))
                {
                    yield return new EquipItem.Task(jobStone);
                    yield return new CreateGearset.Task();
                }
            }

            if (step.InteractionType is not (EInteractionType.Duty or EInteractionType.SinglePlayerDuty or EInteractionType.Combat))
                yield break;

            // PutSetOn would take off the unfinished relic the Hydra duty needs (1127).
            yield return new EquipTask([.. QuestItems(quest), .. anima]);
        }

        private Job? AcceptedJob(ElementId id) =>
            id is QuestId questId && gameState.GetQuestProgress(questId.Value) is { ClassJob: not Job.ADV and var job } ? job : null;
    }

    internal sealed record EquipTask(IReadOnlyList<uint>? QuestItems = null, bool PutSetOn = false,
        IReadOnlyList<uint>? TakeOff = null) : ITask
    {
        public override string ToString() => "EquipRecommended";
    }

    internal sealed unsafe class EquipExecutor(IChatGui chatGui, ICondition condition, Configuration config, StylistIpc stylist,
        ILogger<EquipExecutor> logger, TimeProvider? timeProvider = null)
        : TaskExecutor<EquipTask>
    {
        private bool _gearChecked;
        private bool _putSetOn;
        private int _weaponChecks;
        private DateTime _continueAt = DateTime.MinValue;
        private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
        private long? _stylistBusySince;
        // A missing Stylist must not overwrite the saved preference.
        private EGearsetUpdateSource _source;

        protected override bool Start()
        {
            _stylistBusySince = null;
            _gearChecked = false;
            _putSetOn = false;
            _weaponChecks = 0;
            _continueAt = DateTime.MinValue;
            if (condition[ConditionFlag.InCombat])
                return false;

            _source = config.General.GearsetUpdateSource;
            if (!StylistIpc.IsInstalled && _source is EGearsetUpdateSource.Stylist)
            {
                if (!stylist.WarnedMissing)
                {
                    chatGui.Print(_L("You've set Stylist to manage equipped gear, but it is not installed. Using Vanilla until it is."), CommandHandler.MessageTag, CommandHandler.TagColor);
                    stylist.WarnedMissing = true;
                }

                _source = EGearsetUpdateSource.Vanilla;
            }
            switch (_source)
            {
                case EGearsetUpdateSource.Vanilla:
                    RecommendEquipModule.Instance()->SetupForClassJob(PlayerState.Instance()->CurrentClassJobId);
                    break;
                case EGearsetUpdateSource.Stylist:
                    SaveCurrentGearset(Task.QuestItems ?? []);
                    break;
            }

            return true;
        }

        // A quest's own gear (an unfinished relic) saved into the set stays on, so it can't be handed in (1121).
        private void SaveCurrentGearset(IReadOnlyList<uint> questItems)
        {
            RaptureGearsetModule* gearsets = RaptureGearsetModule.Instance();
            InventoryManager* inventory = InventoryManager.Instance();
            PlayerState* player = PlayerState.Instance();
            if (gearsets == null || inventory == null || player == null)
                throw new TaskException(_LE("Current equipment is unavailable."));

            int index = gearsets->CurrentGearsetIndex;
            if (index < 0 || index >= gearsets->Entries.Length || !gearsets->IsValidGearset(index))
                return;

            InventoryContainer* equipped = inventory->GetInventoryContainer(InventoryType.EquippedItems);
            if (equipped == null || equipped->Items == null)
                throw new TaskException(_LE("Current equipment is unavailable."));

            ReadOnlySpan<InventoryItem> items = new(equipped->Items, equipped->Size);
            if (WearsAny(items, questItems))
            {
                _putSetOn = PutsSetOn(Task.PutSetOn, gearsets->Entries[index].ClassJob, player->CurrentClassJobId);
                logger.LogInformation("Wearing an item this quest put on; not saving it into the gear set, putting the set back on: {PutSetOn}", _putSetOn);
                return;
            }

            if (!GearsetMatches(ref gearsets->Entries[index], items, player->CurrentClassJobId))
                gearsets->UpdateGearset(index);
        }

        private ETaskResult FallBackToVanilla(string reason)
        {
            logger.LogWarning("Stylist {Reason}; equipping recommended gear with Vanilla instead", reason);
            _source = EGearsetUpdateSource.Vanilla;
            _gearChecked = false;
            RecommendEquipModule.Instance()->SetupForClassJob(PlayerState.Instance()->CurrentClassJobId);
            return ETaskResult.StillRunning;
        }

        public override ETaskResult Update()
        {
            if (_weaponChecks > 0)
                return FinishWeapon();

            switch (_source)
            {
                case EGearsetUpdateSource.Vanilla:
                    RecommendEquipModule* recommendedEquipModule = RecommendEquipModule.Instance();
                    if (recommendedEquipModule->IsUpdating)
                        return ETaskResult.StillRunning;

                    if (!_gearChecked)
                    {
                        if (!IsRecommendedGearEquipped())
                        {
                            chatGui.Print(_L("Equipping recommended gear."), CommandHandler.MessageTag, CommandHandler.TagColor);
                            recommendedEquipModule->EquipRecommendedGear();
                            _continueAt = DateTime.Now.AddSeconds(0.25);
                        }

                        _gearChecked = true;
                        return ETaskResult.StillRunning;
                    }

                    break;
                case EGearsetUpdateSource.Stylist:
                    return UpdateStylist(stylist.IsBusy, () => stylist.UpdateGearset(_putSetOn));
            }

            return DateTime.Now >= _continueAt ? FinishWeapon() : ETaskResult.StillRunning;
        }

        private ETaskResult FinishWeapon()
        {
            if (Task.TakeOff is not { Count: > 0 })
                return ETaskResult.TaskComplete;

            RecommendEquipModule* recommended = RecommendEquipModule.Instance();
            if (DateTime.Now < _continueAt || recommended->IsUpdating)
                return ETaskResult.StillRunning;

            InventoryManager* inventory = InventoryManager.Instance();
            InventoryItem* held = inventory->GetInventorySlot(InventoryType.EquippedItems, 0);
            InventoryItem* own = recommended->RecommendedItems[0].Value;
            uint ownId = own == null ? 0 : own->ItemId;
            switch (NextWeaponAction(held == null ? 0 : held->ItemId, Task.TakeOff, ownId, _weaponChecks))
            {
                case WeaponAction.Done:
                    return ETaskResult.TaskComplete;
                case WeaponAction.Wait:
                    recommended->SetupForClassJob(PlayerState.Instance()->CurrentClassJobId);
                    break;
                case WeaponAction.Swap:
                    int result = inventory->MoveItemSlot(own->Container, (ushort)own->Slot, InventoryType.EquippedItems, 0, a6: true);
                    logger.LogInformation("The quest's weapon is still equipped; swapping it for {ItemId}: {Result}", ownId, result);
                    break;
                case WeaponAction.GiveUp:
                    throw new NeedsPlayerException(_LE("The quest's weapon is still equipped, so it can't be handed in. Equip another weapon, then restart Questionable."));
            }

            ++_weaponChecks;
            // Moving again before the last swap has landed puts the quest's weapon back on.
            _continueAt = DateTime.Now.AddSeconds(1);
            return ETaskResult.StillRunning;
        }

        internal ETaskResult UpdateStylist(bool? isBusy, Func<bool> updateGearset)
        {
            if (isBusy is not { } busy)
                return FallBackToVanilla("became unavailable");
            if (busy)
            {
                _stylistBusySince ??= _clock.GetTimestamp();
                if (_clock.GetElapsedTime(_stylistBusySince.Value) < TimeSpan.FromSeconds(30))
                    return ETaskResult.StillRunning;

                logger.LogWarning("Stylist stayed busy for 30 seconds; skipping the gear update");
                chatGui.Print(_L("Stylist stayed busy for 30 seconds, so the gear update was skipped this time."),
                    CommandHandler.MessageTag, CommandHandler.TagColor);
                return FinishWeapon();
            }

            _stylistBusySince = null;
            if (!_gearChecked)
            {
                if (!updateGearset())
                    return FallBackToVanilla("rejected the gear update");
                _gearChecked = true;
                _continueAt = DateTime.Now.AddSeconds(0.25);
                return ETaskResult.StillRunning;
            }

            return DateTime.Now >= _continueAt ? FinishWeapon() : ETaskResult.StillRunning;
        }

        private bool IsRecommendedGearEquipped()
        {
            RecommendEquipModule* recommendedEquipModule = RecommendEquipModule.Instance();
            InventoryManager* inventoryManager = InventoryManager.Instance();
            InventoryContainer* equippedItems =
                inventoryManager->GetInventoryContainer(InventoryType.EquippedItems);
            foreach (Pointer<InventoryItem> recommendedItemPtr in recommendedEquipModule->RecommendedItems)
            {
                InventoryItem* recommendedItem = recommendedItemPtr.Value;
                if (recommendedItem == null || recommendedItem->ItemId == 0)
                    continue;

                bool isEquipped = false;
                for (int i = 0; i < equippedItems->Size; ++i)
                {
                    InventoryItem equippedItem = equippedItems->Items[i];
                    if (equippedItem.ItemId != 0 && equippedItem.ItemId == recommendedItem->ItemId)
                    {
                        isEquipped = true;
                        break;
                    }
                }

                if (!isEquipped)
                    return false;
            }

            return true;
        }

        public override bool ShouldInterruptOnDamage() => true;
    }
}
