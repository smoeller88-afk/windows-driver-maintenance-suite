using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Sources;

public sealed class DriverSearchContext
{
    public required IReadOnlyList<DeviceInfo> Devices { get; init; }
    public required SystemInfo System { get; init; }
    public IProgress<string>? Status { get; init; }
}

public sealed record SourceSearchResult(string SourceName, IReadOnlyList<DriverCandidate> Candidates, string? Error, TimeSpan Duration);

/// <summary>Eine offizielle Treiberquelle.</summary>
public interface IDriverSource
{
    string Name { get; }
    DriverSourceKind Kind { get; }
    bool RequiresInternet { get; }
    Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct);
}

/// <summary>Fragt mehrere Quellen ab; ein Fehler in einer Quelle bricht die anderen nicht ab.</summary>
public static class DriverSourceAggregator
{
    public static async Task<IReadOnlyList<SourceSearchResult>> SearchAllAsync(
        IEnumerable<IDriverSource> sources, DriverSearchContext context, bool online, TimeSpan perSourceTimeout, CancellationToken ct)
    {
        var tasks = sources.Select(async s =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (s.RequiresInternet && !online)
                return new SourceSearchResult(s.Name, [], "Keine Internetverbindung – Quelle übersprungen.", TimeSpan.Zero);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(perSourceTimeout);
            try
            {
                context.Status?.Report($"Suche in: {s.Name}");
                var result = await s.FindAsync(context, cts.Token).ConfigureAwait(false);
                return new SourceSearchResult(s.Name, result, null, sw.Elapsed);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new SourceSearchResult(s.Name, [], $"Zeitüberschreitung nach {perSourceTimeout.TotalSeconds:0} s.", sw.Elapsed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new SourceSearchResult(s.Name, [], ex.Message, sw.Elapsed);
            }
        });
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }
}
