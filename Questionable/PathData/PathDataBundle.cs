using System.IO.Compression;
using System.Text.Json;

namespace Questionable.PathData;

internal static class PathDataBundle
{
    public const string ManifestEntryName = "manifest.json";

    public const string QuestPathPrefix = "QuestPaths/";

    // Outside QuestPaths/, where older plugins would read it as a quest.
    public const string EventEndsName = "event-ends.json";

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions EventEndsJsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static string GetDirectory(IDalamudPluginInterface pluginInterface) =>
        Path.Combine(pluginInterface.ConfigDirectory.FullName, "PathData");

    public static string GetFilePath(IDalamudPluginInterface pluginInterface) =>
        Path.Combine(GetDirectory(pluginInterface), "bundle.zip");

    public static PathDataManifest? ReadManifest(ZipArchive archive)
    {
        ZipArchiveEntry? entry = archive.GetEntry(ManifestEntryName);
        if (entry == null)
            return null;

        using Stream stream = entry.Open();
        return JsonSerializer.Deserialize<PathDataManifest>(stream, ManifestJsonOptions);
    }

    public static IReadOnlyDictionary<ushort, DateTime> ReadEventEnds(ZipArchive archive)
    {
        ZipArchiveEntry? entry = archive.GetEntry(EventEndsName);
        if (entry == null)
            return new Dictionary<ushort, DateTime>();

        using Stream stream = entry.Open();
        return ReadEventEnds(stream);
    }

    public static IReadOnlyDictionary<ushort, DateTime> ReadEventEnds(Stream stream) =>
        JsonSerializer.Deserialize<Dictionary<ushort, DateTime>>(stream, EventEndsJsonOptions) ?? [];
}
