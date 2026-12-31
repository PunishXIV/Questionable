using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Shared;

namespace Questionable.Windows.QuestComponents;

[RegisterSingleton]
internal sealed class ReliquaryComponent(ReliquaryIpc reliquary, StageTargets stageTargets, IDataManager dataManager, IChatGui chatGui,
    ILogger<ReliquaryComponent> logger)
{
    private const long AskAgainMs = 2000;
    private (QuestId Id, byte Sequence)? _asked;
    private long _askedAt;
    private uint[]? _missing;

    public void Draw(QuestController.QuestProgress progress, System.Action stop)
    {
        if (progress.Quest.Id is not QuestId questId)
            return;

        if (_asked != (questId, progress.Sequence) || Environment.TickCount64 - _askedAt >= AskAgainMs)
        {
            _asked = (questId, progress.Sequence);
            _askedAt = Environment.TickCount64;
            _missing = Missing(questId, progress) is { } missing && reliquary.CanContinue(questId, missing) ? missing : null;
        }

        if (_missing == null)
            return;

        bool clicked = ImGui.Button(_L("Continue with Reliquary"));
        if (ImGui.IsItemHovered())
            QstWidgets.Tooltip(_L("Stops Questionable. Reliquary then gets what this relic needs and does its quests."));
        if (!clicked)
            return;

        logger.LogInformation("Handing {QuestId} to Reliquary, missing: {Missing}", questId, string.Join(", ", _missing));
        stop();
        if (!reliquary.Continue(questId, _missing))
            chatGui.PrintError(_L("Reliquary didn't start. Open it to see what this relic needs."), CommandHandler.MessageTag, CommandHandler.TagColor);
        _asked = null;
    }

    private uint[]? Missing(QuestId questId, QuestController.QuestProgress progress)
    {
        if (progress.FindSequence() is { } sequence && MissingItems(sequence.Steps, x => Inventory.Count(x)) is { } missing)
            return missing;

        var materia = dataManager.GetExcelSheet<Materia>();
        uint[] toMeld =
        [
            .. stageTargets.MeldsFor(questId.Value, progress.Sequence)
                .SelectMany(x => Meld.MissingFor(Meld.WishFor(x, materia, dataManager.GetExcelSheet<Item>().GetRow(x.ItemId).LevelItem.RowId), materia))
                .Select(x => x.ItemId).Where(x => x != 0),
        ];
        return toMeld.Length > 0 ? toMeld : null;
    }

    // Empty: a step waits on the player without naming an item. Null: nothing is missing.
    internal static uint[]? MissingItems(IEnumerable<QuestStep> steps, Func<uint, int> owned)
    {
        List<QuestStep> manual = [.. steps.Where(x => x.InteractionType is EInteractionType.Instruction or EInteractionType.WaitForManualProgress)];
        if (manual.Exists(x => x.ItemId == null))
            return [];

        uint[] missing = [.. manual.Where(x => owned(x.ItemId!.Value) < (x.ItemCount ?? 1)).Select(x => x.ItemId!.Value).Distinct()];
        return missing.Length > 0 ? missing : null;
    }
}
