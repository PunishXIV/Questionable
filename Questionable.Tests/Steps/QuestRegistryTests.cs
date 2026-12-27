using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Controller;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model;
using Questionable.Model.Questing;
using Questionable.PathData;
using Questionable.Tests.TestData;
using Questionable.Validation;
using Questionable.Validation.Validators;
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

        List<QuestRegistry.ParsedQuest> quests = [];
        QuestRegistry.ReadProject(_root, quests.Add, CancellationToken.None);

        Assert.Equal(["100", "101"], quests.Select(x => x.QuestId.ToString()).Order());
    }

    [Fact]
    public void ReadProject_StopsWhenCancelled()
    {
        AddFile(Path.Combine(ExpansionData.ExpansionFolders.Values.First(), "100_First.json"));
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => QuestRegistry.ReadProject(_root, _ => { }, cancelled.Token));
    }

    private (QuestRegistry Registry, List<Action> Swaps) Bundled(params (string Name, string Json)[] files)
    {
        IDalamudPluginInterface plugin = Substitute.For<IDalamudPluginInterface>();
        plugin.ConfigDirectory.Returns(_root);
        plugin.AssemblyLocation.Returns(new FileInfo(Path.Combine(_root.FullName, "plugin", "dist", "Questionable.dll")));
        Directory.CreateDirectory(PathDataBundle.GetDirectory(plugin));
        using (ZipArchive zip = ZipFile.Open(PathDataBundle.GetFilePath(plugin), ZipArchiveMode.Create))
        {
            (string, string) manifest = (PathDataBundle.ManifestEntryName, $$"""{"minPluginDataFormat":{{PathDataFormat.CurrentVersion}}}""");
            foreach ((string name, string json) in files.Select(x => (PathDataBundle.QuestPathPrefix + x.Name, x.Json)).Prepend(manifest))
            {
                using StreamWriter writer = new(zip.CreateEntry(name).Open());
                writer.Write(json);
            }
        }

        List<Action> swaps = [];
        IFramework framework = Substitute.For<IFramework>();
        framework.RunOnFrameworkThread(Arg.Do<Action>(swaps.Add)).Returns(Task.CompletedTask);
        QuestInfo info = TestQuestInfo.Create(100);
        var questData = (QuestData)RuntimeHelpers.GetUninitializedObject(typeof(QuestData));
        typeof(QuestData).GetField("_quests", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(questData, new Dictionary<ElementId, IQuestInfo> { [info.QuestId] = info });
        QuestRegistry registry = new(plugin, questData, new QuestValidator([], NullLogger<QuestValidator>.Instance), new JsonSchemaValidator(),
            NullLogger<QuestRegistry>.Instance, (TerritoryData)RuntimeHelpers.GetUninitializedObject(typeof(TerritoryData)), new Configuration(),
            framework, Substitute.For<IChatGui>(), (StageTargets)RuntimeHelpers.GetUninitializedObject(typeof(StageTargets)),
            (AetherCurrentData)RuntimeHelpers.GetUninitializedObject(typeof(AetherCurrentData)));
        return (registry, swaps);
    }

    [Fact]
    public async Task Reload_KeepsQuestsUntilSwap()
    {
        (QuestRegistry registry, List<Action> swaps) = Bundled(("100_First.json", "{}"));
        List<string> calls = [];
        registry.Reloaded += (_, _) => calls.Add("reloaded");

        registry.Reload();
        Assert.True(registry.IsLoading);
        await registry.Loading.ConfigureAwait(true);
        Assert.Empty(registry.AllQuests);
        swaps[0]();
        Assert.False(registry.IsLoading);
        Quest first = Assert.Single(registry.AllQuests);

        registry.Reload(() => calls.Add("then"));
        await registry.Loading.ConfigureAwait(true);
        Assert.False(registry.IsLoading);
        Assert.Same(first, Assert.Single(registry.AllQuests));
        swaps[1]();
        Assert.NotSame(first, Assert.Single(registry.AllQuests));
        Assert.Equal(["reloaded", "reloaded", "then"], calls);
    }

    [Fact]
    public async Task NewerReload_Wins()
    {
        (QuestRegistry registry, List<Action> swaps) = Bundled(("100_First.json", "{}"));
        List<int> done = [];
        registry.Reload(() => done.Add(1));
        await registry.Loading.ConfigureAwait(true);
        registry.Reload(() => done.Add(2));
        await registry.Loading.ConfigureAwait(true);

        swaps[0]();
        Assert.Empty(registry.AllQuests);
        Assert.Empty(done);
        swaps[1]();
        Assert.Single(registry.AllQuests);
        Assert.Equal([1, 2], done);
    }

    [Fact]
    public async Task BrokenBundleFile_Skipped()
    {
        (QuestRegistry registry, List<Action> swaps) = Bundled(("99_Broken.json", "{"), ("100_First.json", "{}"));

        registry.Reload();
        await registry.Loading.ConfigureAwait(true);
        swaps[0]();

        Assert.Equal(new QuestId(100), Assert.Single(registry.AllQuests).Id);
    }

    [Fact]
    public void UntestedQuests_FollowSetting()
    {
        var registry = (QuestRegistry)RuntimeHelpers.GetUninitializedObject(typeof(QuestRegistry));
        Configuration configuration = new();
        QuestInfo written = TestQuestInfo.Create(1), untested = TestQuestInfo.Create(2);
        Set("_configuration", configuration);
        Set("_logger", NullLogger<QuestRegistry>.Instance);
        Dictionary<ElementId, Quest> tested = new()
        {
            [written.QuestId] = new() { Id = written.QuestId, Root = new(), Info = written, Source = Quest.ESource.ProjectDirectory },
        };
        Set("_cfcSteps", new Dictionary<uint, (ElementId, QuestStep)>());
        Set("_quests", tested);
        Set("_tested", new QuestRegistry.QuestSet(tested, new() { [10] = Duty(written) }));
        Set("_withUntested", new QuestRegistry.QuestSet(new(tested)
        {
            [untested.QuestId] = new() { Id = untested.QuestId, Root = new(), Info = untested, Source = Quest.ESource.GameData },
        }, new() { [20] = Duty(untested) }));
        int reloads = 0;
        registry.Reloaded += (_, _) => ++reloads;

        foreach (bool on in new[] { false, true, false, true })
        {
            configuration.General.TryQuestsWithoutPath = on;
            registry.Update();
            registry.Update();
            Assert.Equal(on ? 2 : 1, registry.AllQuests.Count());
            Assert.Equal(on, registry.TryGetDutyByCfcId(20, out _));
        }

        Assert.Equal(3, reloads);

        static (ElementId, QuestStep) Duty(QuestInfo info) =>
            (info.QuestId, new QuestStep(EInteractionType.Duty, null, null, 0) { DutyOptions = new() });

        void Set(string field, object value) =>
            typeof(QuestRegistry).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(registry, value);
    }
}
