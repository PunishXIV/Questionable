using System.Text.Json;
using Dalamud.Interface.Utility;
using DialogueOption = Questionable.Controller.GameUi.DialogueChoiceHandler.DialogueOption;

namespace Questionable.Windows.PathEditorComponents;

[RegisterSingleton]
internal sealed class StepFormComponent(
    JsonSchemaValidator schema,
    IQuestGameState gameState,
    IDataManager dataManager,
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
    private static readonly EEmote[] Emotes = [.. Enum.GetValues<EEmote>().Where(x => x != EEmote.None)];
    private static readonly string[] EmoteLabels = [.. Emotes.Select(x => x.ToString())];
    private static readonly EQuestWorkMode[] Modes = Enum.GetValues<EQuestWorkMode>();
    private static readonly string[] ModeLabels = [.. Modes.Select(x => x.ToString())];
    private static readonly EDialogChoiceType[] ChoiceTypes = [EDialogChoiceType.YesNo, EDialogChoiceType.List];
    private static readonly string[] ChoiceTypeLabels = [.. ChoiceTypes.Select(x => x.ToString())];

    private string _interactionTypeSearch = string.Empty;
    private string _actionSearch = string.Empty;
    private string _emoteSearch = string.Empty;
    // Typed text that doesn't parse yet (a trailing comma, half an id) would be lost if redrawn from the step.
    private readonly Dictionary<string, string> _texts = [];
    private QuestStep? _textsFor;
    private List<DialogueOption> _dialogue = [];
    private ElementId? _dialogueFor;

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
            DrawValidationHints(step);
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

        string dataId = step.DataId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputText(_L("Data ID"), ref dataId, 12, ImGuiInputTextFlags.CharsDecimal))
        {
            step.DataId = uint.TryParse(dataId, out uint parsedDataId) ? parsedDataId : null;
            session.Dirty = true;
        }

        bool hasPosition = step.Position != null;
        if (ImGui.Checkbox($"{_L("Position")}###HasPosition", ref hasPosition))
        {
            step.Position = hasPosition ? Vector3.Zero : null;
            session.Dirty = true;
        }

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

        string territoryId = step.TerritoryId.ToString(CultureInfo.InvariantCulture);
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputText(_L("Territory ID"), ref territoryId, 8, ImGuiInputTextFlags.CharsDecimal)
            && uint.TryParse(territoryId, out uint parsedTerritoryId))
        {
            step.TerritoryId = parsedTerritoryId;
            session.Dirty = true;
        }

        float stopDistance = step.StopDistance ?? 0f;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputFloat(_L("Stop Distance"), ref stopDistance, 0.1f, 1f, "%.2f"))
        {
            step.StopDistance = stopDistance > 0f ? stopDistance : null;
            session.Dirty = true;
        }

        int mount = step.Mount switch { null => 0, true => 1, false => 2 };
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.Combo(_L("Mount"), ref mount, [_L("MappingTheRealm decides"), _L("Yes"), _L("No")], 3))
        {
            step.Mount = mount switch { 1 => true, 2 => false, _ => null };
            session.Dirty = true;
        }

        string comment = step.Comment ?? string.Empty;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputTextWithHint(_L("Comment"), _L("Shown in the debug overlay"), ref comment, 256))
        {
            step.Comment = string.IsNullOrWhiteSpace(comment) ? null : comment;
            session.Dirty = true;
        }
    }

    private void DrawTypeFields(PathEditorSession session, QuestStep step)
    {
        bool items = ItemTypes.Contains(step.InteractionType);
        if (!items && step.InteractionType is not (EInteractionType.Combat or EInteractionType.CompleteQuest
                or EInteractionType.Action or EInteractionType.Emote))
            return;
        if (!QstWidgets.SectionHeader(_LF("{0} settings", step.InteractionType), "PathEditorTypeFields"))
            return;

        switch (step.InteractionType)
        {
            case EInteractionType.Combat:
                int spawn = Array.IndexOf(SpawnTypes, step.EnemySpawnType);
                ImGui.SetNextItemWidth(InputWidth);
                if (ImGui.Combo(_L("Enemy Spawn Type"), ref spawn,
                        [.. SpawnTypes.Select(x => x?.ToString() ?? _L("Not set"))], SpawnTypes.Length))
                {
                    step.EnemySpawnType = SpawnTypes[spawn];
                    session.Dirty = true;
                }

                string kills = Text("kills", () => string.Join(", ", step.KillEnemyDataIds));
                ImGui.SetNextItemWidth(InputWidth);
                if (ImGui.InputTextWithHint(_L("Enemy Data IDs"), "1234, 5678", ref kills, 256))
                {
                    _texts["kills"] = kills;
                    step.KillEnemyDataIds = ParseIds(kills);
                    session.Dirty = true;
                }

                break;

            case EInteractionType.CompleteQuest:
                string next = Text("next", () => step.NextQuestId?.ToString() ?? string.Empty);
                ImGui.SetNextItemWidth(InputWidth);
                if (ImGui.InputText(_L("Next Quest ID"), ref next, 16))
                {
                    _texts["next"] = next;
                    step.NextQuestId = ElementId.TryFromString(next, out ElementId? nextId) ? nextId : null;
                    session.Dirty = true;
                }

                break;

            case EInteractionType.Action:
                EAction action = step.Action ?? Actions[0];
                if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Action"), Actions, ActionLabels, action, ref _actionSearch, ref action))
                {
                    step.Action = action;
                    session.Dirty = true;
                }

                break;

            case EInteractionType.Emote:
                EEmote emote = step.Emote ?? Emotes[0];
                if (ImGuiComponentsLocal.DrawSearchableCombo(_L("Emote"), Emotes, EmoteLabels, emote, ref _emoteSearch, ref emote))
                {
                    step.Emote = emote;
                    session.Dirty = true;
                }

                break;
        }

        if (!items)
            return;

        string itemId = step.ItemId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputText(_L("Item ID"), ref itemId, 12, ImGuiInputTextFlags.CharsDecimal))
        {
            step.ItemId = uint.TryParse(itemId, out uint parsedItemId) ? parsedItemId : null;
            session.Dirty = true;
        }

        int count = step.ItemCount ?? 0;
        ImGui.SetNextItemWidth(InputWidth);
        if (ImGui.InputInt(_L("Item Count"), ref count, 1, 5))
        {
            step.ItemCount = count > 0 ? count : null;
            session.Dirty = true;
        }
    }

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
            step.CompletionQuestVariablesFlags = flags.All(x => x == null) ? [] : flags;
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
                if (ImGui.Checkbox(_L("Yes"), ref yes))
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
            if (ImGuiComponentsLocal.IconButton(FontAwesomeIcon.Trash, QstTheme.Danger))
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

    private static void DrawValidationHints(QuestStep step)
    {
        if (step.DataId == null
            && step.InteractionType is EInteractionType.Interact or EInteractionType.AcceptQuest
                or EInteractionType.CompleteQuest or EInteractionType.AttuneAetheryte)
            Hint(QstTheme.Amber, _L("This interaction type usually needs a Data ID."));

        if (step.Position == null
            && step.InteractionType is EInteractionType.WalkTo or EInteractionType.Jump)
            Hint(QstTheme.Amber, _L("This interaction type usually needs a Position."));

        if (step.TerritoryId == 0)
            Hint(QstTheme.Danger, _L("Territory ID is not set."));
    }

    private static void Hint(Vector4 color, string text)
    {
        ImGui.TextColored(color, text);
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
        if (ImGuiComponentsLocal.IconButtonWithText(FontAwesomeIcon.Trash, _L("Delete Step"), QstTheme.Danger))
        {
            sequence.Steps.RemoveAt(session.SelectedStepIndex);
            session.SelectedStepIndex = Math.Max(0, session.SelectedStepIndex - 1);
            session.Dirty = true;
        }
    }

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
