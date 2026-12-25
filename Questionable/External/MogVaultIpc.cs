using System.Text.Json;

namespace Questionable.External;

[RegisterSingleton]
internal sealed class MogVaultIpc : Ipc, IDisposable
{
    private readonly ILogger<MogVaultIpc> _logger;
    private readonly EzIPCDisposalToken[] _disposalTokens;

    [EzIPC("Query")] private readonly Func<string, string> _query = null!;

    public MogVaultIpc(ILogger<MogVaultIpc> logger)
    {
        _logger = logger;
        _disposalTokens = EzIPC.Init(this, InternalName, SafeWrapper.None);
    }

    public override string InternalName => "MogVault";
    public override bool IsReady() => IsLoaded();

    public int InRetainers(uint itemId)
    {
        if (CharacterRun.CurrentId is not { } characterId)
            return 0;

        try
        {
            return CountInRetainers(_query(JsonSerializer.Serialize(new { itemIds = new[] { itemId }, characterId, maxResults = 1000 })));
        }
        catch (Exception e)
        {
            _logger.LogDebug(e, "Unable to read how many {ItemId} the retainers hold", itemId);
            return 0;
        }
    }

    // Items up for sale can't be taken back by AutoRetainer.
    internal static int CountInRetainers(string answer)
    {
        using JsonDocument json = JsonDocument.Parse(answer);
        return (int)json.RootElement.GetProperty("locations").EnumerateArray()
            .Where(x => x.GetProperty("containerType").GetString() is "RetainerBag" or "RetainerCrystals")
            .Sum(x => x.GetProperty("quantity").GetInt64());
    }

    public void Dispose() => DisposeAll(_disposalTokens);
}
