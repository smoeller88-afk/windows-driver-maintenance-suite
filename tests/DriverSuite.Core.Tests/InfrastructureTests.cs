using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using DriverSuite.Core.Analysis;
using DriverSuite.Core.Download;
using DriverSuite.Core.History;
using DriverSuite.Core.Install;
using DriverSuite.Core.Logging;
using DriverSuite.Core.Models;
using DriverSuite.Core.Reports;
using DriverSuite.Core.Settings;
using static DriverSuite.Core.Tests.TestData;

namespace DriverSuite.Core.Tests;

public class DownloadTests : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly string _prefix;
    private readonly byte[] _payload = RandomNumberGenerator.GetBytes(300_000);
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("dl");
    private int _requests;
    private bool _failFirst;

    public DownloadTests()
    {
        var port = FreePort();
        _prefix = $"http://127.0.0.1:{port}/";
        _listener.Prefixes.Add(_prefix);
        _listener.Start();
        _ = Task.Run(ServeAsync);
    }

    private async Task ServeAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            var n = Interlocked.Increment(ref _requests);
            try
            {
                if (_failFirst && n == 1) { ctx.Response.StatusCode = 503; ctx.Response.Close(); continue; }
                var range = ctx.Request.Headers["Range"];
                var start = 0;
                if (range is not null && range.StartsWith("bytes="))
                {
                    start = int.Parse(range[6..].TrimEnd('-'));
                    ctx.Response.StatusCode = 206;
                    ctx.Response.AddHeader("Content-Range", $"bytes {start}-{_payload.Length - 1}/{_payload.Length}");
                }
                ctx.Response.ContentLength64 = _payload.Length - start;
                await ctx.Response.OutputStream.WriteAsync(_payload.AsMemory(start));
                ctx.Response.Close();
            }
            catch (HttpListenerException) { }
        }
    }

    private DownloadManager Manager(int attempts = 3) => new(new HttpClient(), new DownloadPolicy
    {
        RequireHttps = false,
        AllowedHosts = new HashSet<string> { "127.0.0.1" },
        MaxAttempts = attempts,
        InitialBackoff = TimeSpan.FromMilliseconds(10),
    });

    private string Sha256 => Convert.ToBase64String(SHA256.HashData(_payload));

    [Fact]
    public async Task DownloadsAndVerifiesSha256()
    {
        var target = Path.Combine(_dir.FullName, "a.cab");
        var r = await Manager().DownloadAsync(new DownloadRequest(new Uri(_prefix + "a.cab"), target, Sha256), null, CancellationToken.None);
        Assert.True(r.Success, r.Error);
        Assert.Equal(_payload, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task RejectsChecksumMismatchAndDeletesFile()
    {
        var target = Path.Combine(_dir.FullName, "b.cab");
        var wrong = Convert.ToBase64String(new byte[32]);
        var r = await Manager(attempts: 2).DownloadAsync(new DownloadRequest(new Uri(_prefix + "b.cab"), target, wrong), null, CancellationToken.None);
        Assert.False(r.Success);
        Assert.Contains("Prüfsumme", r.Error);
        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task ResumesPartialDownload()
    {
        var target = Path.Combine(_dir.FullName, "c.cab");
        File.WriteAllBytes(target + ".part", _payload[..100_000]);
        var r = await Manager().DownloadAsync(new DownloadRequest(new Uri(_prefix + "c.cab"), target, Sha256), null, CancellationToken.None);
        Assert.True(r.Success, r.Error);
        Assert.Equal(_payload, File.ReadAllBytes(target));
    }

    [Fact]
    public async Task RetriesAfterServerError()
    {
        _failFirst = true;
        var target = Path.Combine(_dir.FullName, "d.cab");
        var r = await Manager().DownloadAsync(new DownloadRequest(new Uri(_prefix + "d.cab"), target, Sha256), null, CancellationToken.None);
        Assert.True(r.Success, r.Error);
        Assert.Equal(2, r.Attempts);
    }

    [Fact]
    public async Task DefaultPolicyRejectsUntrustedHostsHttpAndMissingChecksum()
    {
        var m = new DownloadManager(new HttpClient());
        var t = Path.Combine(_dir.FullName, "x");
        Assert.Contains("keine freigegebene", (await m.DownloadAsync(new(new Uri("https://example-driver-portal.test/x.exe"), t, Sha256), null, default)).Error);
        Assert.Contains("Unsichere", (await m.DownloadAsync(new(new Uri("http://catalog.s.download.windowsupdate.com/x.cab"), t, Sha256), null, default)).Error);
        Assert.Contains("Prüfsumme", (await m.DownloadAsync(new(new Uri("https://catalog.s.download.windowsupdate.com/x.cab"), t), null, default)).Error);
    }

    [Fact]
    public async Task CancellationStopsDownload()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Manager().DownloadAsync(new DownloadRequest(new Uri(_prefix + "e.cab"), Path.Combine(_dir.FullName, "e.cab"), Sha256), null, cts.Token));
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
        try { _dir.Delete(true); } catch (IOException) { }
    }
}

public class PersistenceTests
{
    [Fact]
    public void HistoryRoundTripSurvivesCorruptLine()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".jsonl");
        try
        {
            var store = new DriverHistoryStore(file);
            store.Append(new DriverHistoryEntry { DeviceName = "LAN", DeviceInstanceId = "PCI\\1", Source = "WindowsUpdate", OldVersion = "1.0", NewVersion = "2.0", Outcome = InstallOutcome.SuccessRebootRequired, RebootRequired = true });
            File.AppendAllText(file, "{\"kaputt\":\n");
            store.Append(new DriverHistoryEntry { DeviceName = "WLAN", DeviceInstanceId = "PCI\\2", Source = "LocalRepository", Outcome = InstallOutcome.Failed, ErrorCode = 5, ErrorMessage = "Zugriff verweigert" });
            var all = store.ReadAll();
            Assert.Equal(2, all.Count);
            Assert.Contains(all, e => e.RebootRequired && e.NewVersion == "2.0");
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void SettingsFallBackToDefaultsWhenCorrupt()
    {
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(file, "{ nicht json");
            var s = AppSettings.Load(file);
            Assert.Equal(InstallMode.AskEveryTime, s.InstallMode);
            s.InstallMode = InstallMode.Mixed;
            s.LocalRepositoryFolders.Add(@"E:\Treiber");
            s.Save(file);
            var again = AppSettings.Load(file);
            Assert.Equal(InstallMode.Mixed, again.InstallMode);
            Assert.Single(again.LocalRepositoryFolders);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void PortableModeStoresDataNextToExe()
    {
        var dir = Directory.CreateTempSubdirectory("exe");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "portable.flag"), "");
            var p = new AppPaths(dir.FullName);
            Assert.True(p.IsPortable);
            Assert.Equal(Path.Combine(dir.FullName, "Daten"), p.DataRoot);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void LogWritesTextAndJson()
    {
        var dir = Directory.CreateTempSubdirectory("log");
        try
        {
            using var log = new AppLog(dir.FullName);
            LogEntry? seen = null;
            log.EntryWritten += e => seen = e;
            log.Error(LogCategory.Installation, "Fehlgeschlagen", "Details", 3010);
            Assert.NotNull(seen);
            var text = File.ReadAllText(log.TextLogPath(DateTimeOffset.Now));
            Assert.Contains("[FEHLER] [Installation] Fehlgeschlagen (Code 3010, 0x00000BC2)", text);
            Assert.Contains("\"Category\":", File.ReadAllText(log.JsonLogPath(DateTimeOffset.Now)));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SnapshotRoundTripAndHtmlReportEscapes()
    {
        var device = IntelI225(Driver("1.0.0.0", new(2020, 1, 1)));
        var evil = new DeviceInfo { InstanceId = "X\\1", FriendlyName = "<script>alert(1)</script>", HardwareIds = ["PCI\\VEN_1234&DEV_5678"], ProblemCode = 28 };
        var analyses = DriverAnalyzer.Analyze([device, evil], []);
        var snap = new ScanSnapshot { System = new SystemInfo { Model = "Testmodell", Os = Win11_24H2 }, Devices = [device, evil], Analysis = analyses.Select(DeviceAnalysisSummary.From).ToList() };
        var back = ScanSnapshot.FromJson(snap.ToJson())!;
        Assert.Equal(2, back.Devices.Count);
        Assert.Equal(device.HardwareIds, back.Devices[0].HardwareIds);
        var html = HtmlReport.Build(snap, analyses);
        Assert.DoesNotContain("<script>alert", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("Testmodell", html);
    }

    [Theory]
    [InlineData(0, InstallOutcome.Success, false)]
    [InlineData(3010, InstallOutcome.SuccessRebootRequired, true)]
    [InlineData(259, InstallOutcome.NotApplicable, false)]
    [InlineData(5, InstallOutcome.Failed, false)]
    [InlineData(unchecked((int)0xE0000242), InstallOutcome.Failed, false)]
    public void InterpretsPnpUtilExitCodes(int code, InstallOutcome outcome, bool reboot)
    {
        var r = PnpUtilExitCodes.Interpret(code);
        Assert.Equal(outcome, r.Outcome);
        Assert.Equal(reboot, r.Reboot);
    }
}
