using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Newtonsoft.Json.Linq;

namespace Questionable.Utils;

internal static class TroubleshootingReport
{
    private const int MaxLineLength = 400;

    internal static readonly TimeSpan FailureAge = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions SummaryJson = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    internal sealed record Input
    {
        public string Header { get; init; } = "";
        public Summary Summary { get; init; } = new();
        public IReadOnlyList<string> Facts { get; init; } = [];
        public IReadOnlyList<string> Tasks { get; init; } = [];
        public string? StepJson { get; init; }
        public IReadOnlyList<string> Settings { get; init; } = [];
        public IReadOnlyList<RecentLog.Entry> Log { get; init; } = [];
        public IReadOnlyList<string> PrivateTexts { get; init; } = [];
        public DateTime NowUtc { get; init; }
    }

    internal sealed record Summary
    {
        public string? Version { get; init; }
        public bool Auto { get; init; }
        public string? Kind { get; init; }
        public string? Quest { get; init; }
        public int? Sequence { get; init; }
        public int? Step { get; init; }
        public string? Path { get; init; }
        public string? Interaction { get; init; }
        public uint? Territory { get; init; }
        public string? Task { get; init; }
        public string? Error { get; init; }
    }

    internal static string Build(Input input)
    {
        string Clean(string text) => Shorten(FirstLine(Scrub(text, input.PrivateTexts)), MaxLineLength);
        string Block(string text) => "  " + Scrub(text, input.PrivateTexts).Trim().ReplaceLineEndings("\n  ");

        Summary summary = input.Summary;
        StringBuilder text = new();
        if (input.Header.Length > 0)
            text.Append(Clean(input.Header)).Append('\n');
        text.Append("Trigger: ").Append(summary.Auto ? "error" : "Stuck? button")
            .Append(summary.Kind != null ? $", {summary.Kind}" : "")
            .Append(string.Create(CultureInfo.InvariantCulture, $" | {input.NowUtc:yyyy-MM-dd HH:mm:ss} UTC\n"));

        if (summary.Error != null)
        {
            text.Append("\nError:\n")
                .Append(Block(summary.Task != null ? $"{summary.Task} failed: {summary.Error}" : summary.Error))
                .Append('\n');
        }

        text.Append('\n');
        foreach (string fact in input.Facts)
            text.Append(Clean(fact)).Append('\n');
        if (input.Tasks.Count > 0)
            text.Append(Clean("Tasks: " + string.Join(", ", input.Tasks))).Append('\n');
        if (input.StepJson != null)
            text.Append("Step data:\n").Append(Block(input.StepJson)).Append('\n');
        if (input.Settings.Count > 0)
            text.Append("Settings changed: ").Append(Scrub(string.Join(", ", input.Settings), input.PrivateTexts)).Append('\n');

        if (input.Log.Count > 0)
        {
            text.Append("\nRecent log (oldest first):\n");
            foreach (RecentLog.Entry entry in input.Log.OrderBy(x => x.Time))
                text.Append(CultureInfo.InvariantCulture, $"-{Age(input.NowUtc - entry.Time)} {LevelTag(entry.Level)} {Clean(entry.Message)}\n");
        }

        return text.ToString().TrimEnd() + "\n";
    }

    internal static string Json(Summary summary, IReadOnlyList<string> privateTexts) =>
        JsonSerializer.Serialize(summary with
        {
            Task = summary.Task == null ? null : Scrub(summary.Task, privateTexts),
            Error = summary.Error == null ? null : Scrub(summary.Error, privateTexts),
        }, SummaryJson);

    private static readonly string[] TravelRows =
    [
        "UseMount", "UseFlight", "MountId", "UseSprint", "MinRunDistance", "MinMountDistance", "MaxWalkDistance",
        "MinimumGilReserve", "UsePaidTravelSavingsThreshold", "MinimumPaidTravelSavingsSeconds", "UseAetherytes",
        "MinimumTeleportDistance", "UseAethernet", "UseWarps", "UseChocoboPorter", "UseMountRoulette",
    ];

    // The rest of the file has other characters' ids.
    internal static string TravelSettings(string json, string? characterJson)
    {
        StringBuilder text = new("MappingTheRealm travel settings\n");
        AddTravelRows(text, "General", JObject.Parse(json));
        if (characterJson != null)
            AddTravelRows(text, "This character", JObject.Parse(characterJson));
        return text.ToString();
    }

    private const int FailedRoutesKept = 10;

    internal static string? FailedRoutes(IEnumerable<string> newestFirst, IReadOnlyList<string> privateTexts)
    {
        string text = LogText(newestFirst.Where(x => x.Contains("\nCaller: Questionable", StringComparison.Ordinal))
            .Take(FailedRoutesKept), privateTexts);
        return text.Length == 0 ? null : text;
    }

    private static void AddTravelRows(StringBuilder text, string title, JObject settings)
    {
        text.Append('\n').Append(title).Append(":\n");
        foreach (string row in TravelRows)
        {
            if (settings[row] is { } value)
                text.Append("  ").Append(row).Append(": ").Append(value.ToString(Newtonsoft.Json.Formatting.None)).Append('\n');
        }
    }

    internal static string LogText(IEnumerable<string> logEntries, IReadOnlyList<string> privateTexts) =>
        string.Join('\n', logEntries.Select(x => Scrub(x, privateTexts)));

    internal static string? DescribeFailure(NavigationFailureSnapshot? failure, DateTimeOffset now, string? questId)
    {
        bool sameQuest = questId != null && failure?.Quest?.StartsWith(questId + "_", StringComparison.Ordinal) == true;
        if (failure == null || !sameQuest && now - failure.TimestampUtc > FailureAge)
            return null;

        string?[] parts =
        [
            $"Last navigation failure ({Age(now - failure.TimestampUtc)} ago): {failure.Reason}",
            failure.Message,
            failure.Quest == null ? null : $"quest {failure.Quest}",
            failure.Task == null ? null : $"task {failure.Task}",
            $"territory {failure.TerritoryId}",
            $"from {failure.PlayerPosition} to {failure.Destination}",
            failure.DataId == null ? null : $"target {failure.DataId}",
            failure.InnerExceptionMessage == null ? null : $"{failure.InnerExceptionType}: {failure.InnerExceptionMessage}",
        ];
        return string.Join(" | ", parts.OfType<string>());
    }

    // Text settings can hold anything, and the report is uploaded.
    internal static List<string> ChangedSettings(Configuration configuration)
    {
        Configuration defaults = new();
        (string Name, object Current, object Default)[] sections =
        [
            ("General", configuration.General, defaults.General),
            ("Stop", configuration.Stop, defaults.Stop),
            ("Duties", configuration.Duties, defaults.Duties),
            ("QuestBattles", configuration.SinglePlayerDuties, defaults.SinglePlayerDuties),
            ("Notifications", configuration.Notifications, defaults.Notifications),
            ("Advanced", configuration.Advanced, defaults.Advanced),
        ];

        List<string> changed = [];
        foreach ((string name, object current, object defaultSection) in sections)
        {
            foreach (PropertyInfo property in current.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                object? value = property.GetValue(current);
                if (!JToken.DeepEquals(ToToken(value), ToToken(property.GetValue(defaultSection))))
                    changed.Add($"{name}.{property.Name}={DescribeValue(value)}");
            }
        }

        return changed;
    }

    private static JToken ToToken(object? value) => value == null ? JValue.CreateNull() : JToken.FromObject(value);

    private static string DescribeValue(object? value) => value switch
    {
        null => "none",
        bool b => b ? "on" : "off",
        string => "(text)",
        IEnumerable items => $"({items.Cast<object?>().Count()} items)",
        _ when value.GetType().IsPrimitive || value is Enum => string.Create(CultureInfo.InvariantCulture, $"{value}"),
        _ => "(changed)",
    };

    private static string Scrub(string text, IReadOnlyList<string> privateTexts)
    {
        foreach (string privateText in privateTexts)
        {
            // A one-letter Windows user name would hide that letter everywhere.
            if (privateText.Length > 2)
                text = text.Replace(privateText, "(hidden)", StringComparison.OrdinalIgnoreCase);
        }

        return text;
    }

    private static string FirstLine(string text)
    {
        int lineEnd = text.IndexOfAny(['\r', '\n']);
        return lineEnd < 0 ? text : text[..lineEnd];
    }

    private static string Shorten(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";

    private static string Age(TimeSpan age)
    {
        if (age < TimeSpan.Zero)
            age = TimeSpan.Zero;
        if (age.TotalMinutes < 1)
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalSeconds}s");
        if (age.TotalHours < 1)
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes}m");
        return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours}h");
    }

    private static string LevelTag(LogLevel level) => level switch
    {
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        _ => "CRT",
    };
}
