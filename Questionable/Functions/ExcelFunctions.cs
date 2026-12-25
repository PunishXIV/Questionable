using Dalamud.Utility;
using Lumina.Excel.Exceptions;
using Lumina.Excel.Sheets;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
using GimmickYesNo = Lumina.Excel.Sheets.GimmickYesNo;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Functions;

[RegisterSingleton]
internal sealed class ExcelFunctions(IDataManager dataManager, ISeStringEvaluator seStringEvaluator, ILogger<ExcelFunctions> logger)
{
    private readonly IDataManager _dataManager = dataManager;
    private readonly ILogger<ExcelFunctions> _logger = logger;

    public StringOrRegex GetDialogueText(Quest? currentQuest, string? excelSheetName, string key, bool isRegex)
    {
        ReadOnlySeString? seString = GetRawDialogueText(currentQuest, excelSheetName, key);
        if (seString == null)
        {
            _logger.LogWarning("Could not find dialogue text for key '{Key}' in sheet '{Sheet}'", key, excelSheetName);
            return new(string.Empty);
        }

        if (isRegex)
            return new(seString.Value.ToRegex());

        return new(Render(seString.Value, x => seStringEvaluator.Evaluate(x).ExtractText()));
    }

    internal static string Render(ReadOnlySeString text, Func<ReadOnlySeString, string> evaluate) =>
        HasGameMacros(text) ? evaluate(text) : text.WithMacrosReplaced();

    internal static bool HasGameMacros(ReadOnlySeString text) =>
        text.Any(x => x.Type == ReadOnlySePayloadType.Macro &&
                      x.MacroCode is not (MacroCode.NewLine or MacroCode.NonBreakingSpace or MacroCode.Hyphen or MacroCode.SoftHyphen));

    private string? QuestSheetName(Quest quest) =>
        _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault((uint)quest.Id.Value + 0x10000) is { } row
            ? string.Create(CultureInfo.InvariantCulture, $"quest/{(quest.Id.Value / 100):000}/{row.Id}")
            : null;

    public IEnumerable<string> GetQuestTexts(Quest quest) =>
        quest.Id is QuestId && QuestSheetName(quest) is { } name
            ? _dataManager.GetExcelSheet<QuestDialogueText>(name: name).Select(x => x.Value).OrderBy(HasGameMacros)
                .Select(x => Render(x, y => seStringEvaluator.Evaluate(y).ExtractText()))
            : [];

    public ReadOnlySeString? GetRawDialogueText(Quest? currentQuest, string? excelSheetName, string key)
    {
        if (currentQuest != null && excelSheetName == null)
        {
            excelSheetName = QuestSheetName(currentQuest);
            if (excelSheetName == null)
            {
                _logger.LogError("Could not find quest row for {QuestId}", currentQuest.Id);
                return null;
            }
        }

        ArgumentNullException.ThrowIfNull(excelSheetName);
        try
        {
            ExcelSheet<QuestDialogueText> excelSheet = _dataManager.GetExcelSheet<QuestDialogueText>(name: excelSheetName);
            return excelSheet.Cast<QuestDialogueText?>()
                .FirstOrDefault(x => x!.Value.Key == key)?.Value;
        }
        catch (SheetNotFoundException e)
        {
            throw new SheetNotFoundException($"Sheet '{excelSheetName}' not found", nameof(excelSheetName), e);
        }
    }

    public StringOrRegex GetDialogueTextByRowId(string? excelSheet, uint rowId, bool isRegex)
    {
        ReadOnlySeString? seString = GetRawDialogueByRowId(excelSheet, rowId);
        if (isRegex)
            return new(seString?.ToRegex());

        return new(seString?.ToDalamudString().ToString());
    }

    public ReadOnlySeString? GetRawDialogueByRowId(string? excelSheet, uint rowId)
    {
        if (excelSheet?.StartsWith("quest/", StringComparison.Ordinal) == true || excelSheet?.StartsWith("custom/", StringComparison.Ordinal) == true ||
            excelSheet?.StartsWith("cut_scene/", StringComparison.Ordinal) == true || excelSheet?.StartsWith("dungeon/", StringComparison.Ordinal) == true)
        {
            try
            {
                ExcelSheet<QuestDialogueText>? dialogueSheet = _dataManager.GetExcelSheet<QuestDialogueText>(name: excelSheet);
                return dialogueSheet?.GetRowOrDefault(rowId)?.Value;
            }
            catch (SheetNotFoundException e)
            {
                _logger.LogError(e, "Could not find dialogue sheet '{Sheet}'", excelSheet);
                return null;
            }
        }

        if (string.Equals(excelSheet, "GimmickYesNo", StringComparison.Ordinal))
        {
            GimmickYesNo? row = _dataManager.GetExcelSheet<GimmickYesNo>().GetRowOrDefault(rowId);
            return row?.YesButton;
        }
        if (string.Equals(excelSheet, "Warp", StringComparison.Ordinal))
        {
            Warp? row = _dataManager.GetExcelSheet<Warp>().GetRowOrDefault(rowId);
            return row?.Name;
        }
        if (string.Equals(excelSheet, "Addon", StringComparison.Ordinal))
        {
            Addon? row = _dataManager.GetExcelSheet<Addon>().GetRowOrDefault(rowId);
            return row?.Text;
        }
        if (string.Equals(excelSheet, "EventPathMove", StringComparison.Ordinal))
        {
            EventPathMove? row = _dataManager.GetExcelSheet<EventPathMove>().GetRowOrDefault(rowId);
            return row?.Unknown0;
        }
        if (string.Equals(excelSheet, "GilShop", StringComparison.Ordinal))
        {
            GilShop? row = _dataManager.GetExcelSheet<GilShop>().GetRowOrDefault(rowId);
            return row?.Name;
        }
        if (string.Equals(excelSheet, "ContentTalk", StringComparison.Ordinal))
        {
            ContentTalk? row = _dataManager.GetExcelSheet<ContentTalk>().GetRowOrDefault(rowId);
            return row?.Text;
        }
        if (string.Equals(excelSheet, "SpecialShop", StringComparison.Ordinal))
        {
            SpecialShop? row = _dataManager.GetExcelSheet<SpecialShop>().GetRowOrDefault(rowId);
            return row?.Name;
        }

        throw new ArgumentOutOfRangeException(nameof(excelSheet), $"Unsupported excel sheet {excelSheet}");
    }
}
