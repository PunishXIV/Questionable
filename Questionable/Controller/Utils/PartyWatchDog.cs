using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
namespace Questionable.Controller.Utils;

[RegisterSingleton]
internal sealed class PartyWatchDog : IDisposable
{
    private readonly IChatGui _chatGui;
    private readonly IClientState _clientState;
    private readonly ILogger<PartyWatchDog> _logger;
    private readonly QuestController _questController;

    private uint? _uncheckedTerritoryId;

    public PartyWatchDog(QuestController questController, IClientState clientState, IChatGui chatGui,
        ILogger<PartyWatchDog> logger)
    {
        _questController = questController;
        _clientState = clientState;
        _chatGui = chatGui;
        _logger = logger;

        _clientState.TerritoryChanged += OnTerritoryChanged;
    }

    public void Dispose() => _clientState.TerritoryChanged -= OnTerritoryChanged;

    private unsafe void OnTerritoryChanged(uint newTerritoryId)
    {
        TerritoryIntendedUseEnum intendedUse = (TerritoryIntendedUseEnum)GameMain.Instance()->CurrentTerritoryIntendedUseId;
        switch (intendedUse)
        {
            case TerritoryIntendedUseEnum.Dungeon:
            case TerritoryIntendedUseEnum.Variant_Dungeon:
            case TerritoryIntendedUseEnum.Alliance_Raid:
            case TerritoryIntendedUseEnum.Trial:
            case TerritoryIntendedUseEnum.Raid:
            case TerritoryIntendedUseEnum.Raid_2:
            case TerritoryIntendedUseEnum.Seasonal_Event:
            case TerritoryIntendedUseEnum.Seasonal_Event_2:
            case TerritoryIntendedUseEnum.Criterion_Duty:
            case TerritoryIntendedUseEnum.Criterion_Savage_Duty:
                _uncheckedTerritoryId = newTerritoryId;
                break;
        }
    }

    public unsafe void Update()
    {
        if (_uncheckedTerritoryId == _clientState.TerritoryType && GameMain.Instance()->TerritoryLoadState == 2)
        {
            GroupManager* groupManager = GroupManager.Instance();
            if (groupManager == null)
                return;

            byte memberCount = groupManager->MainGroup.MemberCount;
            bool isInAlliance = groupManager->MainGroup.IsAlliance;
            _logger.LogDebug("Territory {TerritoryId} with {MemberCount} members, alliance: {IsInAlliance}",
                _uncheckedTerritoryId, memberCount, isInAlliance);
            if (memberCount > 1 || isInAlliance)
                StopIfRunning("Other party members present", _L("other party members are present"));

            _uncheckedTerritoryId = null;
        }
    }

    private void StopIfRunning(string reason, string shown)
    {
        if (_questController.IsRunning || _questController.AutomationType != QuestController.EAutomationType.Manual)
        {
            _chatGui.Print(
                _LF("Stopping Questionable: {0}. If you believe this to be correct, please restart Questionable manually.", shown),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            _questController.Stop(reason);
        }
    }
}
