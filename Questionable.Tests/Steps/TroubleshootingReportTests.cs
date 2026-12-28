using System.Globalization;
using Microsoft.Extensions.Logging;
using Questionable.Controller;
using Questionable.Utils;
using Questionable.Windows.QuestComponents;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TroubleshootingReportTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);

    private static RecentLog.Entry Line(int secondsAgo, string message, LogLevel level = LogLevel.Information) =>
        new(Now.AddSeconds(-secondsAgo), level, message);

    [Fact]
    public void LongLog_KeepsAllInOrder()
    {
        List<RecentLog.Entry> log = Enumerable.Range(0, 40)
            .Select(i => Line(40 - i, string.Create(CultureInfo.InvariantCulture, $"line {i:D2} ") + new string('x', 150)))
            .ToList();

        string report = TroubleshootingReport.Build(new() { Facts = ["Quest: none"], Log = log, NowUtc = Now });

        Assert.Contains("line 00", report, StringComparison.Ordinal);
        Assert.Contains("line 39", report, StringComparison.Ordinal);
        Assert.True(report.IndexOf("line 00", StringComparison.Ordinal) < report.IndexOf("line 39", StringComparison.Ordinal));
    }

    [Fact]
    public void LongLog_KeepsOldError()
    {
        List<RecentLog.Entry> log = [Line(60, "MappingTheRealm couldn't reach Western Thanalan", LogLevel.Error),
            .. Enumerable.Range(0, 40).Select(i => Line(40 - i, string.Create(CultureInfo.InvariantCulture, $"line {i:D2} ") + new string('x', 150)))];

        string report = TroubleshootingReport.Build(new() { Facts = ["Quest: none"], Log = log, NowUtc = Now });

        Assert.Contains("ERR MappingTheRealm couldn't reach", report, StringComparison.Ordinal);
        Assert.True(report.IndexOf("ERR", StringComparison.Ordinal) < report.IndexOf("line 39", StringComparison.Ordinal));
    }

    [Fact]
    public void HugeFacts_CutsEachLine()
    {
        string[] facts = Enumerable.Range(0, 30).Select(_ => new string('f', 500)).ToArray();
        string[] settings = Enumerable.Range(0, 200).Select(i => string.Create(CultureInfo.InvariantCulture, $"General.Setting{i}=on")).ToArray();

        string report = TroubleshootingReport.Build(new() { Facts = facts, Settings = settings, NowUtc = Now });

        Assert.DoesNotContain(new string('f', 401), report, StringComparison.Ordinal);
        Assert.Equal(30, report.Split('\n').Count(x => x.StartsWith("fff", StringComparison.Ordinal) && x.EndsWith("...", StringComparison.Ordinal)));
        Assert.Contains("General.Setting199=on", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Error_PrintsInFull()
    {
        string error = "MappingTheRealm couldn't reach Lotus Stand (205): " + new string('r', 600);

        string report = TroubleshootingReport.Build(new()
        {
            Summary = new() { Auto = true, Kind = "mtr", Task = "Travel(Lotus Stand (205))", Error = error },
            StepJson = "{\n  \"DataId\": 1003027\n}",
            NowUtc = Now,
        });

        Assert.Contains("Trigger: error, mtr", report, StringComparison.Ordinal);
        Assert.Contains($"Error:\n  Travel(Lotus Stand (205)) failed: {error}\n", report, StringComparison.Ordinal);
        Assert.Contains("Step data:\n  {\n    \"DataId\": 1003027\n  }", report, StringComparison.Ordinal);
    }

    [Fact]
    public void Summary_HidesNames()
    {
        string json = TroubleshootingReport.Json(new()
        {
            Quest = "1189",
            Sequence = 0,
            Error = "Couldn't find Some Player",
        }, ["Some Player"]);

        Assert.Contains("\"quest\": \"1189\"", json, StringComparison.Ordinal);
        Assert.Contains("\"sequence\": 0", json, StringComparison.Ordinal);
        Assert.Contains("(hidden)", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Some Player", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"task\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void StaleFailure_IsHidden()
    {
        NavigationFailureSnapshot failure = new() { TimestampUtc = Now.AddHours(-6), Quest = "927_Factual Folklore / 1 / 0" };

        Assert.Null(TroubleshootingReport.DescribeFailure(failure, Now, "1189"));
        Assert.NotNull(TroubleshootingReport.DescribeFailure(failure with { TimestampUtc = Now.AddMinutes(-2) }, Now, "1189"));
    }

    [Fact]
    public void SameQuestFailure_IsShown()
    {
        NavigationFailureSnapshot failure = new() { TimestampUtc = Now.AddHours(-6), Quest = "1189_Hail to the King / 1 / 0" };

        Assert.NotNull(TroubleshootingReport.DescribeFailure(failure, Now, "1189"));
        Assert.Null(TroubleshootingReport.DescribeFailure(failure, Now, "118"));
    }

    [Fact]
    public void PrivateTexts_AreHiddenEverywhere()
    {
        string report = TroubleshootingReport.Build(new()
        {
            Facts = ["Hello from Some Player"],
            Settings = ["General.Thing=some player"],
            Log = [Line(1, @"Could not read C:\Users\kage\file.json for SOME PLAYER")],
            PrivateTexts = ["Some Player", @"C:\Users\kage"],
            NowUtc = Now,
        });

        Assert.DoesNotContain("some player", report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"C:\Users\kage", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("(hidden)", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortUserName_KeepsReportReadable()
    {
        string report = TroubleshootingReport.Build(new()
        {
            Facts = [@"MappingTheRealm failed, see C:\Users\M\log"],
            PrivateTexts = [@"C:\Users\M", "M"],
            NowUtc = Now,
        });

        Assert.Contains(@"MappingTheRealm failed, see (hidden)\log", report, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangedSettings_HideFreeText()
    {
        Configuration configuration = new();
        configuration.General.ChocoboName = "Secret Bird";
        configuration.General.DisplayName = "Real Name";
        configuration.General.TravelMount = 5;
        configuration.Advanced.Debug = true;
        configuration.Duties.WhitelistedDutyCfcIds.Add(1);
        configuration.CharacterProfiles["18014498565000000"] = "Main";

        List<string> changed = TroubleshootingReport.ChangedSettings(configuration);
        string joined = string.Join(',', changed);

        Assert.Contains("General.TravelMount=5", changed);
        Assert.Contains("Advanced.Debug=on", changed);
        Assert.Contains("Duties.WhitelistedDutyCfcIds=(1 items)", changed);
        Assert.Contains("General.ChocoboName=(text)", changed);
        Assert.DoesNotContain("Secret Bird", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("Real Name", joined, StringComparison.Ordinal);
        Assert.DoesNotContain("18014498565000000", joined, StringComparison.Ordinal);
    }

    [Fact]
    public void RecentLog_KeepsNewestAndSkipsDebug()
    {
        using RecentLog log = new();
        ILogger logger = log.CreateLogger("test");

        logger.LogDebug("hidden");
        for (int i = 0; i < 50; ++i)
            logger.LogInformation("line {Index}", i);
        logger.LogError(new InvalidOperationException("bad"), "failed");

        IReadOnlyList<RecentLog.Entry> entries = log.GetEntries();
        Assert.Equal(40, entries.Count);
        Assert.Equal("line 11", entries[0].Message);
        Assert.Equal("failed | InvalidOperationException: bad", entries[^1].Message);
        Assert.Equal(LogLevel.Error, entries[^1].Level);
    }

    [Fact]
    public void RecentLog_KeepsErrorOverSpam()
    {
        using RecentLog log = new();
        ILogger logger = log.CreateLogger("test");

        logger.LogError("route failed");
        for (int i = 0; i < 50; ++i)
            logger.LogWarning("no next step {Index}", i);

        IReadOnlyList<RecentLog.Entry> entries = log.GetEntries();
        Assert.Equal(40, entries.Count);
        Assert.Equal("route failed", entries[0].Message);
        Assert.Equal("no next step 49", entries[^1].Message);
    }

    [Fact]
    public void RecentLog_RepeatsKeepOneEntry()
    {
        using RecentLog log = new();
        ILogger logger = log.CreateLogger("test");

        logger.LogInformation("cause");
        for (int i = 0; i < 50; ++i)
        {
            logger.LogWarning("lease cancelled");
            logger.LogWarning("no next step");
        }

        logger.LogInformation("lease cancelled");

        Assert.Equal([("cause", 1), ("lease cancelled", 50), ("no next step", 50), ("lease cancelled", 1)],
            log.GetEntries().Select(x => (x.Message, x.Count)));
    }

    [Fact]
    public void LongRepeat_ShowsCount()
    {
        string report = TroubleshootingReport.Build(new()
        {
            Log = [Line(5, new string('x', 500)) with { Count = 25 }, Line(1, "once")],
            NowUtc = Now,
        });

        Assert.Contains("... (x25)\n", report, StringComparison.Ordinal);
        Assert.EndsWith("INF once\n", report, StringComparison.Ordinal);
    }

    [Fact]
    public void DalamudLog_KeepsOnlyListedPlugins()
    {
        const string log = "2026-11-25 22:00:00.000 +01:00 [INF] [Stylist] glamour\n" +
                           "2026-11-25 22:00:01.000 +01:00 [INF] [Wrath] other\n" +
                           "2026-11-25 22:00:02.000 +01:00 [ERR] [MappingTheRealm] failed\n" +
                           "   at Stack.Line()\n" +
                           "2026-11-25 22:00:03.000 +01:00 [INF] [Questionable] step\n";

        Assert.Equal(["2026-11-25 22:00:02.000 +01:00 [ERR] [MappingTheRealm] failed\n   at Stack.Line()",
                "2026-11-25 22:00:03.000 +01:00 [INF] [Questionable] step"],
            DalamudLog.Filter(log.Split('\n'), ["MappingTheRealm", "Questionable"]));
    }

    [Fact]
    public void DalamudLog_DropsNoise()
    {
        const string log = "2026-11-27 00:40:13.000 +01:00 [DBG] [Questionable] [EzIPC Subscriber] Attempting to assign IPC method to X\n" +
                           "   more\n" +
                           "2026-11-27 00:40:14.000 +01:00 [ERR] [Questionable] path failed\n";

        Assert.Equal(["2026-11-27 00:40:14.000 +01:00 [ERR] [Questionable] path failed"],
            DalamudLog.Filter(log.Split('\n'), ["Questionable"]));
    }

    [Fact]
    public void HelperPlugin_KeepsOnlyLatestEntries()
    {
        IEnumerable<string> log = Enumerable.Range(0, DalamudLog.HelperEntries + 5)
            .Select(i => string.Create(CultureInfo.InvariantCulture, $"2026-11-29 18:00:00.000 +01:00 [INF] [Artisan] craft {i}"))
            .Prepend("2026-11-29 17:59:59.000 +01:00 [INF] [Questionable] step")
            .Append("2026-11-29 18:00:01.000 +01:00 [INF] [Stylist] glamour")
            .Append("2026-11-29 18:00:02.000 +01:00 [VRB] [Artisan] Found ItemInfo on (hidden)");

        List<string> kept = DalamudLog.Filter(log, ["Questionable"], ["Artisan"]);

        Assert.Equal(DalamudLog.HelperEntries + 1, kept.Count);
        Assert.EndsWith("[Questionable] step", kept[0], StringComparison.Ordinal);
        Assert.EndsWith("craft 5", kept[1], StringComparison.Ordinal);
        Assert.EndsWith(string.Create(CultureInfo.InvariantCulture, $"craft {DalamudLog.HelperEntries + 4}"), kept[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void ProblemPlugin_KeepsWarningsAndErrors()
    {
        string[] log =
        [
            "2026-11-29 18:00:00.000 +01:00 [DBG] [BossMod] tick",
            "2026-11-29 18:00:01.000 +01:00 [INF] [BossMod] preset changed",
            "2026-11-29 18:00:02.000 +01:00 [ERR] [BossMod] IpcService failed to start",
            "   at BossMod.Services.IpcService.StartAsync()",
            "2026-11-29 18:00:03.000 +01:00 [WRN] [BossMod] config migrated",
        ];

        List<string> kept = DalamudLog.Filter(log, ["Questionable"], null, ["BossMod"]);

        Assert.Equal(2, kept.Count);
        Assert.EndsWith("StartAsync()", kept[0], StringComparison.Ordinal);
        Assert.EndsWith("config migrated", kept[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ProblemPlugin_KeepsLoadAndUnload()
    {
        string[] log =
        [
            "2026-12-10 02:46:45.300 -05:00 [INF] [LocalPlugin] Unloading BossMod",
            "2026-12-10 02:46:45.800 -05:00 [INF] [LocalPlugin] Loading BossModReborn.dll",
            "2026-12-10 02:46:46.000 -05:00 [INF] [LocalPlugin] Loading Artisan.dll",
        ];

        List<string> kept = DalamudLog.Filter(log, ["Questionable"], null, ["BossMod", "BossModReborn"]);

        Assert.Equal(2, kept.Count);
        Assert.EndsWith("BossModReborn.dll", kept[1], StringComparison.Ordinal);
    }

    [Fact]
    public void DalamudLog_Since_DropsOlder()
    {
        string[] log =
        [
            "2026-12-28 09:59:59.000 +01:00 [ERR] [Questionable] old error",
            "   at Old.Stack()",
            "2026-12-28 09:59:59.000 +01:00 [INF] [LocalPlugin] Loading BossMod.dll",
            "2026-12-28 10:00:00.000 +01:00 [INF] [Questionable] on time",
            "2026-12-28 17:00:00.000 +08:00 [INF] [MappingTheRealm] same moment elsewhere",
            "10:00:00.000 [INF] [Questionable] no date",
        ];

        List<string> kept = DalamudLog.Filter(log, ["Questionable", "MappingTheRealm"], null, ["BossMod"],
            new(2026, 12, 28, 10, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal([log[2], log[3], log[4], log[5]], kept);
    }

    [Fact]
    public void Summary_HasMtrDetails()
    {
        string json = TroubleshootingReport.Json(new() { MtrVersion = "2.0.0.5", FailureCode = "NoRoute", TargetTerritory = 153 }, []);

        Assert.Contains("\"mtrVersion\": \"2.0.0.5\"", json, StringComparison.Ordinal);
        Assert.Contains("\"failureCode\": \"NoRoute\"", json, StringComparison.Ordinal);
        Assert.Contains("\"targetTerritory\": 153", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RecentLog_LinesKeepDebug()
    {
        using RecentLog log = new(x => x[(x.LastIndexOf('.') + 1)..]);
        ILogger logger = log.CreateLogger("Questionable.Controller.QuestController");

        logger.LogTrace("too chatty");
        logger.LogDebug("step {Step}", 2);

        string line = Assert.Single(log.GetLines());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2} \[DBG\] \[Questionable\] QuestController: step 2$", line);
        Assert.Empty(log.GetEntries());
    }

    [Fact]
    public void TravelSettings_OnlyListedRows()
    {
        const string json = """
            {"StayInZone": false, "UseMount": true, "MountId": 1, "MinRunDistance": 30, "ExcludedAetheryteIds": [222]}
            """;

        string text = TroubleshootingReport.TravelSettings(json);

        Assert.Contains("settings\n  UseMount: true\n  MountId: 1\n  MinRunDistance: 30\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("222", text, StringComparison.Ordinal);
        Assert.DoesNotContain("StayInZone", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FailedRoutes_NewestOwnTen()
    {
        IEnumerable<string> reports = Enumerable.Range(1, 12)
            .Select(x => string.Create(CultureInfo.InvariantCulture, $"route report\nCaller: Questionable\nFrom: Alt Name {x};"))
            .Prepend("route report\nCaller: AutoDuty\n");

        string text = TroubleshootingReport.FailedRoutes(reports, ["Alt Name"])!;

        Assert.DoesNotContain("AutoDuty", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Alt Name", text, StringComparison.Ordinal);
        Assert.Contains("(hidden) 10;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("(hidden) 11;", text, StringComparison.Ordinal);
        Assert.Null(TroubleshootingReport.FailedRoutes([], []));
    }

    [Theory]
    [InlineData("ABC123", true, "#mtr-reports")]
    [InlineData(null, true, "#mtr-reports")]
    [InlineData("ABC123", false, "#questionable-issues")]
    [InlineData(null, false, "#questionable-issues")]
    public void ErrorMessage_NamesForum(string? code, bool mtr, string forum) =>
        Assert.Contains(forum, QuickAccessComponent.ErrorMessage(code, "file.zip", mtr), StringComparison.Ordinal);

    [Fact]
    public void ReportFile_HidesNames() =>
        Assert.DoesNotContain("Alt Name", TroubleshootingReport.LogText(
            ["[Questionable] Coming back to Alt Name@World"], ["Alt Name"]), StringComparison.Ordinal);
}
