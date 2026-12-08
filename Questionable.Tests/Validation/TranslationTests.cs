using System.Text.RegularExpressions;
using System.Xml.Linq;
using Questionable.Controller.Steps;
using Xunit;

namespace Questionable.Tests.Validation;

public class TranslationTests
{
    private static readonly string[] Asian = ["ja-jp", "zh-cn", "zh-tw", "ko"];

    private static List<XElement> Entries()
    {
        using Stream stream = typeof(TaskException).Assembly.GetManifestResourceStream("Resources.I18N.xml")!;
        return XDocument.Load(stream).Root!.Elements("Entry").ToList();
    }

    private static string Key(XElement entry) => entry.Element("Key")!.Value.Replace("\\n", "\n", StringComparison.Ordinal);

    private static List<string> Placeholders(string text) =>
        Regex.Matches(text, @"(?<!\{)\{(\d+)[^{}]*\}").Select(x => x.Value).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void Values_KeepPlaceholders()
    {
        List<string> bad = Entries()
            .SelectMany(e => e.Elements("Value").Select(v => (Key: e.Element("Key")!.Value, Lang: v.Attribute("lang")!.Value, v.Value)))
            .Where(x => !Placeholders(x.Key).SequenceEqual(Placeholders(x.Value)))
            .Select(x => $"{x.Lang}: {x.Key}")
            .ToList();

        Assert.Empty(bad);
    }

    [Fact]
    public void Keys_AreUnique()
    {
        List<string> dups = Entries().GroupBy(Key).Where(x => x.Count() > 1).Select(x => x.Key).ToList();

        Assert.Empty(dups);
    }

    [Fact]
    public void AsianValues_AreNotQuestionMarks()
    {
        List<string> bad = Entries()
            .SelectMany(e => e.Elements("Value").Where(v => Asian.Contains(v.Attribute("lang")!.Value))
                .Select(v => (Key: e.Element("Key")!.Value, v.Value)))
            .Where(x => x.Value.Count(c => c == '?') > x.Key.Count(c => c == '?') + 2)
            .Select(x => x.Key)
            .ToList();

        Assert.Empty(bad);
    }
}
