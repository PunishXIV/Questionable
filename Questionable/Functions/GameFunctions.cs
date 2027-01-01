using System.Collections.ObjectModel;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Common.Configuration;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Action = Lumina.Excel.Sheets.Action;
using BattleChara = FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara;
using ContentFinderCondition = Lumina.Excel.Sheets.ContentFinderCondition;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace Questionable.Functions;

[RegisterSingleton]
internal sealed unsafe partial class GameFunctions
(
    IDataManager dataManager,
    IObjectTable objectTable,
    ITargetManager targetManager,
    ICondition condition,
    IClientState clientState,
    GameGuiAdapter gameGui,
    ILogger<GameFunctions> logger,
    HighlightObject highlightObject)
{
    internal readonly ReadOnlyDictionary<uint, uint> CfcToContentId = Svc.Data.GetExcelSheet<ContentFinderCondition>()
        .Where(x => x.RowId > 0 && x.Content.RowId > 0)
        .ToDictionary(x => x.RowId, x => x.Content.RowId)
        .AsReadOnly();

    private static readonly ReadOnlyDictionary<uint, uint> _aetherCurrentSetIds = Svc.Data.GetExcelSheet<TerritoryType>()
        .Where(x => x.RowId > 0 && x.AetherCurrentCompFlgSet.RowId > 0)
        .ToDictionary(x => x.RowId, x => x.AetherCurrentCompFlgSet.RowId)
        .AsReadOnly();

    public static bool IsFlyingUnlocked(uint territoryId)
    {
        if (Configuration.Instance().Advanced.NeverFly)
            return false;

        // The game lets FlyingCondition 3 fly without aether currents (quest 3304's Amaro, mount 198).
        if (GetMountId() is { } mount && Svc.Data.GetExcelSheet<Mount>().GetRowOrDefault(mount)?.FlyingCondition.RowId == 3)
            return true;

        PlayerState* playerState = PlayerState.Instance();
        return playerState != null &&
               _aetherCurrentSetIds.TryGetValue(territoryId, out uint aetherCurrentCompFlgSet) &&
               playerState->IsAetherCurrentZoneComplete(aetherCurrentCompFlgSet);
    }

    public bool CanFly(ushort? mountId) =>
        mountId is { } id && dataManager.GetExcelSheet<Mount>().GetRowOrDefault(id) is { } mount && CanFly(mount);

    // IsFlying is also set on the Sylph goobbue, which can't fly (1271).
    internal static bool CanFly(Mount mount) => mount.FlyingCondition.RowId > 0;

    public bool IsQuestMount(ushort? mountId) =>
        mountId is { } id && dataManager.GetExcelSheet<Mount>().GetRowOrDefault(id)?.Order < 0;

    public static ushort? GetMountId()
    {
        BattleChara* battleChara = (BattleChara*)(Svc.Objects[0]?.Address ?? 0);
        if (battleChara != null && battleChara->Mount.MountId != 0)
            return battleChara->Mount.MountId;

        return null;
    }

    public bool IsFlyingUnlockedHere() => IsFlyingUnlocked(clientState.TerritoryType);

    public bool IsAetherCurrentUnlocked(uint aetherCurrentId)
    {
        PlayerState* playerState = PlayerState.Instance();
        return playerState != null &&
               playerState->IsAetherCurrentUnlocked(aetherCurrentId);
    }

    // Several objects can share a data id; the step means the nearest one.
    public IGameObject? FindObjectByDataId(uint dataId, ObjectKind? kind = null)
    {
        Vector3? here = objectTable[0]?.Position;
        IGameObject? nearest = null;
        float nearestDistance = float.MaxValue;
        foreach (IGameObject gameObject in objectTable)
        {
            if (gameObject.ObjectKind is ObjectKind.Pc or ObjectKind.Companion or ObjectKind.Mount
                or ObjectKind.Retainer)
                continue;

            // Several gathering-point objects share a data id; at most one is visible.
            if (gameObject is { ObjectKind: ObjectKind.GatheringPoint, IsTargetable: false })
                continue;

            if (GetBaseId(gameObject) != dataId || (kind != null && kind.Value != gameObject.ObjectKind))
                continue;

            float distance = here is { } position ? Vector3.DistanceSquared(position, gameObject.Position) : 0;
            if (distance < nearestDistance)
            {
                nearest = gameObject;
                nearestDistance = distance;
            }
        }

        if (nearest != null)
        {
            highlightObject.AddHighlight(dataId);
            return nearest;
        }

        logger.LogDebug("Could not find GameObject with dataId {DataId}", dataId);
        return null;
    }

    public bool InteractWith(uint dataId, ObjectKind? kind = null)
    {
        IGameObject? gameObject = FindObjectByDataId(dataId, kind);
        if (gameObject != null)
            return InteractWith(gameObject);

        return false;
    }

    public bool InteractWith(IGameObject gameObject)
    {
        targetManager.Target = null;
        targetManager.Target = gameObject;

        if (gameObject.ObjectKind == ObjectKind.GatheringPoint)
        {
            TargetSystem.Instance()->OpenObjectInteraction((GameObject*)gameObject.Address);
            logger.LogInformation("Interact result: (none) for GatheringPoint");
            return true;
        }

        long result = (long)TargetSystem.Instance()->InteractWithObject((GameObject*)gameObject.Address, checkLineOfSight: false);

        logger.LogDebug("Interact result: {Result}", result);
        return result != 7 && result > 0;
    }

    // The game aims a skill with range 0 at the player and never checks the target (3698).
    public bool IsOutOfSkillRange(IGameObject target, EAction action) =>
        ((uint)action & 0x10000) == 0 && ActionManager.GetActionRange((uint)action) != 0 && objectTable[0] is { } player &&
        ActionManager.GetActionInRangeOrLoS(ActionManager.Instance()->GetAdjustedActionId((uint)action),
            (GameObject*)player.Address, (GameObject*)target.Address) is 562 or 566; // not in line of sight, not in range

    // With its auto-face option off, the game refuses a target behind the player as "not in range" (2270).
    private static void Face(IGameObject target)
    {
        ConfigEntry* autoFace = Framework.Instance()->SystemConfig.GetConfigOption((uint)ConfigOption.AutoFaceTargetOnAction);
        uint before = autoFace->Value.UInt;
        Vector3 position = target.Position;
        autoFace->Value.UInt = 1;
        ActionManager.Instance()->AutoFaceTargetPosition(&position, target.GameObjectId);
        autoFace->Value.UInt = before;
    }

    public static void SetAutoAttack(IGameObject target, bool on)
    {
        if (on)
            Face(target);
        if (UIState.Instance()->WeaponState.AutoAttackState.IsAutoAttacking != on)
            ActionManager.Instance()->UseAction(ActionType.GeneralAction, 1);
    }

    public bool UseItem(uint itemId)
    {
        long result = AgentInventoryContext.Instance()->UseItem(itemId);
        logger.LogInformation("UseItem result: {Result}", result);

        return result is 0 or 1;
    }

    public bool UseItem(uint dataId, uint itemId)
    {
        IGameObject? gameObject = FindObjectByDataId(dataId);
        if (gameObject != null)
        {
            targetManager.Target = gameObject;
            Face(gameObject);
            long result = AgentInventoryContext.Instance()->UseItem(itemId);

            logger.LogInformation("UseItem result on {DataId}: {Result}", dataId, result);
            return result is 0 or 1;
        }

        return false;
    }

    public bool UseItemOnGround(uint dataId, uint itemId)
    {
        IGameObject? gameObject = FindObjectByDataId(dataId);
        if (gameObject != null)
        {
            Vector3 position = gameObject.Position;
            return ActionManager.Instance()->UseActionLocation(ActionType.EventItem, itemId, location: &position);
        }

        return false;
    }

    public bool UseItemOnPosition(Vector3 position, uint itemId) => ActionManager.Instance()->UseActionLocation(ActionType.EventItem, itemId, location: &position);

    public bool UseAction(EAction action) => UseAction(action, out _);

    // The game can swap a combo skill for the combo's first step (Souleater to Hard Slash, 2918).
    internal static uint PickActionId(uint own, uint adjusted, Func<uint, bool> usable) =>
        adjusted != own && usable(own) ? own : adjusted;

    // Wrath Combo swaps the skill again inside UseAction, except for queued presses (554).
    internal static ActionManager.UseActionMode PickMode(uint actionId, uint adjusted) =>
        actionId != adjusted ? ActionManager.UseActionMode.Queue : ActionManager.UseActionMode.None;

    public bool UseAction(EAction action, out InterruptHandler.ActionRequest? request)
    {
        request = null;
        uint actionId = (uint)action & 0xFFFF;
        ActionType actionType = ((uint)action & 0x10000) == 0x10000 ? ActionType.GeneralAction : ActionType.Action;
        uint adjustedId = actionId;
        if (actionType == ActionType.Action)
        {
            adjustedId = ActionManager.Instance()->GetAdjustedActionId(actionId);
            actionId = PickActionId(actionId, adjustedId,
                id => ActionManager.Instance()->GetActionStatus(ActionType.Action, id) == 0);
        }

        if (ActionManager.Instance()->GetActionStatus(actionType, actionId) == 0)
        {
            ushort previousSequence = ActionManager.Instance()->LastUsedActionSequence;
            request = CreateActionRequest(actionType, actionId, null);
            bool result = ActionManager.Instance()->UseAction(actionType, actionId, mode: PickMode(actionId, adjustedId));
            if (result && ActionManager.Instance()->LastUsedActionSequence != previousSequence)
                request = request with { SourceSequence = ActionManager.Instance()->LastUsedActionSequence };
            logger.LogInformation("UseAction {Action} (adjusted: {AdjustedActionId}) result: {Result}", action,
                actionId, result);
            return result;
        }

        return false;
    }

    public bool UseAction(IGameObject gameObject, EAction action, bool checkCanUse = true) =>
        UseAction(gameObject, action, out _, checkCanUse);

    public bool UseAction(IGameObject gameObject, EAction action, out InterruptHandler.ActionRequest? request, bool checkCanUse = true)
    {
        request = null;
        RefusalStatus = 0;
        uint actionId = (uint)action & 0xFFFF;
        ActionType actionType = ((uint)action & 0x10000) == 0x10000 ? ActionType.GeneralAction : ActionType.Action;
        if (actionType == ActionType.GeneralAction)
        {
            logger.LogWarning("Can not use general action {Action} on target {Target}", action, gameObject);
            return false;
        }

        uint adjustedId = ActionManager.Instance()->GetAdjustedActionId(actionId);
        actionId = PickActionId(actionId, adjustedId,
            id => ActionManager.CanUseActionOnTarget(id, (GameObject*)gameObject.Address));
        if (checkCanUse && !ActionManager.CanUseActionOnTarget(actionId, (GameObject*)gameObject.Address))
        {
            logger.LogWarning("Can not use action {Action} (adjusted: {AdjustedActionId}) on target {Target}", action,
                actionId, gameObject);
            return false;
        }

        Action actionRow = dataManager.GetExcelSheet<Action>().GetRow(actionId);
        targetManager.Target = gameObject;
        uint status = ActionManager.Instance()->GetActionStatus(actionType, actionId, gameObject.GameObjectId);
        if (status == 0)
        {
            ushort previousSequence = ActionManager.Instance()->LastUsedActionSequence;
            request = CreateActionRequest(actionType, actionId, gameObject.EntityId);
            bool result;
            if (actionRow.TargetArea)
            {
                Vector3 position = gameObject.Position;
                result = ActionManager.Instance()->UseActionLocation(actionType, actionId,
                    location: &position);
                logger.LogInformation(
                    "UseAction {Action} (adjusted: {AdjustedActionId}) on target area {Target} result: {Result}",
                    action, actionId, gameObject, result);
            }
            else
            {
                Face(gameObject);
                result = ActionManager.Instance()->UseAction(actionType, actionId, gameObject.GameObjectId,
                    mode: PickMode(actionId, adjustedId));
                logger.LogInformation(
                    "UseAction {Action} (adjusted: {AdjustedActionId}) on target {Target} result: {Result}", action,
                    actionId, gameObject, result);
                if (!result && ActionManager.Instance()->ActionQueued)
                    logger.LogInformation("The game already had action {Queued} queued on {QueuedTarget}",
                        ActionManager.Instance()->QueuedActionId, ActionManager.Instance()->QueuedTargetId);
            }

            if (result && ActionManager.Instance()->LastUsedActionSequence != previousSequence)
                request = request with { SourceSequence = ActionManager.Instance()->LastUsedActionSequence };
            return result;
        }

        if ((actionId, gameObject.GameObjectId, status) != _lastRefusal)
            logger.LogDebug("The game refused action {Action} on {Target} (log message {Status})", actionId, gameObject, status);
        _lastRefusal = (actionId, gameObject.GameObjectId, status);
        RefusalStatus = status;
        return false;
    }

    private (uint, ulong, uint) _lastRefusal;

    internal uint RefusalStatus { get; private set; }

    private static InterruptHandler.ActionRequest CreateActionRequest(ActionType type, uint actionId, uint? targetId)
    {
        // Duty actions send the underlying spell's ID.
        if (type == ActionType.GeneralAction && ActionManager.GetSpellIdForAction(type, actionId) is > 0 and var spellId)
            return new((byte)ActionType.Action, spellId, targetId);
        return new((byte)type, actionId, targetId);
    }

    public bool IsObjectAtPosition(uint dataId, Vector3 position, float distance)
    {
        IGameObject? gameObject = FindObjectByDataId(dataId);
        return gameObject != null && (gameObject.Position - position).Length() < distance;
    }

    internal bool IsMountOrSprintBlocked()
    {
        return condition[ConditionFlag.CarryingObject] || // comes before its status, QST would pick another daily in between (1275)
               HasStatus(565) || // Transfiguration
               HasStatus(EStatus.Transfiguration) ||
               HasStatus(416) || // Transparent
               HasStatus(404) || // Transporting
               HasStatus(4376) || // Transporting
               HasStatus(2729) || // Incorporeal
               HasStatus(2730); // Endwalker
    }

    public bool HasStatus(EStatus statusId)
    {
        return HasStatus((uint)statusId);
    }

    public bool HasStatus(uint statusId)
    {
        IGameObject? localPlayer = objectTable[0];
        if (localPlayer == null)
            return false;

        BattleChara* battleChara = (BattleChara*)localPlayer.Address;
        StatusManager* statusManager = battleChara->GetStatusManager();
        return statusManager->HasStatus(statusId);
    }

    public static bool RemoveStatus(EStatus statusId) => StatusManager.ExecuteStatusOff((uint)statusId);

    public bool Jump() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, 2);

    public bool Unmount()
    {
        if (!condition[ConditionFlag.Mounted])
            return true;

        if (ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, 23) == 0)
        {
            if (ActionManager.Instance()->UseAction(ActionType.GeneralAction, 23))
            {
                return true;
            }

            return false;
        }

        logger.LogWarning("Can't unmount right now?");
        return false;
    }

    public void OpenDutyFinder(uint cfcId)
    {
        if (CfcToContentId.TryGetValue(cfcId, out uint contentId))
        {
            if (UIState.IsInstanceContentUnlocked(contentId))
                AgentContentsFinder.Instance()->OpenRegularDuty(cfcId);
            else
            {
                logger.LogError(
                    "Trying to access a locked duty (cf: {ContentFinderId}, content: {ContentId})",
                    cfcId, contentId);
            }
        }
        else
        {
            logger.LogError("Could not find content for content finder condition (cf: {ContentFinderId})",
                cfcId);
        }
    }

    public void OpenVariantDF()
    {
        AgentInterface* agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.VVDFinder);
        if (agent == null || agent->IsAgentActive())
            return;

        logger.LogInformation("Opening the variant dungeon finder");
        agent->Show();
    }

    public static bool GameStringEquals(string? a, string? b)
    {
        if (a == null)
            return b == null;

        if (b == null)
            return false;

        bool eq = GameStringComparison.Matches(a, b);
        return eq;
    }

    public bool IsOccupied()
    {
        if (!clientState.IsLoggedIn || objectTable[0] == null)
            return true;

        if (IsLoadingScreenVisible())
            return true;

        if (condition[ConditionFlag.Crafting])
        {
            if (!AgentRecipeNote.Instance()->IsAgentActive())
                return true;

            if (!condition[ConditionFlag.PreparingToCraft])
                return true;
        }

        return condition[ConditionFlag.Occupied] || condition[ConditionFlag.Occupied30] ||
               condition[ConditionFlag.Occupied33] || condition[ConditionFlag.Occupied38] ||
               condition[ConditionFlag.Occupied39] || condition[ConditionFlag.OccupiedInEvent] ||
               condition[ConditionFlag.OccupiedInQuestEvent] || condition[ConditionFlag.OccupiedInCutSceneEvent] ||
               condition[ConditionFlag.Casting] || condition[ConditionFlag.MountOrOrnamentTransition] ||
               condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51] ||
               condition[ConditionFlag.Jumping61] || condition[ConditionFlag.ExecutingGatheringAction] ||
               condition[ConditionFlag.Jumping] || condition[ConditionFlag.Mounting71];
    }

    public bool IsLoadingScreenVisible()
    {
        if (gameGui.TryGetAddonByName("FadeMiddle", out AtkUnitBase* fade) && AddonUtils.IsAddonReady(fade) &&
            fade->IsVisible)
        {
            return true;
        }

        if (gameGui.TryGetAddonByName("FadeBack", out fade) && AddonUtils.IsAddonReady(fade) && fade->IsVisible)
            return true;

        if (gameGui.TryGetAddonByName("NowLoading", out fade) && AddonUtils.IsAddonReady(fade) && fade->IsVisible)
            return true;

        return false;
    }

    public static int GetFreeInventorySlots()
    {
        InventoryManager* inventoryManager = InventoryManager.Instance();
        if (inventoryManager == null)
            return 0;

        int slots = 0;
        for (InventoryType inventoryType = InventoryType.Inventory1;
            inventoryType <= InventoryType.Inventory4;
            ++inventoryType)
        {
            InventoryContainer* inventoryContainer = inventoryManager->GetInventoryContainer(inventoryType);
            if (inventoryContainer == null)
                continue;

            for (int i = 0; i < inventoryContainer->Size; ++i)
            {
                InventoryItem* item = inventoryContainer->GetInventorySlot(i);
                if (item == null || item->ItemId == 0)
                    ++slots;
            }
        }

        return slots;
    }

    internal static unsafe bool HasIcon(IGameObject npc) => ((GameObject*)npc.Address)->NamePlateIconId != 0;

    public static uint GetBaseId(IGameObject? obj)
    {
        if (obj == null)
            return 0;

        return obj.BaseId;
    }

    public IReadOnlyList<uint>? GetUnlockLinks()
    {
        UIState* uiState = UIState.Instance();
        if (uiState == null)
        {
            logger.LogError("Could not query unlock links");
            return null;
        }

        List<uint> unlockedLinks = [];
        foreach ((int index, bool isUnlocked) in uiState->UnlockLinksBitArray)
        {
            if (isUnlocked)
                unlockedLinks.Add((uint)index);
        }

        logger.LogInformation("Unlocked unlock links: {UnlockedUnlockLinks}", string.Join(", ", unlockedLinks));
        return unlockedLinks;
    }

    private Lumina.Excel.Sheets.Quest? QuestRow(ElementId questId) => questId is QuestId id
        ? dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(id.Value + 65536u)
        : null;

    public string? MissingCostItems(ElementId questId) =>
        MissingItems(questId) is { Length: > 0 } missing
            ? _LF("'{0}' can't be turned in yet, you still need: {1}. Get them, then press Start.",
                QuestRow(questId)!.Value.Name.ExtractText(), missing)
            : null;

    public bool GivesItems(ElementId questId) => QuestRow(questId) is { } quest && GivesItems(quest);

    private static bool GivesItems(Lumina.Excel.Sheets.Quest quest) =>
        quest.Reward.Any(x => x.RowId > 0 && x.Is<Item>()) || quest.OptionalItemReward.Any(x => x.RowId > 0);

    public string MissingItems(ElementId questId)
    {
        if (QuestRow(questId) is not { } quest)
            return "";

        return string.Join(", ", QuestCraftingRequirements.GetCostItems(Symbols(quest))
            .Select(x => (x.ItemId, x.Count, Owned: Inventory.Count(x.ItemId)))
            .Where(x => x.Owned < x.Count)
            .Select(x => string.Create(CultureInfo.InvariantCulture,
                $"{dataManager.GetExcelSheet<Item>().GetRowOrDefault(x.ItemId)?.Name.ExtractText()} ({x.Owned}/{x.Count})")));
    }

    private static IEnumerable<(string Instruction, uint Value)> Symbols(Lumina.Excel.Sheets.Quest quest) =>
        quest.QuestParams.Select(x => (x.ScriptInstruction.ExtractText(), x.ScriptArg));

    private string LowGear(Lumina.Excel.Sheets.Quest quest)
    {
        if (InventoryManager.Instance() == null || !QuestCraftingRequirements.ChecksWornGear(Symbols(quest)))
            return "";

        return string.Join(", ", QuestCraftingRequirements.LowGearSlots(WornItemLevel)
            .Select(x => dataManager.GetExcelSheet<ItemUICategory>().GetRowOrDefault(x)?.Name.ExtractText()));
    }

    private uint WornItemLevel(int slot)
    {
        InventoryManager* inventory = InventoryManager.Instance();
        InventoryItem* item = inventory == null ? null : inventory->GetInventorySlot(InventoryType.EquippedItems, slot);
        return item == null ? 0 : dataManager.GetExcelSheet<Item>().GetRowOrDefault(item->ItemId)?.LevelItem.RowId ?? 0;
    }

    public bool WearsEnough(ElementId questId, uint itemId) =>
        questId is QuestId id &&
        dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(id.Value + 65536u) is { } quest &&
        QuestCraftingRequirements.ChecksWornGear(Symbols(quest)) &&
        dataManager.GetExcelSheet<Item>().GetRowOrDefault(itemId) is { } item &&
        QuestCraftingRequirements.IsSlotFine(item.ItemUICategory.RowId, WornItemLevel);

    // The game shows no event for a turn-in it won't take, so a retry only repeats it.
    public string? TurnInBlocker(ElementId questId)
    {
        if (questId is not QuestId id ||
            dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(id.Value + 65536u) is not { } quest)
            return null;

        string name = quest.Name.ExtractText();
        // 100 is a placeholder in 101 dailies, and crafting materials are gone by the turn-in.
        uint[] items = [.. QuestCraftingRequirements.GetRequiredItemIds(Symbols(quest))
            .Where(x => x is > 100 and < 1_000_000)];
        if (items.Length > 0 && items.All(x => Inventory.Count(x, collectables: true, equipped: true) == 0))
            return _LF("'{0}' can't be turned in: you have no {1}. Get it, then press Start.", name,
                string.Join(", ", items.Select(x => dataManager.GetExcelSheet<Item>().GetRowOrDefault(x)?.Name.ExtractText() ??
                                                    x.ToString(CultureInfo.InvariantCulture))));

        if (LowGear(quest) is { Length: > 0 } low)
            return _LF("'{0}' can't be turned in: it needs gear of item level {1} or higher here: {2}. Equip it, then press Start.",
                name, QuestCraftingRequirements.GearItemLevel, low);

        InventoryManager* inventory = InventoryManager.Instance();
        return GivesItems(quest) && inventory != null && inventory->GetEmptySlotsInBag() == 0
            ? _LF("'{0}' can't be turned in: your inventory is full, so there's no room for the reward. Make room, then press Start.", name)
            : null;
    }
}
