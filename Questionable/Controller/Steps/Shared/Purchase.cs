using FFXIVClientStructs.FFXIV.Client.Game;
using static Questionable.Controller.Steps.ITaskExecutor;
using LuminaItem = Lumina.Excel.Sheets.Item;

namespace Questionable.Controller.Steps.Shared;

internal static class Purchase
{
    internal const int CompanySeals = 1;
    internal const int Gil = 2;
    internal const int Tomestone = 7;

    public static int? GetCurrency(QuestStep step, ShopData shopData, TomestoneShopData tomestoneShopData)
    {
        if (step is not { InteractionType: EInteractionType.PurchaseItem, ItemId: { } itemId })
            return null;

        if (step.PurchaseMenu?.ExcelSheet == "SpecialShop")
            return step.PurchaseMenu.Key is { Type: ExcelRef.EType.RowId } shop &&
                   tomestoneShopData.IsSoldForTomestones(shop.AsRowId(), itemId)
                ? Tomestone
                : null;

        if (shopData.IsSoldForGil(itemId))
            return Gil;
        return shopData.IsSoldForSeals(itemId) ? CompanySeals : null;
    }

    public static bool IsHandledByKnightshopper(QuestStep step, ShopData shopData, TomestoneShopData tomestoneShopData) =>
        GetCurrency(step, shopData, tomestoneShopData) != null;

    internal sealed class Factory(ShopData shopData, TomestoneShopData tomestoneShopData) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (GetCurrency(step, shopData, tomestoneShopData) is not { } currency)
                return [];

            return [new BuyTask(step.ItemId!.Value, Math.Max(1, step.ItemCount.GetValueOrDefault(1)), step.ItemQuality,
                currency, Vendor: currency == Tomestone ? null : step.DataId,
                Price: currency == Tomestone ? tomestoneShopData.GetPrice(step.PurchaseMenu!.Key.AsRowId(), step.ItemId.Value) : null)];
        }
    }

    internal sealed record BuyTask(uint ItemId, int ItemCount, EItemQuality Quality = EItemQuality.Any,
        int Currency = Gil, bool Optional = false, uint? Vendor = null, TomestonePrice? Price = null) : ITask
    {
        public override string ToString() => $"Buy({ItemCount}x {ItemId})";
    }

    internal sealed class BuyExecutor : TaskExecutor<BuyTask>, IStoppable
    {
        private readonly KnightshopperIpc _knightshopperIpc;
        private readonly PurchaseState _state;
        private readonly MovementController _movementController;
        private readonly IChatGui? _chatGui;
        private readonly IDataManager? _dataManager;
        private readonly ILogger<BuyExecutor>? _logger;
        private readonly MappingTheRealmIpc? _mappingTheRealm;
        private readonly ICondition? _condition;
        private static readonly TimeSpan LoadWait = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan LoadRetry = TimeSpan.FromSeconds(2);
        private static readonly TimeSpan VendorWait = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(15);

        private Guid? _operationId;
        private Task<uint?>? _vendor;
        private long _vendorAsked;
        private System.Threading.Tasks.Task? _stopped;
        private long _stopAsked;
        private long? _completedAt;
        private long? _loadingSince;
        private long _lastTry;
        private bool _fightFirst;

        public BuyExecutor(KnightshopperIpc knightshopperIpc, PurchaseState state,
            MovementController movementController, IChatGui? chatGui = null, IDataManager? dataManager = null,
            ILogger<BuyExecutor>? logger = null, MappingTheRealmIpc? mappingTheRealm = null, ICondition? condition = null)
        {
            _condition = condition;
            _mappingTheRealm = mappingTheRealm;
            _knightshopperIpc = knightshopperIpc;
            _state = state;
            _movementController = movementController;
            _chatGui = chatGui;
            _dataManager = dataManager;
            _logger = logger;
        }

        protected override bool Start()
        {
            _operationId = null;
            _completedAt = null;
            _loadingSince = null;
            _vendor = null;
            _stopped = null;
            _fightFirst = false;
            try
            {
                return StartBuying();
            }
            catch (TaskException e) when (Task.Optional)
            {
                Skip(e);
                return false;
            }
        }

        public override ETaskResult Update()
        {
            try
            {
                return UpdateBuying();
            }
            catch (TaskException e) when (Task.Optional && !_state.NeedsConfirmation)
            {
                StopNow();
                Skip(e);
                return ETaskResult.TaskComplete;
            }
        }

        private string ItemName() => ItemName(Task.ItemId);

        private string ItemName(uint itemId) =>
            _dataManager?.ItemName(itemId) ?? itemId.ToString(CultureInfo.InvariantCulture);

        private void Skip(TaskException e)
        {
            string item = ItemName();
            _logger?.LogWarning("Skipped buying {Count}x {Item}: {Reason}", Task.ItemCount, item, e.Message);
            _chatGui?.Print(_LF("Skipped buying {0}: {1}", item, e.Shown), CommandHandler.MessageTag,
                CommandHandler.TagColor);
        }

        private bool StartBuying()
        {
            if (_state.HasOperation)
                throw new TaskException(_state.Block!.Value);
            int owned = CountInInventory(Task);
            if (owned >= Task.ItemCount)
                return false;

            if (Task.Quality == EItemQuality.HQ)
                throw new TaskException(_LE("A shop cannot supply the required HQ quest item"));

            if (Task.Currency == Gil)
                CheckGil(Task.ItemCount - owned);
            else if (Task.Price is { } price &&
                     TomestoneShortage(price.Amount, Task.ItemCount - owned, Inventory.Count(price.ItemId), ItemName(),
                         ItemName(price.ItemId)) is { } reason)
                throw new NeedsPlayerException(reason);

            if (!_knightshopperIpc.IsReady())
                throw NeedsPlayerException.PluginMissing("Knightshopper", _LE("buying quest items"));

            // Knightshopper's teleport fails in combat (1162).
            _fightFirst = FightsFirst(_operationId.HasValue, InCombat);
            if (_fightFirst)
                return true;

            _movementController.Stop();
            long now = TimeProvider.System.GetTimestamp();
            // MappingTheRealm refuses Knightshopper's route until the stopped one ends (1509).
            if (_stopped == null)
            {
                _stopped = _mappingTheRealm?.StopAsync() ?? System.Threading.Tasks.Task.CompletedTask;
                _stopAsked = now;
            }

            if (WaitsForStop(_stopped.IsCompleted, TimeProvider.System.GetElapsedTime(_stopAsked)))
                return true;

            // Knightshopper's own pick teleported a new Limsa character away from Summerford's vendor (463).
            if (Task.Vendor == null && _vendor == null)
            {
                _vendor = _knightshopperIpc.FindVendor(Task.Currency, Task.ItemId);
                _vendorAsked = now;
            }

            if (_vendor != null && WaitsForVendor(_vendor.IsCompleted, TimeProvider.System.GetElapsedTime(_vendorAsked)))
                return true;

            // shortcut: an unanswered search isn't cancelled, upgrade if Knightshopper stays busy after the wait.
            uint? vendor = Task.Vendor ?? (_vendor is { IsCompletedSuccessfully: true } ? _vendor.Result : null);
            uint total = (uint)Task.ItemCount + _knightshopperIpc.CountedElsewhere(Task.ItemId, Inventory.Count(Task.ItemId, equipped: true));
            KnightshopperIpc.EStartResult result =
                _knightshopperIpc.Buy(Task.Currency, Task.ItemId, total, vendor, out _, out string message);
            if (result is KnightshopperIpc.EStartResult.Started or KnightshopperIpc.EStartResult.Uncertain)
                _operationId = _state.Id;
            if (result == KnightshopperIpc.EStartResult.NotReady)
                _vendor = null;
            _lastTry = now;
            return result switch
            {
                KnightshopperIpc.EStartResult.Started => true,
                _ when WaitsForLoad(result, TimeProvider.System.GetElapsedTime(_loadingSince ??= now)) => true,
                KnightshopperIpc.EStartResult.EmptyList when CountInInventory(Task) >= Task.ItemCount => false,
                KnightshopperIpc.EStartResult.Busy => throw new NeedsPlayerException(
                    _LE("Knightshopper is busy or unavailable; finish its current work before buying quest items")),
                KnightshopperIpc.EStartResult.BelowCurrencyThreshold => throw new NeedsPlayerException(
                    _LE("Knightshopper didn't buy {0}: you have less than the minimum balance it's set to need before other plugins can buy. Lower that minimum in Knightshopper, then restart Questionable.", ItemName())),
                KnightshopperIpc.EStartResult.NotAllowed => throw new TaskException(
                    _LE("Knightshopper blocked the purchase. Enable its IPC permissions and add Questionable to its allowed plugins.")),
                KnightshopperIpc.EStartResult.InvalidCurrency when Task.Currency == CompanySeals => throw new TaskException(
                    _LE("This Knightshopper version can't buy with company seals. Update Knightshopper, then restart Questionable.")),
                var _ => throw new TaskException(_LE("Knightshopper didn't buy {0}x {1} ({2}): {3}", Task.ItemCount, Task.ItemId, result, message))
            };
        }

        internal static bool WaitsForLoad(KnightshopperIpc.EStartResult result, TimeSpan waited) =>
            result == KnightshopperIpc.EStartResult.NotReady && waited < LoadWait;

        internal static bool WaitsForVendor(bool answered, TimeSpan waited) => !answered && waited < VendorWait;

        internal static bool WaitsForStop(bool stopped, TimeSpan waited) => !stopped && waited < StopWait;

        internal static bool FightsFirst(bool started, bool inCombat) => !started && inCombat;

        private bool InCombat => _condition?[ConditionFlag.InCombat] == true;

        private ETaskResult UpdateBuying()
        {
            if (_operationId == null && (_fightFirst || _loadingSince != null || _vendor != null || _stopped != null))
            {
                if (_vendor != null && WaitsForVendor(_vendor.IsCompleted, TimeProvider.System.GetElapsedTime(_vendorAsked)))
                    return ETaskResult.StillRunning;
                if (_loadingSince != null && TimeProvider.System.GetElapsedTime(_lastTry) < LoadRetry)
                    return ETaskResult.StillRunning;
                return StartBuying() ? ETaskResult.StillRunning : ETaskResult.TaskComplete;
            }

            if (!_operationId.HasValue || _state.Id != _operationId || _state.NeedsConfirmation)
                throw new TaskException(_state.Block ?? _LE("Knightshopper is no longer buying for Questionable"));

            ExternalOperationStatus status = _state.Status;
            switch (status)
            {
                case ExternalOperationStatus.Succeeded:
                    if (CountInInventory(Task) >= Task.ItemCount)
                    {
                        _state.TryClearFinished(_operationId);
                        return ETaskResult.TaskComplete;
                    }

                    // The last items can arrive after the provider's result.
                    _completedAt ??= TimeProvider.System.GetTimestamp();
                    if (TimeProvider.System.GetElapsedTime(_completedAt.Value) < TimeSpan.FromSeconds(2))
                        return ETaskResult.StillRunning;
                    _logger?.LogWarning("Knightshopper reported success for {ItemId} without the items: {Message}", Task.ItemId, _state.Message);
                    string result = _state.Message;
                    _state.TryClearFinished(_operationId);
                    if (OutOfGil(result, ItemName()) is { } outOfGil)
                        throw new NeedsPlayerException(outOfGil);
                    throw new TaskException(_LE("Knightshopper finished, but the inventory does not contain {0}x {1}", Task.ItemCount, Task.ItemId));

                case ExternalOperationStatus.Failed:
                case ExternalOperationStatus.Cancelled:
                    string message = _state.Message;
                    _state.TryClearFinished(_operationId);
                    if (message.Contains("MogVault is unavailable", StringComparison.Ordinal))
                        throw new NeedsPlayerException(_LE("Knightshopper needs the MogVault plugin to buy {0}. Install or update MogVault, then restart Questionable.", ItemName()));
                    throw new TaskException(_LE("Knightshopper didn't buy {0}x {1} ({2}): {3}", Task.ItemCount, Task.ItemId, status, message));

                default:
                    return ETaskResult.StillRunning;
            }
        }

        // Knightshopper reports a purchase it couldn't afford as finished.
        private unsafe void CheckGil(int count)
        {
            uint price = _dataManager?.GetExcelSheet<LuminaItem>().GetRowOrDefault(Task.ItemId)?.PriceMid ?? 0;
            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (price == 0 || inventoryManager == null)
                return;

            if (GilShortage(price, count, inventoryManager->GetGil(), ItemName()) is { } reason)
                throw new NeedsPlayerException(reason);
        }

        public void StopNow()
        {
            if (_operationId.HasValue && _state.Id == _operationId)
                _knightshopperIpc.CancelWork();
        }

        public override bool ShouldInterruptOnDamage() => !_operationId.HasValue;

        public override bool WasInterrupted() => FightsFirst(_operationId.HasValue, InCombat) || base.WasInterrupted();

        private static unsafe int CountInInventory(BuyTask task)
        {
            if (InventoryManager.Instance() == null)
                throw new TaskException(_LE("Inventory is unavailable; cannot verify the purchase"));

            return Inventory.Count(task.ItemId, task.Quality, equipped: true);
        }
    }

    // Teleporting to the vendor can spend the gil the price check counted on (3852).
    internal static LocalText? OutOfGil(string? result, string item) =>
        result?.Contains("Insufficient Gil", StringComparison.Ordinal) == true
            ? _LE("Not enough gil to buy {0}. Knightshopper said: {1}", item, result)
            : null;

    internal static LocalText? GilShortage(uint price, int count, uint gil, string item)
    {
        long need = (long)price * count;
        return need > gil ? _LE("Not enough gil to buy {0}x {1}: it costs {2} gil and you have {3}.", count, item, need, gil) : null;
    }

    internal static LocalText? TomestoneShortage(uint price, int count, int owned, string item, string tomestone)
    {
        long need = (long)price * count;
        return need > owned
            ? _LE("Not enough {0} to buy {1}x {2}: it costs {3} and you have {4}.", tomestone, count, item, need, owned)
            : null;
    }
}
