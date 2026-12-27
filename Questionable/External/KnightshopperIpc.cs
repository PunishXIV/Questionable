using System.Text.Json;
using Questionable.Controller.Steps.Shared;

namespace Questionable.External;

[RegisterSingleton]
internal sealed class KnightshopperIpc : Ipc, IDisposable
{
    public enum EStartResult
    {
        Uncertain = -1,
        Started = 0,
        Busy = 1,
        InvalidCurrency = 2,
        EmptyList = 3,
        NotReady = 4,
        NotLoggedIn = 5,
        NotAllowed = 6,
        ItemUnavailable = 7,
        InvalidQuantity = 8,
        ListNotFound = 9,
    }

    private const int AnySubCurrency = -1;

    private readonly ILogger<KnightshopperIpc> _logger;
    private readonly PurchaseState _operation;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("IsBusy")] private readonly Func<bool> _isBusy = null!;
    [EzIPC("Purchase.StartItems")] private readonly Func<int, (uint ItemId, uint Quantity)[], (int, Guid, string)> _startItems = null!;
    [EzIPC("Purchase.StartItemFromVendor")] private readonly Func<int, uint, uint, uint, (int, Guid, string)> _startItemFromVendor = null!;
    [EzIPC("Vendor.FindClosestVendor")] private readonly Func<int, uint, int, CancellationToken, Task<(uint VendorId, uint ShopId, uint ActorId, uint TerritoryId, Vector3 Position, int SubCurrency)?>> _findClosestVendor = null!;
    [EzIPC("Purchase.GetStatus")] private readonly Func<Guid, (int, int, int, uint, string)> _getStatus = null!;
    [EzIPC("Purchase.Cancel")] private readonly Func<Guid, bool> _cancel = null!;
    [EzIPC("MogVault.GetItemCount", applyPrefix: false)] private readonly Func<uint, bool, long> _storedCount = null!;

    public KnightshopperIpc(ILogger<KnightshopperIpc> logger, PurchaseState operation)
    {
        _logger = logger;
        _operation = operation;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "Knightshopper";
    public override bool IsReady() => GetBusy() != null;

    public async Task<uint?> FindVendor(int currency, uint itemId)
    {
        try
        {
            return (await _findClosestVendor(currency, itemId, AnySubCurrency, CancellationToken.None).ConfigureAwait(false))?.VendorId;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Knightshopper named no closest vendor for {ItemId}", itemId);
            return null;
        }
    }

    // With this Knightshopper setting on, items on retainers and in other storage count toward the total it buys up to.
    public uint CountedElsewhere(uint itemId, int carried)
    {
        try
        {
            string settings = Path.Combine(Svc.PluginInterface.ConfigFile.DirectoryName ?? "", $"{InternalName}.json");
            return File.Exists(settings) && CountsStorage(File.ReadAllText(settings))
                ? (uint)Math.Max(0, _storedCount(itemId, true) - carried)
                : 0;
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to tell what Knightshopper counts for {ItemId}", itemId);
            return 0;
        }
    }

    internal static bool CountsStorage(string settings)
    {
        using JsonDocument json = JsonDocument.Parse(settings);
        return json.RootElement.TryGetProperty("UseMogVaultForTotalAmounts", out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    // quantity is the total to own afterwards, not the amount to buy.
    public EStartResult Buy(int currency, uint itemId, uint quantity, uint? vendorId, out Guid operationId, out string message)
    {
        operationId = Guid.Empty;
        message = "";
        if (_operation.HasOperation)
            return EStartResult.Busy;
        if (itemId == 0 || quantity == 0)
            return EStartResult.InvalidQuantity;
        if (!IsReady())
            return EStartResult.NotReady;
        bool? busy = GetBusy();
        if (busy != false)
            return busy == true ? EStartResult.Busy : EStartResult.NotReady;

        // An exception can occur after the request was accepted.
        Guid id = _operation.BeginRequest();
        try
        {
            _logger.LogInformation("Asking Knightshopper to buy {ItemId} up to {Quantity} with currency {Currency} at vendor {Vendor}",
                itemId, quantity, currency, vendorId?.ToString(CultureInfo.InvariantCulture) ?? "of its choice");
            (int result, operationId, message) = vendorId is { } vendor
                ? _startItemFromVendor(currency, itemId, quantity, vendor)
                : _startItems(currency, [(itemId, quantity)]);
            if (result == (int)EStartResult.Started)
            {
                _operation.AcceptRequest(id, operationId);
                return operationId != Guid.Empty ? EStartResult.Started : EStartResult.Uncertain;
            }

            if (Enum.IsDefined((EStartResult)result) && result >= (int)EStartResult.Busy)
            {
                _operation.RejectRequest(id);
                return (EStartResult)result;
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Unable to start Knightshopper purchase");
            message = e.Message;
        }

        _operation.MarkUncertain(id);
        return EStartResult.Uncertain;
    }

    private (ExternalOperationStatus State, string Message) GetStatus(Guid operationId)
    {
        try
        {
            (int state, int _, int _, uint _, string message) = _getStatus(operationId);
            return ((ExternalOperationStatus)state, message);
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to read Knightshopper purchase status");
            return (ExternalOperationStatus.Unknown, e.Message);
        }
    }

    public void PollOperation()
    {
        if (_operation.Id is not { } id)
            return;
        if (_operation.ProviderId is { } providerId)
        {
            var (state, message) = GetStatus(providerId);
            _operation.ObservePurchase(id, state, message);
        }
        if (_operation.IsAbandoned)
            CancelWork();
        if (_operation.NeedsConfirmation)
            ObserveIdle();
    }

    public void CancelWork()
    {
        _operation.Abandon();
        if (!_operation.TryBeginCancel(out Guid providerId))
            return;
        try
        {
            _logger.LogInformation("Requesting cancellation of Knightshopper purchase {Id}", providerId);
            _operation.ObserveCancel(providerId, _cancel(providerId));
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to cancel Knightshopper purchase {Id}", providerId);
        }
    }

    public void ObserveIdle()
        => _operation.ObserveIdle(IsReady() ? GetBusy() : null);

    public bool? GetBusy()
    {
        try
        {
            return _isBusy();
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose() => DisposeAll(_disposalTokens);
}

[RegisterSingleton<IOperationProvider, KnightshopperProvider>(Duplicate = DuplicateStrategy.Append)]
internal sealed class KnightshopperProvider(
    KnightshopperIpc knightshopperIpc,
    PurchaseState operation,
    ShopData shopData,
    TomestoneShopData tomestoneShopData) : PluginOperationProvider(operation)
{
    public override int Order => 200;
    public override string Name => "Knightshopper";
    protected override string CancelLabel => "Knightshopper purchase";

    protected override bool MatchesExecutor(ITaskExecutor? executor) => executor is Purchase.BuyExecutor;
    protected override void PollOperation() => knightshopperIpc.PollOperation();
    protected override void CancelWork() => knightshopperIpc.CancelWork();
    protected override void ObserveIdle() => knightshopperIpc.ObserveIdle();

    public override bool MayBeMovingCharacter()
    {
        bool? busy = knightshopperIpc.GetBusy();
        return busy == true || (busy == null && knightshopperIpc.IsReady());
    }

    public override bool HandlesTravel(QuestStep step) =>
        Purchase.IsHandledByKnightshopper(step, shopData, tomestoneShopData);

    public override OperationStatusView? GetStatusView() => StatusView(
        _L("Check Knightshopper before restarting."),
        _L("Buying quest items with Knightshopper"),
        _L("I stopped Knightshopper"),
        _L("Finish or stop the purchase in Knightshopper before confirming."),
        _L("Knightshopper must remain idle for at least 2 seconds. Confirmation only clears the block; start questing separately."));

    public override OperationPill? GetTitleBarPill() =>
        TitleBarPill(_L("Check Knightshopper"), _L("Purchasing"), _L("Stopping purchase"));

    // Manual Knightshopper work has no id here.
    public override string? GetStartBlockReason() =>
        knightshopperIpc.IsReady() && knightshopperIpc.GetBusy() != false
            ? _L("Knightshopper is busy or its status is unavailable. Finish its current work before starting questing.")
            : null;
}

[RegisterSingleton]
internal sealed class PurchaseState(TimeProvider? timeProvider = null)
    : PluginOperationState("Knightshopper", () => _LE("buying quest items"), timeProvider)
{
    public void ObservePurchase(Guid id, ExternalOperationStatus status, string message) =>
        ObserveStatus(id, status, message);
}
