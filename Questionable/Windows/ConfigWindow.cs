namespace Questionable.Windows;

[RegisterSingleton]
internal sealed class ConfigWindow
 : LWindow, IPersistableWindowConfig
{
    private readonly Configuration _configuration;
    private readonly DebugConfigComponent _debugConfigComponent;
    private readonly DutyConfigComponent _dutyConfigComponent;
    private readonly GeneralConfigComponent _generalConfigComponent;
    private readonly PluginConfigComponent _pluginConfigComponent;
    private readonly ProfileController _profileController;
    private readonly ProfilesConfigComponent _profilesConfigComponent;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly StopConditionComponent _stopConditionComponent;
    private readonly NotificationConfigComponent _notificationConfigComponent;
    private readonly GameIcons _gameIcons;
    private readonly Genesis.MenuPage[] _pages;
    private readonly Genesis.SideMenu _menu = new("QuestionableConfig");
    private readonly List<(string Page, string? Card, string Text)> _index = [];
    private Dictionary<string, (int Hits, HashSet<string> Cards)>? _matches;
    private string _matchedFor = string.Empty;

    public ConfigWindow(
    IDalamudPluginInterface pluginInterface,
    GeneralConfigComponent generalConfigComponent,
    PluginConfigComponent pluginConfigComponent,
    ProfilesConfigComponent profilesConfigComponent,
    ProfileController profileController,
    DutyConfigComponent dutyConfigComponent,
    StopConditionComponent stopConditionComponent,
    NotificationConfigComponent notificationConfigComponent,
    DebugConfigComponent debugConfigComponent,
    GameIcons gameIcons,
    Configuration configuration) : base(_L("Config - Questionable") + "###QuestionableConfig")
    {
        _configuration = configuration;
        _debugConfigComponent = debugConfigComponent;
        _dutyConfigComponent = dutyConfigComponent;
        _generalConfigComponent = generalConfigComponent;
        _pluginConfigComponent = pluginConfigComponent;
        _profilesConfigComponent = profilesConfigComponent;
        _profileController = profileController;
        _pluginInterface = pluginInterface;
        _stopConditionComponent = stopConditionComponent;
        _notificationConfigComponent = notificationConfigComponent;
        _gameIcons = gameIcons;

        _menu.Collapsed = WindowConfig.MenuCollapsed;

        // Saved as the last open page; don't rename.
        string playing = _L("Playing"), content = _L("Content"), automation = _L("Automation"), plugin = _L("Setup");
        _pages =
        [
            new(playing, "General", _L("Basics"), FontAwesomeIcon.SlidersH),
            new(playing, "Questing", _L("Questing"), FontAwesomeIcon.Scroll),
            new(playing, "Rewards", _L("Loot & gear"), FontAwesomeIcon.Coins),
            new(content, "Dungeons", _L("Dungeons & trials"), FontAwesomeIcon.Dragon),
            new(content, "QuestBattles", _L("Quest battles"), FontAwesomeIcon.UserShield),
            new(automation, "Stop", _L("Stopping"), FontAwesomeIcon.HandPaper),
            new(automation, "Notifications", _L("Alerts"), FontAwesomeIcon.Bullhorn),
            new(automation, "Retainers", _L("Retainers"), FontAwesomeIcon.Users),
            new(automation, "Profiles", _L("Profiles"), FontAwesomeIcon.IdCard),
            new(plugin, "Plugins", _L("Plugins"), FontAwesomeIcon.PuzzlePiece),
            new(plugin, "Advanced", _L("Expert"), FontAwesomeIcon.Wrench),
            new(plugin, "About", _L("About"), FontAwesomeIcon.InfoCircle),
        ];

        Size = new Vector2(760, 600);
        SizeCondition = ImGuiCond.Once;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(400, 400),
            MaximumSize = default,
        };

        AddSponsorButton();
    }
    public WindowConfig WindowConfig => _configuration.ConfigWindowConfig;

    public void SaveWindowConfig() => _pluginInterface.SavePluginConfig(_configuration);

    public override void OnClose()
    {
        _profileController.ActivateCharacterProfile();
        _menu.Search = string.Empty;
    }

    public override void DrawContent()
    {
        string page = WindowConfig.Page;
        if (UpdateSearch() && _matches is { Count: > 0 })
        {
            if (!_matches.ContainsKey(page))
                page = _pages.First(x => _matches.ContainsKey(x.Id)).Id;
            QstWidgets.ScrollToMark = true;
        }

        _menu.Draw(_pages, ref page, QstWidgets.MenuTexts, _gameIcons.PluginIcon(), search: true,
            _matches?.ToDictionary(x => x.Key, x => x.Value.Hits, StringComparer.Ordinal));
        if (!string.Equals(page, WindowConfig.Page, StringComparison.Ordinal) || _menu.Collapsed != WindowConfig.MenuCollapsed)
        {
            QstWidgets.ScrollToMark |= !string.Equals(page, WindowConfig.Page, StringComparison.Ordinal) && _matches != null;
            WindowConfig.Page = page;
            WindowConfig.MenuCollapsed = _menu.Collapsed;
            SaveWindowConfig();
        }

        using Genesis.SideMenu.PageScope content = QstWidgets.MenuPage(_menu, _pages.First(x => string.Equals(x.Id, page, StringComparison.Ordinal)).Label, SaveTheme);
        if (!content.Visible)
            return;

        if (_configuration.Profiles.Count > 0 && page is not ("Plugins" or "Profiles" or "About"))
        {
            if (_configuration.ActiveProfileName is { } profileName)
                ImGui.TextColored(QstTheme.Amber, _LF("Editing profile '{0}': changes only apply to this profile.", profileName));
            else
                ImGui.TextDisabled(_L("Editing the default settings."));
        }

        QstWidgets.MarkedCards = _matches?.GetValueOrDefault(page).Cards;
        try
        {
            DrawPage(page);
        }
        finally
        {
            QstWidgets.MarkedCards = null;
            QstWidgets.ScrollToMark = false;
        }
    }

    private void SaveTheme()
    {
        _configuration.General.SelectedTheme = Genesis.Theme.Choice;
        SaveWindowConfig();
    }

    private bool UpdateSearch()
    {
        string query = _menu.Search.Trim();
        if (query.Length < 2)
        {
            _matches = null;
            _matchedFor = string.Empty;
            return false;
        }

        if (_matches == null)
            BuildIndex();
        if (_matches != null && string.Equals(query, _matchedFor, StringComparison.Ordinal))
            return false;

        _matches = Match(_index, query);
        _matchedFor = query;
        return true;
    }

    private void BuildIndex()
    {
        _index.Clear();
        Vector2 cursor = ImGui.GetCursorPos();
        // At alpha 0 ImGui skips the child's items.
        using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.001f))
        using (ImRaii.ChildDisposable child = ImRaii.Child("SearchIndex", new Vector2(ImGui.GetContentRegionAvail().X, 1), false,
                   ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoNav))
        {
            if (child)
            {
                foreach (Genesis.MenuPage page in _pages.Where(x => !string.Equals(x.Id, "About", StringComparison.Ordinal)))
                {
                    string? card = null;
                    int start = _index.Count;
                    _index.Add((page.Id, null, page.Label));
                    LocalizeShortcut.Recorder = text => _index.Add((page.Id, card, text));
                    QstWidgets.CardStarted = title =>
                    {
                        if (_index.Count > start && string.Equals(_index[^1].Text, title, StringComparison.Ordinal))
                            _index[^1] = (page.Id, title, title);
                        card = title;
                    };
                    try
                    {
                        DrawPage(page.Id);
                    }
                    finally
                    {
                        LocalizeShortcut.Recorder = null;
                        QstWidgets.CardStarted = null;
                    }
                }
            }
        }

        ImGui.SetCursorPos(cursor);
    }

    internal static Dictionary<string, (int Hits, HashSet<string> Cards)> Match(
        IEnumerable<(string Page, string? Card, string Text)> index, string query) =>
        index.Where(x => x.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(x => x.Page)
            .ToDictionary(x => x.Key,
                x => (x.Select(y => y.Text).Distinct(StringComparer.Ordinal).Count(),
                    x.Select(y => y.Card).OfType<string>().ToHashSet(StringComparer.Ordinal)),
                StringComparer.Ordinal);

    private void DrawPage(string page)
    {
        switch (page)
        {
            case "General": _generalConfigComponent.DrawGeneral(); break;
            case "Questing": _generalConfigComponent.DrawQuestingPage(); break;
            case "Rewards": _generalConfigComponent.DrawRewardsPage(); break;
            case "Dungeons": _dutyConfigComponent.DrawDuties(); break;
            case "QuestBattles": _dutyConfigComponent.DrawQuestBattles(); break;
            case "Stop": _stopConditionComponent.Draw(); break;
            case "Notifications": _notificationConfigComponent.Draw(); break;
            case "Retainers": _generalConfigComponent.DrawRetainersPage(); break;
            case "Profiles": _profilesConfigComponent.Draw(); break;
            case "Plugins": _pluginConfigComponent.DrawPage(); break;
            case "Advanced": _debugConfigComponent.Draw(); break;
            case "About": PunishLib.ImGuiMethods.AboutTab.Draw("Questionable"); break;
        }
    }
}
