namespace DriverSuite.Core.Backup;

/// <summary>Verbindliche Ordnerstruktur einer Treibersicherung (Spezifikation 4.2 / 4.3).</summary>
public sealed class BackupLayout(string root)
{
    public const string RootFolderName = "PC_Treiber_Backup";
    public const string LauncherFileName = "Wiederherstellung_Starten.exe";
    public const string ManifestFileName = "backup.json";
    public const string ChecksumFileName = "pruefsummen.sha256";
    public const string ReportFileName = "Wiederherstellungsbericht.html";

    public string Root { get; } = Path.GetFullPath(root);
    public string Drivers => Path.Combine(Root, "Treiber");
    public string NetworkDrivers => Path.Combine(Root, "Netzwerk_Notfalltreiber");
    public string HardwareInfo => Path.Combine(Root, "Hardwareinformationen");
    public string HardwareIds => Path.Combine(Root, "Hardware_IDs");
    public string DriverVersions => Path.Combine(Root, "Treiberversionen");
    public string VendorInfo => Path.Combine(Root, "Herstellerinformationen");
    public string BackupInfo => Path.Combine(Root, "Backup_Informationen");
    public string Logs => Path.Combine(Root, "Protokolle");
    public string Report => Path.Combine(Root, ReportFileName);
    public string Launcher => Path.Combine(Root, LauncherFileName);
    public string Manifest => Path.Combine(BackupInfo, ManifestFileName);
    public string Checksums => Path.Combine(BackupInfo, ChecksumFileName);

    public IEnumerable<string> AllFolders => [Drivers, NetworkDrivers, HardwareInfo, HardwareIds, DriverVersions, VendorInfo, BackupInfo, Logs];

    public void Create()
    {
        foreach (var f in AllFolders) Directory.CreateDirectory(f);
    }

    /// <summary>Ist der Ordner eine (vermutlich) gültige Sicherung?</summary>
    public static bool LooksLikeBackup(string folder) =>
        File.Exists(Path.Combine(folder, "Backup_Informationen", ManifestFileName));

    /// <summary>Sucht Sicherungen in einem Laufwerk/Ordner: direkt, als PC_Treiber_Backup-Unterordner oder eine Ebene tiefer.</summary>
    public static IReadOnlyList<string> FindBackups(string searchRoot, int maxDepth = 2)
    {
        var found = new List<string>();
        void Walk(string dir, int depth)
        {
            if (LooksLikeBackup(dir)) { found.Add(Path.GetFullPath(dir)); return; }
            if (depth >= maxDepth) return;
            IEnumerable<string> subs;
            try { subs = Directory.EnumerateDirectories(dir); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return; }
            foreach (var s in subs)
            {
                var name = Path.GetFileName(s);
                if (name.StartsWith('$') || name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
                Walk(s, depth + 1);
            }
        }
        if (Directory.Exists(searchRoot)) Walk(searchRoot, 0);
        return found;
    }

    /// <summary>Dateisystemtauglicher Ordnername.</summary>
    public static string SafeName(string s, int max = 60)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|', '(', ')', ' ']).ToHashSet();
        var clean = new string(s.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray());
        clean = string.Join("_", clean.Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        clean = clean.Trim('.', '_');
        if (clean.Length == 0) clean = "Treiber";
        return clean.Length > max ? clean[..max] : clean;
    }
}
