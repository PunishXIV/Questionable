using System.Text.RegularExpressions;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;
namespace Questionable.Data;

internal static class DataManagerExtensions
{
    public static string ItemName(this IDataManager dataManager, uint itemId)
    {
        string? name = itemId >= 2_000_000
            ? dataManager.GetExcelSheet<Lumina.Excel.Sheets.EventItem>().GetRowOrDefault(itemId)?.Singular.ExtractText()
            : dataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId)?.Name.ExtractText();
        return string.IsNullOrEmpty(name) ? itemId.ToString(CultureInfo.InvariantCulture) : name;
    }

    public static int ItemCastSeconds(this IDataManager dataManager, uint itemId) => itemId >= 2_000_000
        ? dataManager.GetExcelSheet<Lumina.Excel.Sheets.EventItem>().GetRowOrDefault(itemId)?.CastTime ?? 0
        : dataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(itemId)?.CastTimeSeconds ?? 0;

    public static ReadOnlySeString? GetSeString<T>(this IDataManager dataManager, uint rowId, Func<T, ReadOnlySeString?> mapper)
    where T : struct, IExcelRow<T>
    {
        ArgumentNullException.ThrowIfNull(dataManager);
        ArgumentNullException.ThrowIfNull(mapper);

        T? row = dataManager.GetExcelSheet<T>().GetRowOrDefault(rowId);
        if (row == null)
            return null;

        return mapper(row.Value);
    }

    public static string? GetString<T>(this IDataManager dataManager, uint rowId, Func<T, ReadOnlySeString?> mapper,
        IPluginLog? pluginLog = null)
    where T : struct, IExcelRow<T>
    {
        string? text = dataManager.GetSeString(rowId, mapper)?.WithMacrosReplaced();

        pluginLog?.Verbose($"{typeof(T).Name}.{rowId} => {text}");
        return text;
    }

    public static Regex? GetRegex<T>(this IDataManager dataManager, uint rowId, Func<T, ReadOnlySeString?> mapper,
        IPluginLog? pluginLog = null)
    where T : struct, IExcelRow<T>
    {
        ReadOnlySeString? text = dataManager.GetSeString(rowId, mapper);
        if (text == null)
            return null;

        Regex regex = text.Value.ToRegex();
        pluginLog?.Verbose($"{typeof(T).Name}.{rowId} => /{regex}/");
        return regex;
    }

    public static Regex ToRegex(this ReadOnlySeString text)
    {
        return new(string.Join("", text.Select(payload =>
        {
            if (payload.Type == ReadOnlySePayloadType.Text)
                return Regex.Escape(payload.ToString());

            return "(.*)";
            // Game-filled lists arrive with real line breaks (Addon 4609).
        })), RegexOptions.CultureInvariant | RegexOptions.Singleline, matchTimeout: TimeSpan.FromMilliseconds(1000));
    }

    public static string WithMacrosReplaced(this ReadOnlySeString text)
    {
        return string.Join("", text.Select(payload =>
        {
            return payload.Type switch
            {
                ReadOnlySePayloadType.Text => payload.ToString(),
                ReadOnlySePayloadType.Macro => payload.MacroCode switch
                {
                    MacroCode.NewLine => "",
                    MacroCode.NonBreakingSpace => " ",
                    MacroCode.Hyphen => "-",
                    MacroCode.SoftHyphen => "",
                    var _ => payload.ToString(),
                },
                var _ => payload.ToString(),
            };
        }));
    }
}