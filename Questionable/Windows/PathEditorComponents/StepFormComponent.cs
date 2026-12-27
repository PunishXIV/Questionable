using Lumina.Excel.Sheets;
using System.Text.Json;
using Dalamud.Interface.Utility;
using DialogueOption = Questionable.Controller.GameUi.DialogueChoiceHandler.DialogueOption;

namespace Questionable.Windows.PathEditorComponents;

[RegisterSingleton]
internal sealed class StepFormComponent(
    JsonSchemaValidator schema,
    IQuestGameState gameState,
    IDataManager dataManager,
    TerritoryData territoryData,
    ITargetManager targetManager,
    IObjectTable objectTable,
    IClientState clientState,
    IGameGui gameGui,
    QuestData questData,
    ShopData shopData,
    ILogger<StepFormComponent> logger)
{
    private static readonly EInteractionType[] InteractionTypes = Enum.GetValues<EInteractionType>();
    private static readonly string[] InteractionTypeLabels = [.. InteractionTypes.Select(x => x.ToString())];
    private static readonly EInteractionType[] ItemTypes =
    [
        EInteractionType.UseItem, EInteractionType.EquipItem, EInteractionType.UnequipItem, EInteractionType.PurchaseItem,
        EInteractionType.Craft,
    ];
    private static readonly EEnemySpawnType?[] SpawnTypes =
        [null, .. Enum.GetValues<EEnemySpawnType>().Where(x => x != EEnemySpawnType.None).Select(x => (EEnemySpawnType?)x)];
    private static readonly EAction[] Actions = Enum.GetValues<EAction>();
    private static readonly string[] ActionLabels = [.. Actions.Select(x => x.ToString())];
    private static readonly EEmote[] Emotes = Enum.GetValues<EEmote>();
    private static readonly EQuestWorkMode[] Modes = Enum.GetValues<EQuestWorkMode>();
    private static readonly string[] ModeLabels = [.. Modes.Select(x => x.ToString())];
    private static readonly EDialogChoiceType[] ChoiceTypes = [EDialogChoiceType.YesNo, EDialogChoiceType.List];
    private static readonly string[] ChoiceTypeLabels = [.. ChoiceTypes.Select(x => x.ToString())];

    private string _interactionTypeSearch = string.Empty;
    private string _actionSearch = string.Empty;
    private string _emoteSearch = string.Empty;
    private string _zoneSearch = string.Empty;
    private string _questSearch = string.Empty;
    private string _itemSearch = string.Empty;
    private readonly Lazy<string[]> _emoteLabels = new(() => EmoteLabels(dataManager));
    private readonly Lazy<(uint[] Ids, string[] Labels)> _zones = new(() => ZoneList(territoryData));
    private readonly Lazy<(ElementId?[] Ids, string[] Labels)> _quests = new(() => QuestList(questData));
    private readonly Lazy<(uint[] Ids, string[] Labels)> _items = new(() => ItemList(dataManager));
    private uint _hoveredItem;
    // Text that doesn't parse yet would be lost if redrawn from the step.
    private readonly Dictionary<string, string> _texts = [];
    private QuestStep? _textsFor;
    private List<DialogueOption> _dialogue = [];
    private ElementId? _dialogueFor;
    private readonly Dictionary<uint, string> _names = [];

    public void Draw(PathEditorSession session)
    {
        QuestStep? step = session.SelectedStep;
        if (step == null)
        {
            using ImRaii.DisabledDisposable _ = ImRaii.Disabled();
            ImGui.TextUnformatted(_L("Select a step to edit."));
            return;
        }

        if (_textsFor != step)
        {
            _texts.Clear();
            _textsFor = step;
        }

        using (ImRaii.Disabled(session.HasPendingJson))
        {
            DrawBasics(session, step);
            DrawTypeFields(session, step);
            DrawFlags(session, step);
            DrawDialogue(session, step);
            DrawValidationHints(session, step);
            DrawActions(session);
        }

        DrawJson(session, step);
    }

    private static float InputWidth => ImGui.GetWindowContentRegionMax().X / 2;

    private void DrawBasics(PathEditorSession session, QuestStep step)
    {
        EInteractionType selectedType = step.InteractionType;
        ImGuiComponentsLocal.DrawSearchableCombo(_L("Interaction Type"), InteractionTypes, InteractionTypeLabels,
            step.InteractionType, ref _interactionTypeSearch, ref selectedType);
        if (selectedType != step.InteractionType)
        {
            step.InteractionType = selectedType;
            session.Dirty = true;
        }

        ImGui.TextColored(QstTheme.TextMuted, TypeHelp(step.InteractionType));

        string dataId = step.DataId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputText(_L("Data ID"), ref dataId, 12, ImGuiInputTextFlags.CharsDecimal))
        {
            step.DataId = uint.TryParse(dataId, out uint parsedDataId) ? parsedDataId : null;
            session.Dirty = true;
        }

        Tip(_L("The NPC or object this step uses (its base id). 'Use target' fills it in."));
        if (step.DataId is { } named && ObjectName(named) is { Length: > 0 } name)
        {
            ImGui.SameLine();
            ImGui.TextColored(QstTheme.TextMuted, name);
        }

        IGameObject? target = targetManager.Target;
        using (ImRaii.Disabled(target == null))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Crosshairs, _L("Use target")) && target != null)
            {
                step.DataId = GameFunctions.GetBaseId(target);
                step.Position = target.Position;
                step.TerritoryId = clientState.TerritoryType;
                session.Dirty = true;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Sets Data ID, position and zone from your target."));

        ImGui.SameLine();
        using (ImRaii.Disabled(objectTable[0] == null))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.MapMarkerAlt, _L("Use my position")) &&
                objectTable[0] is { } player)
            {
                step.Position = player.Position;
                step.TerritoryId = clientState.TerritoryType;
                session.Dirty = true;
            }
        }

        ImGui.SameLine();
        uint mapId = dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(step.TerritoryId)?.Map.RowId ?? 0;
        using (ImRaii.Disabled(step.Position == null || mapId == 0))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Flag, _L("Show on map")) && step.Position is { } flag)
                gameGui.OpenMapWithMapLink(step.TerritoryId, mapId, flag);
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Opens the map with a flag on this step's position."));

        bool hasPosition = step.Position != null;
        if (Genesis.Widgets.Check(_L("Position"), ref hasPosition))
        {
            step.Position = hasPosition ? Vector3.Zero : null;
            session.Dirty = true;
        }

        Tip(_L("Where the step happens; Questionable travels here first."));
        if (step.Position is { } position)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(InputWidth);
            Vector3 editablePosition = position;
            if (ImGui.InputFloat3("###PositionValue", ref editablePosition))
            {
                step.Position = editablePosition;
                session.Dirty = true;
            }
        }

        (uint[] zoneIds, string[] zoneLabels) = _zones.Value;
        uint territoryId = step.TerritoryId;
        if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Territory ID"), zoneIds, zoneLabels, step.TerritoryId,
                ref _zoneSearch, ref territoryId))
        {
            step.TerritoryId = territoryId;
            session.Dirty = true;
        }

        Tip(_L("The zone the step happens in."));
        Unlisted(zoneIds, step.TerritoryId);

        string stopDistance = Text("stop", () => step.StopDistance?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty);
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputTextWithHint(_L("Stop Distance"), _L("default"), ref stopDistance, 8, ImGuiInputTextFlags.CharsDecimal))
        {
            _texts["stop"] = stopDistance;
            step.StopDistance = float.TryParse(stopDistance, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
                                parsed > 0f
                ? parsed
                : null;
            session.Dirty = true;
        }

        Tip(_L("How close to get before the step runs, in yalms. Empty uses the default."));

        int mount = step.Mount switch { null => 0, true => 1, false => 2 };
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.Combo(_L("Mount"), ref mount, [_L("MappingTheRealm decides"), _L("Yes"), _L("No")], 3))
        {
            step.Mount = mount switch { 1 => true, 2 => false, _ => null };
            session.Dirty = true;
        }

        Tip(_L("Whether to ride on the way to this step. No also gets you off the mount at the step."));

        string comment = step.Comment ?? string.Empty;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputTextWithHint(_L("Comment"), _L("Shown in the debug overlay"), ref comment, 256))
        {
            step.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment;
            session.Dirty = true;
        }

        Tip(_L("A note for path writers; Questionable ignores it."));
    }

    private void DrawTypeFields(PathEditorSession session, QuestStep step)
    {
        bool items = ItemTypes.Contains(step.InteractionType);
        EEnemySpawnType? spawn = step.InteractionType == EInteractionType.Combat ? step.EnemySpawnType : null;
        bool itemField = items || spawn == EEnemySpawnType.AfterItemUse || step.ItemId != null;
        bool emoteField = step.InteractionType is EInteractionType.Emote or EInteractionType.CompleteQuest ||
                          spawn == EEnemySpawnType.AfterEmote || step.Emote != null;
        bool actionField = step.InteractionType == EInteractionType.Action || spawn == EEnemySpawnType.AfterAction ||
                           step.Action != null;
        if (!itemField && !emoteField && !actionField && step.InteractionType != EInteractionType.Combat)
            return;
        if (!QstWidgets.SectionHeader(_LF("{0} settings", step.InteractionType), "PathEditorTypeFields"))
            return;

        switch (step.InteractionType)
        {
            case EInteractionType.Combat:
                int spawnIndex = Array.IndexOf(SpawnTypes, step.EnemySpawnType);
                ImGui.SetNextItemWidth(InputWidth);
                if (ImGui.Combo(_L("Enemy Spawn Type"), ref spawnIndex,
                        [.. SpawnTypes.Select(x => x?.ToString() ?? _L("Not set"))], SpawnTypes.Length))
                {
                    step.EnemySpawnType = SpawnTypes[spawnIndex];
                    session.Dirty = true;
                }

                Tip(_L("When the enemies appear: after this step's interaction, item, action or emote, on entering the area, or already there."));

                string kills = Text("kills", () => string.Join(", ", step.KillEnemyDataIds));
                ImGui.SetNextItemWidth(InputWidth);
                if (ImGui.InputTextWithHint(_L("Enemy Data IDs"), "1234, 5678", ref kills, 256))
                {
                    _texts["kills"] = kills;
                    step.KillEnemyDataIds = ParseIds(kills);
                    session.Dirty = true;
                }

                Tip(_L("Base ids of the enemies to kill, separated by commas."));

                break;

            case EInteractionType.CompleteQuest:
                (ElementId?[] questIds, string[] questLabels) = _quests.Value;
                ElementId? next = step.NextQuestId;
                if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Next Quest ID"), questIds, questLabels, step.NextQuestId,
                        ref _questSearch, ref next, limit: 200))
                {
                    step.NextQuestId = next;
                    session.Dirty = true;
                }

                Tip(_L("The quest to go on with after handing this one in."));
                Unlisted(questIds, step.NextQuestId);

                break;

        }

        if (actionField)
        {
            EAction action = step.Action ?? Actions[0];
            if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Action"), Actions, ActionLabels, action, ref _actionSearch, ref action))
            {
                step.Action = action;
                session.Dirty = true;
            }
        }

        if (emoteField)
        {
            EEmote emote = step.Emote ?? EEmote.None;
            if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Emote"), Emotes, _emoteLabels.Value, emote, ref _emoteSearch, ref emote))
            {
                step.Emote = emote == EEmote.None ? null : emote;
                session.Dirty = true;
            }
        }

        if (itemField)
            DrawItem(session, step, items);
    }

    private void DrawItem(PathEditorSession session, QuestStep step, bool withCount)
    {
        (uint[] itemIds, string[] itemLabels) = _items.Value;
        uint itemId = step.ItemId ?? 0;
        if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Item ID"), itemIds, itemLabels, step.ItemId ?? 0,
                ref _itemSearch, ref itemId, limit: 100))
        {
            step.ItemId = itemId == 0 ? null : itemId;
            session.Dirty = true;
        }

        Tip(_L("The item this step uses, equips, buys or crafts."));
        Unlisted(itemIds, step.ItemId ?? 0);

        // The game clears the hovered item once the mouse is over this window.
        if (BaseItemId(gameGui.HoveredItem) is var hovered and > 0)
            _hoveredItem = hovered;
        using (ImRaii.Disabled(_hoveredItem == 0))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.HandPointer,
                    _hoveredItem == 0 ? _L("Use hovered item") : _LF("Use {0}", dataManager.ItemName(_hoveredItem)) + "###UseHoveredItem"))
            {
                step.ItemId = _hoveredItem;
                session.Dirty = true;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            QstWidgets.Tooltip(_L("Hover an item in your inventory or key items, then click here to fill in its id."));

        if (!withCount)
            return;

        int count = step.ItemCount ?? 0;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputInt(_L("Item Count"), ref count, 1, 5))
        {
            step.ItemCount = count > 0 ? count : null;
            session.Dirty = true;
        }

        Tip(_L("How many; 0 leaves it to the step type's default."));
    }

    // An id missing from the list would show as the first entry.
    private static void Unlisted<T>(T[] ids, T value)
    {
        if (value is null || Array.IndexOf(ids, value) >= 0)
            return;
        ImGui.SameLine();
        ImGui.TextColored(QstTheme.TextMuted, string.Create(CultureInfo.InvariantCulture, $"{value}"));
    }

    private static string[] EmoteLabels(IDataManager dataManager)
    {
        ExcelSheet<Emote> sheet = dataManager.GetExcelSheet<Emote>();
        return
        [
            .. Emotes.Select(x => x == EEmote.None
                ? _L("Not set")
                : sheet.GetRowOrDefault((uint)x) is { } row && row.Name.ExtractText() is { Length: > 0 } name
                    ? row.TextCommand.ValueNullable?.Command.ExtractText() is { Length: > 0 } command
                        ? $"{name} ({command})"
                        : name
                    : x.ToString()),
        ];
    }

    private static (uint[] Ids, string[] Labels) ZoneList(TerritoryData territoryData)
    {
        List<(uint Id, string Label)> zones =
        [
            (1, _L("No travel (1)")),
            .. territoryData.Names
                .OrderBy(x => x.Value, StringComparer.CurrentCulture).ThenBy(x => x.Key)
                .Select(x => (x.Key, string.Create(CultureInfo.InvariantCulture, $"{x.Value} ({x.Key})"))),
        ];
        return ([.. zones.Select(x => x.Id)], [.. zones.Select(x => x.Label)]);
    }

    private static (ElementId?[] Ids, string[] Labels) QuestList(QuestData questData)
    {
        List<IQuestInfo> quests = [.. questData.GetAll().OrderBy(x => x.Name, StringComparer.CurrentCulture)];
        return ([null, .. quests.Select(x => x.QuestId)],
            [_L("Not set"), .. quests.Select(x => $"{x.Name} ({x.QuestId})")]);
    }

    private static (uint[] Ids, string[] Labels) ItemList(IDataManager dataManager)
    {
        List<(uint Id, string Label)> items =
        [
            .. dataManager.GetExcelSheet<Item>()
                .Select(x => (x.RowId, Name: x.Name.ExtractText()))
                .Concat(dataManager.GetExcelSheet<EventItem>().Select(x => (x.RowId, Name: x.Singular.ExtractText())))
                .Where(x => x.RowId > 0 && x.Name.Length > 0)
                .OrderBy(x => x.Name, StringComparer.CurrentCulture)
                .Select(x => (x.RowId, string.Create(CultureInfo.InvariantCulture, $"{x.Name} ({x.RowId})"))),
        ];
        return ([0, .. items.Select(x => x.Id)], [_L("Not set"), .. items.Select(x => x.Label)]);
    }

    // HQ items hover as id + 1000000, collectables as id + 500000; key items keep their own id.
    internal static uint BaseItemId(ulong hovered) => hovered switch
    {
        >= 2_000_000 => (uint)hovered,
        >= 1_000_000 => (uint)(hovered - 1_000_000),
        >= 500_000 => (uint)(hovered - 500_000),
        _ => (uint)hovered,
    };

    private void DrawFlags(PathEditorSession session, QuestStep step)
    {
        if (!QstWidgets.SectionHeader(_L("Quest flags"), "PathEditorFlags", defaultOpen: false))
            return;

        ImGui.TextColored(QstTheme.TextMuted, _L("The quest's variables once this step is done (CompletionQuestVariablesFlags)."));
        QuestProgressInfo? progress = session.QuestId is { } questId ? gameState.GetQuestProgressInfo(questId) : null;
        using (ImRaii.Disabled(progress == null))
        {
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Download, _L("Use the quest's current values")) &&
                progress != null)
            {
                step.CompletionQuestVariablesFlags = FlagsFrom(progress.Variables);
                session.Dirty = true;
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled) && progress == null)
            QstWidgets.Tooltip(_L("The quest has to be accepted."));

        List<QuestWorkValue?> flags = [.. step.CompletionQuestVariablesFlags];
        while (flags.Count < 6)
            flags.Add(null);

        float small = 40 * ImGuiHelpers.GlobalScale;
        for (int i = 0; i < 6; i++)
        {
            using ImRaii.IdDisposable id = ImRaii.PushId(i);
            QuestWorkValue? flag = flags[i];
            ImGui.TextUnformatted(string.Create(CultureInfo.InvariantCulture, $"{i + 1}"));
            ImGui.SameLine();
            string high = flag?.High?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ImGui.SetNextItemWidth(small);
            bool changed = ImGui.InputTextWithHint("##High", "H", ref high, 2, ImGuiInputTextFlags.CharsDecimal);
            ImGui.SameLine();
            string low = flag?.Low?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ImGui.SetNextItemWidth(small);
            changed |= ImGui.InputTextWithHint("##Low", "L", ref low, 2, ImGuiInputTextFlags.CharsDecimal);
            ImGui.SameLine();
            int mode = Array.IndexOf(Modes, flag?.Mode ?? EQuestWorkMode.Bitwise);
            ImGui.SetNextItemWidth(small * 2.5f);
            changed |= ImGui.Combo("##Mode", ref mode, ModeLabels, ModeLabels.Length);
            if (!changed)
                continue;

            flags[i] = Flag(Nibble(high), Nibble(low), Modes[mode]);
            step.CompletionQuestVariablesFlags = flags.TrueForAll(x => x == null) ? [] : flags;
            session.Dirty = true;
        }
    }

    private void DrawDialogue(PathEditorSession session, QuestStep step)
    {
        if (!QstWidgets.SectionHeader(_L("Dialogue choices"), "PathEditorDialogue", count: step.DialogueChoices.Count,
                defaultOpen: false))
            return;

        for (int i = 0; i < step.DialogueChoices.Count; i++)
        {
            using ImRaii.IdDisposable id = ImRaii.PushId(i);
            DialogueChoice choice = step.DialogueChoices[i];
            int type = Math.Max(0, Array.IndexOf(ChoiceTypes, choice.Type));
            ImGui.SetNextItemWidth(80 * ImGuiHelpers.GlobalScale);
            if (ImGui.Combo("##Type", ref type, ChoiceTypeLabels, ChoiceTypeLabels.Length))
            {
                choice.Type = ChoiceTypes[type];
                session.Dirty = true;
            }

            ImGui.SameLine();
            string prompt = Reference(choice.Prompt);
            ImGui.SetNextItemWidth(InputWidth * 0.8f);
            if (ImGui.InputTextWithHint("##Prompt", _L("Prompt"), ref prompt, 128))
            {
                choice.Prompt = Reference(prompt, choice.Prompt);
                session.Dirty = true;
            }

            ImGui.SameLine();
            if (choice.Type == EDialogChoiceType.YesNo)
            {
                bool yes = choice.Yes;
                if (Genesis.Widgets.Check(_L("Yes"), ref yes))
                {
                    choice.Yes = yes;
                    session.Dirty = true;
                }
            }
            else
            {
                string answer = Reference(choice.Answer);
                ImGui.SetNextItemWidth(InputWidth * 0.8f);
                if (ImGui.InputTextWithHint("##Answer", _L("Answer"), ref answer, 128))
                {
                    choice.Answer = Reference(answer, choice.Answer);
                    session.Dirty = true;
                }
            }

            ImGui.SameLine();
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Trash, QstTheme.DangerButton))
            {
                step.DialogueChoices.RemoveAt(i);
                session.Dirty = true;
                return;
            }
        }

        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Plus, _L("Add choice")))
        {
            step.DialogueChoices.Add(new DialogueChoice { Type = EDialogChoiceType.List });
            session.Dirty = true;
        }

        if (session.QuestId is not { } questId)
            return;

        if (_dialogueFor != questId)
        {
            _dialogueFor = questId;
            try
            {
                _dialogue = DialogueChoiceHandler.QuestDialogue(dataManager, questId);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Couldn't read the dialogue of {QuestId}", questId);
                _dialogue = [];
            }
        }

        if (_dialogue.Count == 0)
            return;

        List<DialogueOption> options = Sorted(_dialogue, DialogueChoiceHandler.LastUnansweredPrompt);

        ImGui.SameLine();
        ImGui.SetNextItemWidth(InputWidth);
        using var combo = ImRaii.Combo("##FromQuest", _L("Add from this quest's dialogue"),
            ImGuiComboFlags.HeightLarge);
        if (!combo)
            return;

        for (int i = 0; i < options.Count; i++)
        {
            DialogueOption option = options[i];
            string label = option.Answer == null
                ? $"{option.PromptText} ({option.AnswerText})"
                : $"{option.PromptText} → {option.AnswerText}";
            if (!ImGui.Selectable($"{label}##Option{i}"))
                continue;

            step.DialogueChoices.Add(new DialogueChoice
            {
                Type = option.Answer == null ? EDialogChoiceType.YesNo : EDialogChoiceType.List,
                Prompt = ExcelRef.FromKey(option.Prompt),
                Answer = option.Answer is { } answer ? ExcelRef.FromKey(answer) : null,
                Yes = option.Yes,
            });
            session.Dirty = true;
        }
    }

    private void DrawJson(PathEditorSession session, QuestStep step)
    {
        if (!QstWidgets.SectionHeader(_L("Step JSON"), "StepJson"))
            return;

        string json;
        try
        {
            json = session.HasPendingJson ? session.PendingJson! : QuestPathJson.WriteStep(step);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            ImGui.TextColored(QstTheme.Danger, e.Message);
            return;
        }

        if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Copy))
            ImGui.SetClipboardText(json);
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Copy this step as JSON"));

        if (session.HasPendingJson)
        {
            ImGui.SameLine();
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Check, _L("Apply"), QstTheme.SuccessButton))
                session.ApplyJson(schema.CheckStep);
            ImGui.SameLine();
            if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Undo, _L("Revert")))
                session.RevertJson();
            ImGui.SameLine();
            ImGui.TextColored(QstTheme.Amber, _L("Apply or revert the JSON to use the form again."));
        }

        foreach (string error in session.JsonErrors)
            ImGui.TextColored(QstTheme.Danger, error);

        using (ImRaii.PushFont(UiBuilder.MonoFont))
        {
            if (ImGui.InputTextMultiline("##StepJson", ref json, 16384, new Vector2(-1, 220 * ImGuiHelpers.GlobalScale)))
                session.EditJson(step, json);
        }
    }

    private void DrawValidationHints(PathEditorSession session, QuestStep step)
    {
        foreach ((Vector4 color, string text) in Problems(session, step))
            ImGui.TextColored(color, text);
    }

    internal List<(Vector4 Color, string Text)> Problems(PathEditorSession session, QuestStep step) =>
        Problems(step, session.Info?.AlliedSociety ?? EAlliedSociety.None, shopData.IsSoldForGil);

    internal static List<(Vector4 Color, string Text)> Problems(QuestStep step,
        EAlliedSociety society = EAlliedSociety.None, Func<uint, bool>? soldForGil = null)
    {
        List<(Vector4, string)> problems = [];
        if (step.DataId == null
            && step.InteractionType is EInteractionType.Interact or EInteractionType.AcceptQuest
                or EInteractionType.CompleteQuest or EInteractionType.AttuneAetheryte)
            problems.Add((QstTheme.Amber, _L("This interaction type usually needs a Data ID.")));

        if (step.Position == null
            && step.InteractionType is EInteractionType.WalkTo or EInteractionType.Jump)
            problems.Add((QstTheme.Amber, _L("This interaction type usually needs a Position.")));

        if (step.TerritoryId == 0)
            problems.Add((QstTheme.Danger, _L("Territory ID is not set.")));

        if (step.InteractionType == EInteractionType.Craft && (step.ItemId == null || step.ItemCount is null or <= 0))
            problems.Add((QstTheme.Danger, _L("Craft needs an item and a count.")));

        SkipStepConditions? skip = step.SkipConditions?.StepIf;
        if (skip?.Item != null && step.ItemId == null)
            problems.Add((QstTheme.Amber, _L("The item skip does nothing on a step without an item.")));
        else if (skip?.Item is { NotInInventory: false } && society != EAlliedSociety.Ixal &&
                 step.InteractionType is EInteractionType.Craft or EInteractionType.PurchaseItem)
            problems.Add((QstTheme.Amber, _L("The item skip isn't needed: Questionable skips this step when you have the items.")));

        if (step.InteractionType == EInteractionType.AttuneAetheryte && skip?.AetheryteUnlocked != null &&
            skip.AetheryteUnlocked == step.Aetheryte)
            problems.Add((QstTheme.Amber, _L("The aetheryte skip isn't needed: Questionable skips attuning when it's already attuned.")));

        if (step is { InteractionType: EInteractionType.PurchaseItem, ItemId: { } itemId } &&
!string.Equals(step.PurchaseMenu?.ExcelSheet, "SpecialShop", StringComparison.Ordinal) && soldForGil?.Invoke(itemId) == true &&
            (step.DataId != null || step.Position != null || step.PurchaseMenu != null))
            problems.Add((QstTheme.Amber, _L("Data ID, Position and Shop aren't needed: Knightshopper buys gil items on its own.")));
        return problems;
    }

    private static void DrawActions(PathEditorSession session)
    {
        QuestSequence? sequence = session.SelectedSequence;
        QuestStep? step = session.SelectedStep;
        if (sequence == null || step == null)
            return;

        ImGui.Spacing();
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Copy, _L("Duplicate")))
        {
            sequence.Steps.Insert(session.SelectedStepIndex + 1, Clone(step));
            session.SelectedStepIndex++;
            session.Dirty = true;
        }

        ImGui.SameLine();
        if (ImGuiComponentsLocal.CtrlIconButtonWithText(FontAwesomeIcon.Trash, _L("Delete Step"), _L("Hold CTRL to delete this step."),
                QstTheme.DangerButton))
        {
            sequence.Steps.RemoveAt(session.SelectedStepIndex);
            session.SelectedStepIndex = Math.Max(0, session.SelectedStepIndex - 1);
            session.Dirty = true;
        }
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(text);
    }

    internal string ObjectName(uint dataId)
    {
        if (!_names.TryGetValue(dataId, out string? name))
            _names[dataId] = name = dataId >= 2_000_000
                ? dataManager.GetExcelSheet<EObjName>().GetRowOrDefault(dataId)?.Singular.ExtractText() ?? string.Empty
                : dataManager.GetExcelSheet<ENpcResident>().GetRowOrDefault(dataId)?.Singular.ExtractText() ?? string.Empty;
        return name;
    }

    internal string StepLabel(int index, QuestStep step) =>
        step.DataId is { } dataId && ObjectName(dataId) is { Length: > 0 } name
            ? string.Create(CultureInfo.InvariantCulture, $"{index}: {step.InteractionType} · {name}")
            : string.Create(CultureInfo.InvariantCulture, $"{index}: {step.InteractionType}");

    internal static string TypeHelp(EInteractionType type) => type switch
    {
        EInteractionType.Interact => _L("Talks to or uses the target (Data ID)."),
        EInteractionType.WalkTo => _L("Travels to the position."),
        EInteractionType.AttuneAethernetShard => _L("Attunes to the aethernet shard."),
        EInteractionType.AttuneAetheryte => _L("Attunes to the aetheryte."),
        EInteractionType.RegisterFreeOrFavoredAetheryte => _L("Makes the aetheryte a free or favored destination."),
        EInteractionType.AttuneAetherCurrent => _L("Attunes to the aether current."),
        EInteractionType.Combat => _L("Fights the enemies; the spawn type says when they appear."),
        EInteractionType.UseItem => _L("Uses the item, on the target if a Data ID is set."),
        EInteractionType.EquipItem => _L("Equips the item."),
        EInteractionType.UnequipItem => _L("Takes the item off."),
        EInteractionType.PurchaseItem => _L("Buys the item."),
        EInteractionType.EquipRecommended => _L("Equips the recommended gear."),
        EInteractionType.Say => _L("Says a line in chat."),
        EInteractionType.Emote => _L("Does the emote, at the target if a Data ID is set."),
        EInteractionType.Action => _L("Uses the action, on the target if a Data ID is set."),
        EInteractionType.StatusOff => _L("Removes a status from you."),
        EInteractionType.WaitForObjectAtPosition => _L("Waits until the object is at the position."),
        EInteractionType.WaitForNpcAtPosition => _L("Follows the NPC (Data ID) until it reaches the position."),
        EInteractionType.WaitForManualProgress => _L("Stops for the player to do this part by hand."),
        EInteractionType.Duty => _L("Runs the duty with AutoDuty."),
        EInteractionType.SinglePlayerDuty => _L("Starts the solo duty (quest battle)."),
        EInteractionType.Jump => _L("Jumps from the position to the jump destination."),
        EInteractionType.Dive => _L("Dives underwater."),
        EInteractionType.Craft => _L("Crafts the item with Artisan."),
        EInteractionType.Gather => _L("Gathers the items with Gather & Chill."),
        EInteractionType.Snipe => _L("A snipe point; Questionable completes it."),
        EInteractionType.CreateGearset => _L("Creates a gear set for the current job."),
        EInteractionType.UpdateGearset => _L("Updates the current job's gear set."),
        EInteractionType.SwitchClass => _L("Switches class or job."),
        EInteractionType.UnlockTaxiStand => _L("Unlocks the chocobo porter at the target."),
        EInteractionType.Instruction => _L("Shows instructions; the player does this part by hand."),
        EInteractionType.AcceptQuest => _L("Picks up the quest from the target."),
        EInteractionType.CompleteQuest => _L("Hands in the quest at the target."),
        EInteractionType.Fish => _L("Catches the fish with Feesh."),
        EInteractionType.CleanUpOtherQuests => _L("Switches to the next open priority quest."),
        EInteractionType.FillGauge => _L("Fills the Beastmaster gauges."),
        EInteractionType.AssignBattlehorn => _L("Puts the pet on a battlehorn."),
        EInteractionType.Capture => _L("Catches the pet for the Master's Bestiary."),
        _ => _L("Only travels; nothing is done at the position."),
    };

    private string Text(string key, Func<string> initial)
    {
        if (!_texts.TryGetValue(key, out string? text))
            _texts[key] = text = initial();
        return text;
    }

    internal static List<uint> ParseIds(string text) =>
    [
        .. text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(x => uint.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out uint id) ? id : (uint?)null)
            .OfType<uint>(),
    ];

    internal static List<QuestWorkValue?> FlagsFrom(IReadOnlyList<byte> variables) =>
        variables.All(x => x == 0) ? [] : [.. variables.Select(x => Flag(NonZero(x >> 4), NonZero(x & 0xF), EQuestWorkMode.Bitwise))];

    private static QuestWorkValue? Flag(byte? high, byte? low, EQuestWorkMode mode) =>
        high == null && low == null ? null : new QuestWorkValue(high, low, mode);

    private static byte? NonZero(int nibble) => nibble == 0 ? null : (byte)nibble;

    private static byte? Nibble(string text) =>
        byte.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out byte value) && value <= 15 ? value : null;

    internal static List<DialogueOption> Sorted(List<DialogueOption> options, string? lastPrompt) =>
        [.. options.OrderByDescending(x => lastPrompt != null && GameStringComparison.AreEqual(x.PromptText, lastPrompt))];

    private static string Reference(ExcelRef? reference) => reference?.Type switch
    {
        ExcelRef.EType.Key => reference.AsKey(),
        ExcelRef.EType.RowId => reference.AsRowId().ToString(CultureInfo.InvariantCulture),
        ExcelRef.EType.RawString => reference.AsRawString(),
        _ => string.Empty,
    };

    private static ExcelRef? Reference(string text, ExcelRef? previous)
    {
        if (text.Length == 0)
            return null;
        if (previous?.Type == ExcelRef.EType.RawString)
            return ExcelRef.FromSheetValue(text);
        return uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint rowId)
            ? ExcelRef.FromRowId(rowId)
            : ExcelRef.FromKey(text);
    }

    private static QuestStep Clone(QuestStep step)
    {
        return JsonSerializer.SerializeToNode(step, JsonOptions.Default)!.Deserialize<QuestStep>()!;
    }
}
