using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace Questionable.Controller;

[RegisterSingleton]
internal sealed unsafe class ProfileController : IDisposable
{
    private readonly IClientState _clientState;
    private readonly IFramework _framework;
    private readonly Configuration _configuration;
    private readonly ILogger<ProfileController> _logger;
    private readonly IDalamudPluginInterface _pluginInterface;
    private string? _loggedProfile;

    public ProfileController(IClientState clientState, IFramework framework, Configuration configuration,
        IDalamudPluginInterface pluginInterface, ILogger<ProfileController> logger)
    {
        _clientState = clientState;
        _framework = framework;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _logger = logger;

        _clientState.Login += OnLogin;
        _clientState.Logout += OnLogout;
        if (_clientState.IsLoggedIn)
            _framework.RunOnFrameworkThread(ActivateCharacterProfile);
    }

    public static string? CurrentContentId
    {
        get
        {
            PlayerState* playerState = PlayerState.Instance();
            return playerState != null && playerState->ContentId != 0
                ? playerState->ContentId.ToString(CultureInfo.InvariantCulture)
                : null;
        }
    }

    public bool SetSessionProfile(string profileName)
    {
        if (!_configuration.Profiles.ContainsKey(profileName))
            return false;

        _configuration.SessionProfile = profileName;
        ActivateCharacterProfile();
        return true;
    }

    public bool ClearSessionProfile()
    {
        if (_configuration.SessionProfile == null)
            return false;

        _configuration.SessionProfile = null;
        ActivateCharacterProfile();
        return true;
    }

    internal static bool IsValidName(string profileName) =>
        profileName.Length > 0 && string.Equals(profileName, profileName.Trim(), StringComparison.Ordinal) &&
        !string.Equals(profileName, "Default", StringComparison.OrdinalIgnoreCase) && !string.Equals(profileName, _L("Default"), StringComparison.Ordinal);

    public bool SetProfile(string profileName, string patchesJson)
    {
        if (!IsValidName(profileName) || !_configuration.SetProfile(profileName, patchesJson))
            return false;

        _pluginInterface.SavePluginConfig(_configuration);
        return true;
    }

    public bool RemoveProfile(string profileName)
    {
        if (!_configuration.Profiles.ContainsKey(profileName))
            return false;

        bool active = string.Equals(_configuration.ActiveProfileName, profileName, StringComparison.Ordinal);
        _configuration.DeleteProfile(profileName);
        if (active)
            ActivateCharacterProfile();
        _pluginInterface.SavePluginConfig(_configuration);
        return true;
    }

    public void ActivateCharacterProfile()
    {
        string? contentId = CurrentContentId;
        if (_configuration.SessionProfile is { } session && _configuration.Profiles.ContainsKey(session))
            _configuration.ActivateProfile(session);
        else if (contentId == null)
            _configuration.ClearActiveProfile();
        else
            _configuration.ActivateForCharacter(contentId);

        string profile = _configuration.ActiveProfileName ?? "default";
        if (!string.Equals(profile, _loggedProfile, StringComparison.Ordinal))
            _logger.LogInformation("Using settings profile: {Profile}", profile);
        _loggedProfile = profile;
    }

    private void OnLogin() => _framework.RunOnFrameworkThread(ActivateCharacterProfile);

    private void OnLogout(int type, int code)
    {
        // The next character would otherwise use this one's set-aside quests.
        SetAsideQuests.Clear();
        _configuration.SessionProfile = null;
        _configuration.ClearActiveProfile();
    }

    public void Dispose()
    {
        _clientState.Logout -= OnLogout;
        _clientState.Login -= OnLogin;
    }
}
