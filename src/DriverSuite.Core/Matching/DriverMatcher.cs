using DriverSuite.Core.Hardware;
using DriverSuite.Core.Inf;
using DriverSuite.Core.Models;

namespace DriverSuite.Core.Matching;

/// <summary>Ergebnis eines Abgleichs zwischen INF-Modell und Gerät.</summary>
public sealed record InfMatch(InfModel Model, string MatchedDeviceId, int Rank, MatchKind Kind);

/// <summary>
/// Bewertet die Übereinstimmung zwischen Gerät und Treiber nach dem Schema von Windows:
/// je weiter vorne die passende ID in der Hardware-ID-Liste des Geräts steht, desto besser.
/// </summary>
public static class DriverMatcher
{
    /// <summary>Kompatible IDs erhalten einen Rangaufschlag, wie bei Windows (0x1000).</summary>
    public const int CompatibleIdOffset = 0x1000;

    /// <summary>Rang einer ID für das Gerät oder null, wenn sie nicht passt.</summary>
    public static int? RankOf(DeviceInfo device, string id)
    {
        for (var i = 0; i < device.HardwareIds.Count; i++)
            if (HardwareId.IdEquals(device.HardwareIds[i], id)) return i;
        for (var i = 0; i < device.CompatibleIds.Count; i++)
            if (HardwareId.IdEquals(device.CompatibleIds[i], id)) return CompatibleIdOffset + i;
        return null;
    }

    public static MatchKind KindOf(DeviceInfo device, string id, int rank)
    {
        if (rank >= CompatibleIdOffset) return MatchKind.CompatibleId;
        return HardwareId.Parse(id).HasSubsystem ? MatchKind.HardwareIdWithSubsystem : MatchKind.HardwareId;
    }

    /// <summary>Findet den besten Modelleintrag eines Pakets für ein Gerät (oder null).</summary>
    public static InfMatch? Match(DeviceInfo device, IEnumerable<InfModel> models)
    {
        InfMatch? best = null;
        foreach (var m in models)
        {
            // Die Hardware-ID des Modells wird gegen alle Geräte-IDs geprüft,
            // die kompatiblen IDs des Modells (selten) wie Windows mit Aufschlag.
            foreach (var (id, extra) in new[] { (m.HardwareId, 0) }.Concat(m.CompatibleIds.Select(c => (c, CompatibleIdOffset))))
            {
                var r = RankOf(device, id);
                if (r is null) continue;
                var rank = Math.Min(r.Value + extra, CompatibleIdOffset * 2);
                if (best is null || rank < best.Rank)
                    best = new InfMatch(m, id, rank, extra > 0 ? MatchKind.CompatibleId : KindOf(device, id, r.Value));
            }
        }
        return best;
    }

    /// <summary>Rang des aktuell installierten Treibers (über MatchingDeviceId).</summary>
    public static int? InstalledRank(DeviceInfo device) =>
        device.Driver?.MatchingDeviceId is { } id ? RankOf(device, id) : null;
}
