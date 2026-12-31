using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Callback = ECommons.Automation.Callback;

namespace Questionable.Controller.Steps.Shared;

internal sealed unsafe class MeldWindow(Meld.Wish wish, ExcelSheet<Materia> materia, GameFunctions gameFunctions, ICondition condition) : IMeldWindow
{
    private const uint MeldingAction = 12;
    private const uint AdvancedMeldingAction = 13;
    private const uint MeldingUnlock = 11;
    private const uint AdvancedMeldingUnlock = 12;

    private static readonly InventoryType[] Containers =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead, InventoryType.ArmoryBody,
        InventoryType.ArmoryHands, InventoryType.ArmoryLegs, InventoryType.ArmoryFeets, InventoryType.ArmoryEar,
        InventoryType.ArmoryNeck, InventoryType.ArmoryWrist, InventoryType.ArmoryRings, InventoryType.EquippedItems,
    ];

    private int _tries;

    internal static bool IsUnlocked => UIState.Instance()->IsUnlockLinkUnlocked(MeldingUnlock);

    public bool IsBusy => gameFunctions.IsOccupied() || condition[ConditionFlag.InCombat] || condition[ConditionFlag.Mounted] || condition[ConditionFlag.Casting];
    public bool IsOpen => Window() != null;
    public bool IsLoaded => IsOpen && Agent->UpdateState == 0 && Agent->Data != null;
    public bool OnRightTab => Agent->Category == Tab;
    public bool GearPicked => IsLoaded && IsGear(Row(Agent->Data->ItemArraySorted, Agent->SelectedItemIndex, Agent->ItemCount));

    public bool MateriaPicked => IsLoaded && IsWanted(Row(Agent->Data->MateriaArraySorted, Agent->SelectedMateriaIndex, Agent->MateriaCount));

    public bool ConfirmOpen => Dialog() != null;
    public int SuccessRate => Dialog()?.SuccessRate ?? 0;

    // Until then the game refuses the meld.
    public bool IsMelding => condition[ConditionFlag.MeldingMateria];
    public int Left => LeftOn(Gear()).Count;

    private InventoryItem* Gear() => Find(wish, materia);
    private IReadOnlyList<uint> LeftOn(InventoryItem* gear) => wish.Left(MateriaIn(gear, materia));

    public void Open() => ActionManager.Instance()->UseAction(ActionType.GeneralAction,
        UIState.Instance()->IsUnlockLinkUnlocked(AdvancedMeldingUnlock) ? AdvancedMeldingAction : MeldingAction);

    public void Close()
    {
        if (IsOpen)
            Callback.Fire(Window(), true, -1);
    }

    public void PickTab() => Callback.Fire(Window(), true, 0, (int)Tab);

    public void PickGear()
    {
        for (int row = 0; row < Agent->ItemCount; row++)
        {
            if (!IsGear(Row(Agent->Data->ItemArraySorted, row, Agent->ItemCount)))
                continue;
            Callback.Fire(Window(), true, 1, row, 1, 0);
            return;
        }
    }

    // The window may list materia it then won't put in this item, so each try takes the next one.
    public void PickMateria()
    {
        List<int> rows = [];
        for (int row = 0; row < Agent->MateriaCount; row++)
        {
            if (IsWanted(Row(Agent->Data->MateriaArraySorted, row, Agent->MateriaCount)))
                rows.Add(row);
        }

        if (rows.Count > 0)
            Callback.Fire(Window(), true, 2, rows[_tries++ % rows.Count], 1, 0);
    }

    public void Confirm() => Dialog()?.Meld();

    // With two of the same item, the one that needs the least is melded and counted.
    internal static InventoryItem* Find(Meld.Wish wish, ExcelSheet<Materia> materia)
    {
        InventoryManager* inventory = InventoryManager.Instance();
        InventoryItem* best = null;
        int fewest = int.MaxValue;
        foreach (InventoryType type in Containers)
        {
            InventoryContainer* container = inventory == null ? null : inventory->GetInventoryContainer(type);
            for (int i = 0; container != null && i < container->Size; i++)
            {
                InventoryItem* item = container->GetInventorySlot(i);
                if (item == null || item->ItemId != wish.ItemId || wish.HighQuality && !item->IsHighQuality())
                    continue;

                int left = wish.Left(MateriaIn(item, materia)).Count;
                if (left >= fewest)
                    continue;
                best = item;
                fewest = left;
            }
        }

        return best;
    }

    internal static List<uint> MateriaIn(InventoryItem* item, ExcelSheet<Materia> materia)
    {
        List<uint> found = [];
        for (int slot = 0; item != null && slot < 5; slot++)
        {
            if (item->Materia[slot] != 0 && materia.GetRowOrDefault(item->Materia[slot]) is { } row)
                found.Add(row.Item[item->MateriaGrades[slot]].RowId);
        }

        return found;
    }

    private AgentMateriaAttach.FilterCategory Tab
    {
        get
        {
            InventoryItem* gear = Gear();
            return gear == null ? AgentMateriaAttach.FilterCategory.Inventory : TabOf(gear->Container);
        }
    }

    internal static AgentMateriaAttach.FilterCategory TabOf(InventoryType container) => container switch
    {
        InventoryType.EquippedItems => AgentMateriaAttach.FilterCategory.Equipped,
        InventoryType.ArmoryMainHand or InventoryType.ArmoryOffHand => AgentMateriaAttach.FilterCategory.ArmouryWeapon,
        InventoryType.ArmoryHead or InventoryType.ArmoryBody or InventoryType.ArmoryHands => AgentMateriaAttach.FilterCategory.ArmouryHeadBodyHands,
        InventoryType.ArmoryLegs or InventoryType.ArmoryFeets => AgentMateriaAttach.FilterCategory.ArmouryLegsFeet,
        InventoryType.ArmoryNeck or InventoryType.ArmoryEar => AgentMateriaAttach.FilterCategory.ArmouryNeckEars,
        InventoryType.ArmoryWrist or InventoryType.ArmoryRings => AgentMateriaAttach.FilterCategory.ArmouryWristRing,
        _ => AgentMateriaAttach.FilterCategory.Inventory,
    };

    private bool IsGear(InventoryItem* item)
    {
        InventoryItem* gear = Gear();
        return item != null && gear != null && item->ItemId == gear->ItemId && item->Container == gear->Container && item->Slot == gear->Slot;
    }

    private bool IsWanted(InventoryItem* item) => item != null && LeftOn(Gear()).Contains(item->ItemId);

    private static AgentMateriaAttach* Agent => AgentMateriaAttach.Instance();

    private static InventoryItem* Row(AgentMateriaAttach.MateriaAttachEntry** rows, int row, int count) =>
        rows != null && row >= 0 && row < count && rows[row] != null ? rows[row]->Item : null;

    private static AddonMaster.MateriaAttachDialog? Dialog() =>
        GenericHelpers.TryGetAddonMaster<AddonMaster.MateriaAttachDialog>("MateriaAttachDialog", out var dialog) && dialog.IsAddonReady ? dialog : null;

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName("MateriaAttach", out AtkUnitBase* window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
