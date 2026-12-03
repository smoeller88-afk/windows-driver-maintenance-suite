namespace DriverSuite.Core.Backup;

public sealed record BackupLocation(string BackupRoot, string DriveRoot, string? DriveLabel, bool IsRemovable, long FreeBytes, long TotalBytes);

/// <summary>Findet angeschlossene Datenträger und darauf vorhandene Treibersicherungen.</summary>
public static class RemovableDrives
{
    /// <summary>Alle beschreibbaren Datenträger (Wechseldatenträger zuerst), für die Zielauswahl beim Sichern.</summary>
    public static IReadOnlyList<BackupLocation> WritableDrives()
    {
        var list = new List<BackupLocation>();
        foreach (var d in SafeDrives())
        {
            var removable = d.DriveType is DriveType.Removable;
            list.Add(new BackupLocation(d.RootDirectory.FullName, d.RootDirectory.FullName, Label(d), removable, Free(d), Total(d)));
        }
        return list.OrderByDescending(l => l.IsRemovable).ThenBy(l => l.DriveRoot).ToList();
    }

    /// <summary>Sucht auf allen (bevorzugt Wechsel-)Datenträgern nach gültigen Treibersicherungen.</summary>
    public static IReadOnlyList<BackupLocation> FindBackups(bool removableFirst = true)
    {
        var result = new List<BackupLocation>();
        foreach (var d in SafeDrives().OrderByDescending(d => d.DriveType == DriveType.Removable))
        {
            foreach (var root in BackupLayout.FindBackups(d.RootDirectory.FullName))
                result.Add(new BackupLocation(root, d.RootDirectory.FullName, Label(d), d.DriveType == DriveType.Removable, Free(d), Total(d)));
        }
        return removableFirst ? result.OrderByDescending(l => l.IsRemovable).ToList() : result;
    }

    private static IEnumerable<DriveInfo> SafeDrives()
    {
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); } catch (IOException) { yield break; }
        foreach (var d in drives)
        {
            bool ready;
            try { ready = d.IsReady && d.DriveType is DriveType.Removable or DriveType.Fixed or DriveType.Network; }
            catch (IOException) { ready = false; }
            catch (UnauthorizedAccessException) { ready = false; }
            if (ready) yield return d;
        }
    }

    private static string? Label(DriveInfo d) { try { return string.IsNullOrWhiteSpace(d.VolumeLabel) ? null : d.VolumeLabel; } catch { return null; } }
    private static long Free(DriveInfo d) { try { return d.AvailableFreeSpace; } catch { return 0; } }
    private static long Total(DriveInfo d) { try { return d.TotalSize; } catch { return 0; } }
}
