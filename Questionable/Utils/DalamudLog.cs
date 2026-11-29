using System.Text;
using System.Text.RegularExpressions;

namespace Questionable.Utils;

// Adapted from WrathCombo's DebugFile.GetLastLogs.
internal static class DalamudLog
{
    private static readonly Regex Header = new(@"^(\d{4}-\d{2}-\d{2} )?\d{2}:\d{2}:\d{2}\.\d{3}", RegexOptions.Compiled);

    private static readonly string[] Noise =
    [
        "[vnavmesh] Legacy mode is now",
        "[vnavmesh] BGPart:",
        "[EzIPC Subscriber] Attempting to assign IPC method",
    ];

    // XIVLauncher writes dalamud.log next to pluginConfigs; XIVLauncher.Core (Linux, Steam Deck) writes it to logs/.
    internal static string? FindFolder(string? root, Func<string, bool> exists) =>
        root == null ? null : new[] { root, Path.Combine(root, "logs") }.FirstOrDefault(x => exists(Path.Combine(x, "dalamud.log")));

    // Dalamud's file sink has a 100 MB limit and no rollover: past it nothing more is written.
    internal static bool IsFull(string path) => File.Exists(path) && new FileInfo(path).Length >= 100L * 1024 * 1024;

    // Keeps the zip under the report worker's 10 MB limit when a helper plugin logs a lot.
    internal const int HelperEntries = 2000;

    internal static List<string> Read(string path, IReadOnlyCollection<string> plugins, IReadOnlyCollection<string> helpers,
        IReadOnlyCollection<string> problemsOnly)
    {
        // Dalamud keeps the file open for writing.
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream, Encoding.UTF8);
        return Filter(Lines(reader), plugins, helpers, problemsOnly);
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    internal static List<string> Filter(IEnumerable<string> lines, IReadOnlyCollection<string> plugins,
        IReadOnlyCollection<string>? helpers = null, IReadOnlyCollection<string>? problemsOnly = null)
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
                if (Tagged(line, plugins) ||
                    !Chatty(line) && (helper = helpers?.FirstOrDefault(x => Tagged(line, [x]))) != null ||
                    Problem(line) && (helper = problemsOnly?.FirstOrDefault(x => Tagged(line, [x]))) != null)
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

    // Wrath writes thousands of verbose lines, which would push the reason it stopped out of the kept entries.
    private static bool Chatty(string line) => line.Contains(" [VRB] ", StringComparison.Ordinal);

    private static bool Problem(string line) =>
        line.Contains(" [WRN] ", StringComparison.Ordinal) || line.Contains(" [ERR] ", StringComparison.Ordinal) ||
        line.Contains(" [FTL] ", StringComparison.Ordinal);

    // Dalamud's own load and unload errors for a plugin are tagged LocalPlugin; WahTools keeps those too.
    private static bool Tagged(string line, IReadOnlyCollection<string> plugins) =>
        plugins.Any(x => line.Contains($"[{x}]", StringComparison.Ordinal) ||
                         line.Contains("[LocalPlugin]", StringComparison.Ordinal) && line.Contains(x, StringComparison.Ordinal));
}
