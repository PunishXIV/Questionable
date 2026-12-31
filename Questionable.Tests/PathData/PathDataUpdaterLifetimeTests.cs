using System.IO.Pipelines;
using System.Net;
using System.Text.Json;
using Dalamud.Plugin;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Questionable.Model;
using Questionable.PathData;
using Xunit;

namespace Questionable.Tests.PathData;

public sealed class PathDataUpdaterLifetimeTests
{
    [Fact]
    public async Task SuccessfulUpdate_InstallsSavesReloads()
    {
        var context = new Context((request, _) => Task.FromResult(Response(request)));
        await using var _ = context.ConfigureAwait(true);
        context.Updater.CheckForUpdatesManually();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(Bundle, await File.ReadAllBytesAsync(context.BundlePath));
        Assert.Equal(2, context.Config.PathData.InstalledDataVersion);
        Assert.Equal(1, context.Saves);
        Assert.Equal(1, context.Reloads);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(context.BundlePath)!, "*.tmp"));
    }

    [Fact]
    public async Task DisposeInDownload_KeepsInstalledBundle()
    {
        var downloading = Signal();
        var context = new Context(async (request, token) =>
        {
            if (IsManifest(request)) return Response(request);
            downloading.TrySetResult();
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(true);
            return Response(request);
        });
        await using var _ = context.ConfigureAwait(true);
        Directory.CreateDirectory(Path.GetDirectoryName(context.BundlePath)!);
        byte[] previous = [8, 9, 10];
        await File.WriteAllBytesAsync(context.BundlePath, previous);
        context.Updater.CheckForUpdatesManually();
        await downloading.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await context.Updater.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(previous, await File.ReadAllBytesAsync(context.BundlePath));
        Assert.Equal(1, context.Config.PathData.InstalledDataVersion);
        Assert.Equal(0, context.Saves);
        Assert.Equal(0, context.Reloads);
    }

    [Fact]
    public async Task OfflineRetries_KeepSavedVersion()
    {
        int requests = 0;
        var context = new Context((_, _) =>
        {
            Interlocked.Increment(ref requests);
            throw new HttpRequestException("offline");
        }, delay: (_, _) => Task.CompletedTask);
        await using var _ = context.ConfigureAwait(true);
        context.Updater.CheckForUpdatesManually();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(10, requests);
        Assert.Equal(1, context.Config.PathData.InstalledDataVersion);
        Assert.NotNull(context.Config.PathData.BundlePluginVersion);
    }

    [Fact]
    public async Task OfflineWithoutBundle_KeepsTrying()
    {
        int requests = 0;
        var waitingLonger = Signal();
        var context = new Context((_, _) =>
        {
            Interlocked.Increment(ref requests);
            throw new HttpRequestException("offline");
        }, delay: (duration, token) =>
        {
            if (duration < TimeSpan.FromMinutes(10))
                return Task.CompletedTask;
            waitingLonger.TrySetResult();
            return Task.Delay(Timeout.Infinite, token);
        });
        await using var _ = context.ConfigureAwait(true);
        context.Config.PathData.InstalledDataVersion = 0;
        context.Updater.CheckForUpdatesManually();
        await waitingLonger.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(10, requests);
    }

    [Theory]
    [InlineData(0, 2, 1)]
    [InlineData(1, 1, 0)]
    public async Task OlderFormat_WaitsWithoutBundle(long installed, int manifests, int reloads)
    {
        int requests = 0;
        var context = new Context((request, _) => Task.FromResult(IsManifest(request) && ++requests == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Manifest(format: PathDataFormat.CurrentVersion - 1)) }
            : Response(request)), delay: (_, _) => Task.CompletedTask);
        await using var _ = context.ConfigureAwait(true);
        context.Config.PathData.InstalledDataVersion = installed;
        context.Updater.CheckForUpdatesManually();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal((manifests, reloads), (requests, context.Reloads));
    }

    [Fact]
    public async Task LoadingPaths_NotFetchedAgain()
    {
        int requests = 0, quests = 0;
        var context = new Context((request, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(Response(request));
        }, questCount: () => quests, loading: () =>
        {
            quests = 600;
            return Task.CompletedTask;
        });
        await using var _ = context.ConfigureAwait(true);
        context.Config.PathData.InstalledDataVersion = 2;
        context.Updater.CheckForUpdatesManually();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, requests);
        Assert.Equal(0, context.Reloads);
    }

    [Fact]
    public async Task QueuedReload_SkippedAfterDispose()
    {
        var queued = new TaskCompletionSource<Action>(TaskCreationOptions.RunContinuationsAsynchronously);
        var frameworkCompletion = Signal();
        int dispatches = 0;
        var context = new Context((request, _) => Task.FromResult(Response(request)), dispatch: action =>
        {
            if (Interlocked.Increment(ref dispatches) < 3)
            {
                action();
                return Task.CompletedTask;
            }

            queued.TrySetResult(action);
            return frameworkCompletion.Task;
        });
        await using var _ = context.ConfigureAwait(true);
        context.Updater.CheckForUpdatesManually();
        Action reload = await queued.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, context.Saves);
        await context.Updater.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        reload();
        frameworkCompletion.TrySetResult();

        Assert.Equal(0, context.Reloads);
        Assert.Equal(1, context.Saves);
        Assert.Equal(Bundle, await File.ReadAllBytesAsync(context.BundlePath));
    }

    [Fact]
    public async Task ConcurrentRequests_ShareOneUpdate()
    {
        var started = Signal();
        var release = Signal();
        int requests = 0;
        var context = new Context(async (request, token) =>
        {
            Interlocked.Increment(ref requests);
            if (IsManifest(request))
            {
                started.TrySetResult();
                await release.Task.WaitAsync(token).ConfigureAwait(true);
            }
            return Response(request);
        });
        await using var _ = context.ConfigureAwait(true);
        context.Updater.CheckForUpdatesManually();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        context.Updater.CheckForUpdatesManually();
        context.Updater.CheckForUpdates();
        release.TrySetResult();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, requests);
        Assert.Equal(1, context.Reloads);
    }

    [Fact]
    public async Task UpToDate_SavesWithoutDownloading()
    {
        int requests = 0;
        var context = new Context((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Manifest(1)) });
        });
        await using var _ = context.ConfigureAwait(true);
        context.Updater.CheckForUpdatesManually();
        await context.Updater.UpdateTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, requests);
        Assert.Equal(1, context.Saves);
        Assert.Equal(0, context.Reloads);
    }

    [Fact]
    public async Task SlowDownload_Finishes()
    {
        var pipe = new Pipe();
        Task<byte[]> download = Download(pipe, TimeSpan.FromSeconds(2));
        foreach (byte value in Bundle)
        {
            await Task.Delay(700);
            await pipe.Writer.WriteAsync(new[] { value });
        }
        await pipe.Writer.CompleteAsync();

        Assert.Equal(Bundle, await download);
    }

    [Fact]
    public async Task StalledDownload_GivesUp()
    {
        var pipe = new Pipe();
        await pipe.Writer.WriteAsync(Bundle);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Download(pipe, TimeSpan.FromMilliseconds(100)));
    }

    private static async Task<byte[]> Download(Pipe pipe, TimeSpan noDataLimit)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pipe.Reader.AsStream()) };
        using var handler = new Handler((_, _) => Task.FromResult(response));
        using var http = new HttpClient(handler);
        return await PathDataUpdater.DownloadAsync(http, new Uri("https://github.com/bundle.zip"), noDataLimit, CancellationToken.None);
    }

    private static readonly byte[] Bundle = [1, 2, 3, 4];
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static bool IsManifest(HttpRequestMessage request) => request.RequestUri!.AbsolutePath.EndsWith(".json", StringComparison.Ordinal);
    private static string Manifest(long version = 2, int format = PathDataFormat.CurrentVersion) => JsonSerializer.Serialize(new PathDataManifest
    {
        DataVersion = version,
        MinPluginDataFormat = format,
        BundleUrl = "https://github.com/PunishXIV/Questionable/releases/download/paths-testing/bundle.zip",
    });
    private static HttpResponseMessage Response(HttpRequestMessage request) => new(HttpStatusCode.OK)
    {
        Content = IsManifest(request) ? new StringContent(Manifest()) : new ByteArrayContent(Bundle),
    };

    private sealed class Context : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "Questionable-updater-test-" + Guid.NewGuid().ToString("N"));
        public Configuration Config { get; } = new();
        public PathDataUpdater Updater { get; }
        public string BundlePath => Path.Combine(_directory, "PathData", "bundle.zip");
        public int Saves;
        public int Reloads;

        public Context(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond,
            Func<Action, Task>? dispatch = null, Func<TimeSpan, CancellationToken, Task>? delay = null,
            Func<int>? questCount = null, Func<Task>? loading = null)
        {
            var plugin = Substitute.For<IDalamudPluginInterface>();
            plugin.ConfigDirectory.Returns(new DirectoryInfo(_directory));
            plugin.When(x => x.SavePluginConfig(Config)).Do(_ => Interlocked.Increment(ref Saves));
            Config.PathData.BundlePluginVersion = typeof(PathDataUpdater).Assembly.GetName().Version?.ToString();
            Config.PathData.InstalledDataVersion = 1;
            Config.PathData.AutoUpdate = true;
            Updater = new(plugin, Config, questCount ?? (() => 600),
                dispatch ?? (action => { action(); return Task.CompletedTask; }),
                () => Interlocked.Increment(ref Reloads), NullLogger<PathDataUpdater>.Instance,
                () => new HttpClient(new Handler(respond)), delay, loading);
        }

        public async ValueTask DisposeAsync()
        {
            await Updater.DisposeAsync().ConfigureAwait(true);
            if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }
}
