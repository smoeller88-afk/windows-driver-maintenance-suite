using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using DriverSuite.Core.Identification;

namespace DriverSuite.Core.Download;

public sealed record DownloadRequest(Uri Url, string TargetPath, string? ExpectedSha256Base64 = null, string? ExpectedSha1Base64 = null, long? ExpectedSize = null);

public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, int Attempt)
{
    public double? Fraction => TotalBytes is > 0 ? (double)BytesReceived / TotalBytes.Value : null;
}

public sealed record DownloadResult(bool Success, string? FilePath, string? Sha256Base64, string? Error, int Attempts);

public sealed class DownloadPolicy
{
    /// <summary>Nur HTTPS erlauben (Standard). Für Tests abschaltbar.</summary>
    public bool RequireHttps { get; init; } = true;
    /// <summary>Erlaubte Hosts. Standard: offizielle Hersteller- und Microsoft-Domains.</summary>
    public IReadOnlySet<string> AllowedHosts { get; init; } = VendorRegistry.TrustedHosts;
    public int MaxAttempts { get; init; } = 4;
    public TimeSpan AttemptTimeout { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromSeconds(2);
    /// <summary>Prüfsumme ist Pflicht (Standard). Ohne Prüfsumme wird der Download abgelehnt.</summary>
    public bool RequireChecksum { get; init; } = true;

    public string? Validate(Uri url)
    {
        if (RequireHttps && url.Scheme != Uri.UriSchemeHttps) return $"Unsichere Verbindung ({url.Scheme}) abgelehnt.";
        if (!AllowedHosts.Contains(url.Host)) return $"Host {url.Host} ist keine freigegebene offizielle Downloadquelle.";
        return null;
    }
}

/// <summary>
/// Download mit Wiederaufnahme (HTTP-Range auf .part-Datei), Wiederholungen mit Backoff,
/// Zeitüberschreitung, Abbruch und Prüfsummenkontrolle (SHA-256 bevorzugt, sonst SHA-1).
/// </summary>
public sealed class DownloadManager(HttpClient http, DownloadPolicy? policy = null)
{
    private readonly DownloadPolicy _policy = policy ?? new DownloadPolicy();

    public async Task<DownloadResult> DownloadAsync(DownloadRequest request, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        if (_policy.Validate(request.Url) is { } policyError) return new(false, null, null, policyError, 0);
        if (_policy.RequireChecksum && request.ExpectedSha256Base64 is null && request.ExpectedSha1Base64 is null)
            return new(false, null, null, "Keine Prüfsumme der Quelle bekannt – Download aus Sicherheitsgründen abgelehnt.", 0);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(request.TargetPath))!);
        var part = request.TargetPath + ".part";

        // Bereits vollständig vorhanden und gültig?
        if (File.Exists(request.TargetPath) && await VerifyAsync(request.TargetPath, request, ct).ConfigureAwait(false) is (true, var existingHash, _))
            return new(true, request.TargetPath, existingHash, null, 0);

        string? lastError = null;
        var backoff = _policy.InitialBackoff;
        for (var attempt = 1; attempt <= _policy.MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                attemptCts.CancelAfter(_policy.AttemptTimeout);
                await DownloadOnceAsync(request, part, attempt, progress, attemptCts.Token).ConfigureAwait(false);

                var (ok, hash, err) = await VerifyAsync(part, request, ct).ConfigureAwait(false);
                if (!ok)
                {
                    File.Delete(part); // beschädigt → vollständig neu laden
                    lastError = err;
                    continue;
                }
                File.Move(part, request.TargetPath, overwrite: true);
                return new(true, request.TargetPath, hash, null, attempt);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { lastError = "Zeitüberschreitung beim Download."; }
            catch (HttpRequestException ex) { lastError = ex.StatusCode is { } sc ? $"HTTP-Fehler {(int)sc} ({sc})." : ex.Message; if (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden) break; }
            catch (IOException ex) { lastError = ex.Message; }

            if (attempt < _policy.MaxAttempts)
            {
                await Task.Delay(backoff, ct).ConfigureAwait(false);
                backoff *= 2;
            }
        }
        return new(false, null, null, lastError ?? "Download fehlgeschlagen.", _policy.MaxAttempts);
    }

    private async Task DownloadOnceAsync(DownloadRequest request, string part, int attempt, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var req = new HttpRequestMessage(HttpMethod.Get, request.Url);
        if (existing > 0) req.Headers.Range = new RangeHeaderValue(existing, null);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

        if (existing > 0 && resp.StatusCode == HttpStatusCode.OK) existing = 0; // Server unterstützt keine Wiederaufnahme
        else if (resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable) { File.Delete(part); existing = 0; resp.EnsureSuccessStatusCode(); }
        resp.EnsureSuccessStatusCode();

        // Weiterleitungen dürfen nur auf erlaubte Hosts zeigen.
        if (resp.RequestMessage?.RequestUri is { } finalUri && _policy.Validate(finalUri) is { } redirectError)
            throw new IOException("Weiterleitung abgelehnt: " + redirectError);

        var total = resp.Content.Headers.ContentLength is { } len ? len + existing : request.ExpectedSize;
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = new FileStream(part, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        long received = existing;
        int n;
        var lastReport = Environment.TickCount64;
        while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            received += n;
            if (Environment.TickCount64 - lastReport > 200) { progress?.Report(new(received, total, attempt)); lastReport = Environment.TickCount64; }
        }
        progress?.Report(new(received, total, attempt));
    }

    public static async Task<(bool Ok, string Sha256Base64, string? Error)> VerifyAsync(string path, DownloadRequest request, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        if (request.ExpectedSize is { } size && fs.Length != size)
        {
            // Größe ist nur ein Hinweis (Katalog meldet Paketgröße); Prüfsumme entscheidet.
        }
        var sha256 = Convert.ToBase64String(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
        if (request.ExpectedSha256Base64 is { } exp256)
            return string.Equals(exp256, sha256, StringComparison.Ordinal)
                ? (true, sha256, null)
                : (false, sha256, "SHA-256-Prüfsumme stimmt nicht überein – Datei verworfen.");
        if (request.ExpectedSha1Base64 is { } exp1)
        {
            fs.Position = 0;
            var sha1 = Convert.ToBase64String(await SHA1.HashDataAsync(fs, ct).ConfigureAwait(false));
            return string.Equals(exp1, sha1, StringComparison.Ordinal)
                ? (true, sha256, null)
                : (false, sha256, "SHA-1-Prüfsumme stimmt nicht überein – Datei verworfen.");
        }
        return (true, sha256, null);
    }
}
