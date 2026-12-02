using DriverSuite.Core.Inf;
using DriverSuite.Core.Matching;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Sources;

/// <summary>
/// Offline-Quelle: durchsucht einen Ordner (lokales Treiberarchiv, USB-Stick, Netzlaufwerk)
/// nach INF-Paketen und gleicht deren Hardware-IDs mit den Geräten ab.
/// Signaturen werden vor der Installation durch die Windows-Schicht geprüft.
/// </summary>
public sealed class LocalRepositorySource(string rootFolder, string? displayName = null) : IDriverSource
{
    public string Name => displayName ?? $"Lokales Treiberarchiv ({rootFolder})";
    public DriverSourceKind Kind => DriverSourceKind.LocalRepository;
    public bool RequiresInternet => false;
    public string RootFolder => rootFolder;

    /// <summary>Fehler beim Lesen einzelner INF-Dateien (Pfad, Meldung).</summary>
    public List<(string Path, string Error)> ParseErrors { get; } = [];

    public Task<IReadOnlyList<DriverCandidate>> FindAsync(DriverSearchContext context, CancellationToken ct) =>
        Task.Run(() => Find(context, ct), ct);

    private IReadOnlyList<DriverCandidate> Find(DriverSearchContext context, CancellationToken ct)
    {
        var results = new List<DriverCandidate>();
        if (!Directory.Exists(rootFolder)) return results;
        var infs = Directory.EnumerateFiles(rootFolder, "*.inf", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive });
        foreach (var path in infs)
        {
            ct.ThrowIfCancellationRequested();
            InfDriverPackage pkg;
            try { pkg = InfDriverPackage.Load(path); }
            catch (Exception ex) { ParseErrors.Add((path, ex.Message)); continue; }

            var models = pkg.GetModels(context.System.Os);
            if (models.Count == 0) continue;
            foreach (var device in context.Devices)
            {
                var m = DriverMatcher.Match(device, models);
                if (m is null) continue;
                results.Add(new DriverCandidate
                {
                    DeviceInstanceId = device.InstanceId,
                    Source = DriverSourceKind.LocalRepository,
                    SourceName = Name,
                    Title = m.Model.Description,
                    Provider = pkg.Provider,
                    Version = pkg.Version,
                    Date = pkg.Date,
                    DriverClass = pkg.Class,
                    MatchedId = m.MatchedDeviceId,
                    MatchKind = m.Kind,
                    MatchRank = m.Rank,
                    OsApplicable = true,
                    Signature = SignatureState.NotVerified,
                    LocalInfPath = path,
                    InfSection = m.Model.InstallSection,
                    IsFirmware = pkg.ClassGuid == Hardware.DeviceClassifier.Firmware,
                });
            }
        }
        return results;
    }
}
