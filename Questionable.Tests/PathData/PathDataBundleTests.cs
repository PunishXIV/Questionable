// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using System.IO.Compression;
using Questionable.PathData;
using Xunit;

namespace Questionable.Tests.PathData;

public sealed class PathDataBundleTests
{
    [Fact]
    public void EventEnds_ReadFromBundle()
    {
        using ZipArchive archive = Bundle("event-ends.json", """
            // Comment
            {"257": "2027-02-23T14:59:00Z"} // Name
            """);

        (ushort festival, DateTime ends) = Assert.Single(PathDataBundle.ReadEventEnds(archive));

        Assert.Equal(257, festival);
        Assert.Equal(new DateTime(2027, 2, 23, 14, 59, 0, DateTimeKind.Utc), ends);
        Assert.Equal(DateTimeKind.Utc, ends.Kind);
    }

    [Fact]
    public void OlderBundle_HasNoEventEnds()
    {
        using ZipArchive archive = Bundle("manifest.json", "{}");

        Assert.Empty(PathDataBundle.ReadEventEnds(archive));
    }

    private static ZipArchive Bundle(string name, string text)
    {
        MemoryStream data = new();
        using (ZipArchive archive = new(data, ZipArchiveMode.Create, leaveOpen: true))
        using (StreamWriter writer = new(archive.CreateEntry(name).Open()))
            writer.Write(text);
        return new(data, ZipArchiveMode.Read);
    }
}
