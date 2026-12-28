using System.Text;
using System.Text.RegularExpressions;

namespace Questionable.Utils;

// Adapted from WrathCombo's DebugFile.GetLastLogs.
internal static class DalamudLog
{
    private static readonly Regex Header = new(@"^(\d{4}-\d{2}-\d{2} )?\d{2}:\d{2}:\d{2}\.\d{3}", RegexOptions.Compiled);

    private static readonly string[] Noise =
    [
        "[EzIPC Subscriber] Attempting to assign IPC method",
    ];

    // XIVLauncher.Core writes dalamud.log to logs/.
    internal static string? FindFolder(string? root, Func<string, bool> exists) =>
        root == null ? null : new[] { root, Path.Combine(root, "logs") }.FirstOrDefault(x => exists(Path.Combine(x, "dalamud.log")));

    // Past 100 MB Dalamud writes nothing more.
    internal static bool IsFull(string path) => File.Exists(path) && new FileInfo(path).Length >= 100L * 1024 * 1024;

    internal const int HelperEntries = 2000;

    internal static List<string> Read(string path, IReadOnlyCollection<string> plugins, IReadOnlyCollection<string> helpers,
        IReadOnlyCollection<string> problemsOnly, DateTimeOffset? since = null)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return Filter(Lines(reader), plugins, helpers, problemsOnly, since);
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    internal static List<string> Filter(IEnumerable<string> lines, IReadOnlyCollection<string> plugins,
        IReadOnlyCollection<string>? helpers = null, IReadOnlyCollection<string>? problemsOnly = null, DateTimeOffset? since = null)
    {
        List<(StringBuilder Text, string? Helper)> entries = [];
        StringBuilder? current = null;
        foreach (string line in lines)
        {
            if (Header.IsMatch(line))
            {
                current = null;
                if (Noise.Any(x => line.Contains(x, StringComparison.Ordinal)))
                    continue;
                string? helper = null;
                if ((Tagged(line, plugins) ||
                     !Chatty(line) && (helper = helpers?.FirstOrDefault(x => Tagged(line, [x]))) != null ||
                     (Problem(line) || PluginEvent(line)) && (helper = problemsOnly?.FirstOrDefault(x => Tagged(line, [x]))) != null) &&
                    (since == null || PluginEvent(line) || !(LoggedAt(line) < since)))
                {
                    current = new(line);
                    entries.Add((current, helper));
                }
            }
            else if (current != null && line.Length > 0)
                current.Append('\n').Append(line);
        }

        Dictionary<string, int> kept = [];
        List<string> result = [];
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (entries[i].Helper is { } helper && (kept[helper] = kept.GetValueOrDefault(helper) + 1) > HelperEntries)
                continue;
            result.Add(entries[i].Text.ToString());
        }

        result.Reverse();
        return result;
    }

    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss.fff zzz";

    private static DateTimeOffset? LoggedAt(string line) =>
        line.Length > TimeFormat.Length + 2 && DateTimeOffset.TryParseExact(line.AsSpan(0, TimeFormat.Length + 3), TimeFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset at) ? at : null;

    // Wrath's verbose lines would push out the reason it stopped.
    private static bool Chatty(string line) => line.Contains(" [VRB] ", StringComparison.Ordinal);

    private static bool Problem(string line) =>
        line.Contains(" [WRN] ", StringComparison.Ordinal) || line.Contains(" [ERR] ", StringComparison.Ordinal) ||
        line.Contains(" [FTL] ", StringComparison.Ordinal);

    // Boss Mod and Reborn share IPC names, so the order they loaded in matters (2902).
    private static bool PluginEvent(string line) => line.Contains("[LocalPlugin]", StringComparison.Ordinal);

    // Dalamud tags a plugin's load errors LocalPlugin.
    private static bool Tagged(string line, IReadOnlyCollection<string> plugins) =>
        plugins.Any(x => line.Contains($"[{x}]", StringComparison.Ordinal) ||
                         line.Contains("[LocalPlugin]", StringComparison.Ordinal) && line.Contains(x, StringComparison.Ordinal));
}
