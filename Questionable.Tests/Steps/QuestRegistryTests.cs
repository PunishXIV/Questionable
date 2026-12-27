using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using Questionable.Controller;
using Questionable.Domain;
using Questionable.Model;
using Questionable.Model.Questing;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestRegistryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("qst-paths-");

    public void Dispose() => _root.Delete(recursive: true);

    private void AddFile(string relativePath)
    {
        string path = Path.Combine(_root.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{}");
    }

    [Fact]
    public void ReadProject_ReadsQuestFiles()
    {
        string expansion = ExpansionData.ExpansionFolders.Values.First();
        AddFile(Path.Combine(expansion, "100_First.json"));
        AddFile(Path.Combine(expansion, "Sub", "101_Second.json"));
        AddFile(Path.Combine(expansion, "notes.json"));
        AddFile(Path.Combine("Elsewhere", "102_Third.json"));

        List<QuestRegistry.ParsedQuest> quests = QuestRegistry.ReadProject(_root, CancellationToken.None);

        Assert.Equal(["100", "101"], quests.Select(x => x.QuestId.ToString()).Order());
    }

    [Fact]
    public void ReadProject_StopsWhenCancelled()
    {
        AddFile(Path.Combine(ExpansionData.ExpansionFolders.Values.First(), "100_First.json"));
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => QuestRegistry.ReadProject(_root, cancelled.Token));
    }

    [Fact]
    public void UntestedQuests_FollowSetting()
    {
        var registry = (QuestRegistry)RuntimeHelpers.GetUninitializedObject(typeof(QuestRegistry));
        Configuration configuration = new();
        QuestInfo written = TestQuestInfo.Create(1), untested = TestQuestInfo.Create(2);
        Set("_configuration", configuration);
        Set("_logger", NullLogger<QuestRegistry>.Instance);
        Set("_cfcSteps", new Dictionary<uint, (ElementId, QuestStep)>());
        Set("_quests", new Dictionary<ElementId, Quest>
        {
            [written.QuestId] = new() { Id = written.QuestId, Root = new(), Info = written, Source = Quest.ESource.ProjectDirectory },
        });
        Set("_untested", new List<QuestRegistry.Ready> { new(untested.QuestId, new(), untested) });

        foreach (bool on in new[] { false, true, false, true })
        {
            configuration.General.TryQuestsWithoutPath = on;
            registry.Update();
            Assert.Equal(on ? 2 : 1, registry.AllQuests.Count());
        }

        void Set(string field, object value) =>
            typeof(QuestRegistry).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(registry, value);
    }
}
