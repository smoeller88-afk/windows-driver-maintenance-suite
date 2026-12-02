using System.Text.Json;
using DriverSuite.Core.Hardware;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Sources;

/// <summary>
/// Offizielle Quelle: Microsoft Update-Katalog. Sucht nach Hardware-IDs, ermittelt die
/// Download-URL samt SHA-256-Prüfsumme. Die tatsächliche Zuordnung (INF-Hardware-ID,
/// Plattform) wird nach dem Download über die INF-Datei bestätigt.
/// </summary>
public sealed class MicrosoftUpdateCatalogSource : IDriverSource
{
    public const string BaseUrl = "https://www.catalog.update.microsoft.com/";
    private readonly HttpClient _http;
    private readonly int _maxQueries;
    private readonly int _parallelism;

    public MicrosoftUpdateCatalogSource(HttpClient http, int maxQueries = 80, int parallelism = 3)
    {
        _http = http;
        _maxQueries = maxQueries;
        _parallelism = parallelism;
    }

    public string Name => "Microsoft Update-Katalog";
    public DriverSourceKind Kind => DriverSourceKind.MicrosoftUpdateCatalog;
    public bool RequiresInternet => true;

    /// <summary>Busse, für die der Katalog sinnvoll nach Hardware-IDs durchsucht werden kann.</summary>
    private static readonly HashSet<string> SearchableBuses = new(StringComparer.OrdinalIgnoreCase)
        { "PCI", "HDAUDIO", "USB", "ACPI", "HID", "INTELAUDIO", "BTHENUM", "SWC" };

    /// <summary>Erzeugt die Suchbegriffe für ein Gerät (spezifisch zuerst).</summary>
    public static IReadOnlyList<string> QueriesFor(DeviceInfo device)
    {
        var queries = new List<string>();
        foreach (var raw in device.HardwareIds)
        {
            var id = HardwareId.Parse(raw);
            if (!SearchableBuses.Contains(id.Bus) || !id.IsSpecific) continue;
            // Revision weglassen, damit Treiber für alle Revisionen gefunden werden.
            var q = id.Bus switch
            {
                "PCI" or "HDAUDIO" => id.SubsystemId is { } s
                    ? $"{id.Bus}\\VEN_{id.VendorId}&DEV_{id.DeviceId}&SUBSYS_{s}"
                    : $"{id.Bus}\\VEN_{id.VendorId}&DEV_{id.DeviceId}",
                "USB" or "HID" => id.Interface is { } mi
                    ? $"{id.Bus}\\VID_{id.VendorId}&PID_{id.DeviceId}&MI_{mi}"
                    : $"{id.Bus}\\VID_{id.VendorId}&PID_{id.DeviceId}",
                _ => raw,
            };
            if (!queries.Contains(q, StringComparer.OrdinalIgnoreCase)) queries.Add(q);
            if (id.Bus is "PCI" or "HDAUDIO" && id.SubsystemId is not null)
            {
                var generic = $"{id.Bus}\\VEN_{id.VendorId}&DEV_{id.DeviceId}";
                if (!queries.Contains(generic, StringComparer.OrdinalIgnoreCase)) queries.Add(generic);
            }
            if (queries.Count >= 2) break;
        }
        return queries;
    }

    public async Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct)
    {
        // Geräte priorisieren: fehlende/fehlerhafte zuerst, dann Rest. Gleiche Suchbegriffe nur einmal abfragen.
        var ordered = context.Devices.Where(d => d.IsPresent)
            .OrderByDescending(d => d.ProblemCode != 0 || !d.HasDriver)
            .ThenBy(d => d.Category is DeviceCategory.SoftwareDevice or DeviceCategory.Monitor ? 1 : 0);
        var plan = new Dictionary<string, List<DeviceInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in ordered)
            foreach (var q in QueriesFor(d))
            {
                if (!plan.TryGetValue(q, out var l))
                {
                    if (plan.Count >= _maxQueries) continue;
                    plan[q] = l = [];
                }
                l.Add(d);
            }

        var results = new List<DriverCandidate>();
        using var gate = new SemaphoreSlim(_parallelism);
        var tasks = plan.Select(async kv =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                context.Status?.Report($"Microsoft Update-Katalog: {kv.Key}");
                var entries = await SearchAsync(kv.Key, ct).ConfigureAwait(false);
                var local = new List<DriverCandidate>();
                foreach (var e in entries)
                {
                    if (!e.Classification.Contains("Driver", StringComparison.OrdinalIgnoreCase)
                        && !e.Classification.Contains("Treiber", StringComparison.OrdinalIgnoreCase)
                        && !e.Classification.Contains("Firmware", StringComparison.OrdinalIgnoreCase)) continue;
                    var applies = MicrosoftUpdateCatalogParser.AppliesTo(e.Products, context.System.Os);
                    if (applies == false) continue;
                    foreach (var d in kv.Value)
                        local.Add(new DriverCandidate
                        {
                            DeviceInstanceId = d.InstanceId,
                            Source = DriverSourceKind.MicrosoftUpdateCatalog,
                            SourceName = Name,
                            Title = e.Title,
                            Version = e.Version,
                            Date = null, // "Letzte Aktualisierung" ist nicht das Treiberdatum; kommt nach dem Download aus der INF.
                            MatchedId = kv.Key,
                            MatchKind = MatchKind.Unconfirmed,
                            OsApplicable = applies,
                            Signature = SignatureState.NotVerified,
                            IsFirmware = e.Classification.Contains("Firmware", StringComparison.OrdinalIgnoreCase)
                                         || e.Title.Contains("Firmware", StringComparison.OrdinalIgnoreCase),
                            UpdateId = e.UpdateId,
                            SizeBytes = e.SizeBytes,
                            Products = e.Products,
                            Classification = e.Classification,
                        });
                }
                lock (results) results.AddRange(local);
            }
            catch (HttpRequestException ex)
            {
                context.Status?.Report($"Katalogabfrage fehlgeschlagen ({kv.Key}): {ex.Message}");
            }
            finally { gate.Release(); }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);

        // Pro Gerät und Update-ID nur einen Kandidaten behalten.
        return results.GroupBy(c => (c.DeviceInstanceId, c.UpdateId)).Select(g => g.First()).ToList();
    }

    public async Task<IReadOnlyList<CatalogEntry>> SearchAsync(string query, CancellationToken ct)
    {
        var url = BaseUrl + "Search.aspx?q=" + Uri.EscapeDataString(query);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.AcceptLanguage.ParseAdd("en-US");
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return MicrosoftUpdateCatalogParser.ParseSearchResults(html);
    }

    /// <summary>Ermittelt Download-URL und Prüfsummen für einen Katalogeintrag.</summary>
    public async Task<IReadOnlyList<CatalogFile>> GetDownloadFilesAsync(string updateId, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new[] { new { size = 0, languages = "", uidInfo = updateId, updateID = updateId } });
        using var content = new FormUrlEncodedContent([new KeyValuePair<string, string>("updateIDs", payload)]);
        using var resp = await _http.PostAsync(BaseUrl + "DownloadDialog.aspx", content, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var html = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return MicrosoftUpdateCatalogParser.ParseDownloadDialog(html);
    }
}
