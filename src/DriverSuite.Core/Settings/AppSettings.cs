using System.Text.Json;
using System.Text.Json.Serialization;

namespace DriverSuite.Core.Settings;

public enum AppTheme
{
    /// <summary>Modernes Windows-11-Design (hell).</summary>
    Windows11,
    /// <summary>Professionelles IT-Administrator-Design (dunkel, dicht).</summary>
    Admin,
    /// <summary>Einfaches Benutzerdesign (große Schrift, klare Farben).</summary>
    Simple,
}

public enum InstallMode
{
    /// <summary>Vor jeder Installation nachfragen (Standard).</summary>
    AskEveryTime,
    /// <summary>Geeignete Standardupdates automatisch, kritische/unsichere nur nach Rückfrage.</summary>
    Mixed,
    /// <summary>Vollautomatisch – nur für ausdrücklich freigegebene, sichere Vorgänge.</summary>
    FullyAutomatic,
}

public sealed class AppSettings
{
    public InstallMode InstallMode { get; set; } = InstallMode.AskEveryTime;
    /// <summary>Gewähltes Oberflächendesign.</summary>
    public AppTheme Theme { get; set; } = AppTheme.Windows11;
    /// <summary>Offline-Modus: keine Online-Quellen (Windows Update, Katalog, Downloads). Nur lokale Archive/Sicherungen.</summary>
    public bool OfflineMode { get; set; }
    public bool UseWindowsUpdate { get; set; } = true;
    public bool UseMicrosoftUpdateCatalog { get; set; } = true;
    /// <summary>Offizielle Hersteller-/OEM-Kataloge (z. B. Dell Command Update) als Treiberquelle verwenden.</summary>
    public bool UseVendorCatalogs { get; set; } = true;
    public bool UseLocalRepositories { get; set; } = true;
    public List<string> LocalRepositoryFolders { get; set; } = [];
    public bool BackupDriverBeforeUpdate { get; set; } = true;
    public bool CreateRestorePointBeforeInstall { get; set; } = true;
    public bool AutoScanOnStart { get; set; }
    public bool ShowOptionalUpdates { get; set; } = true;
    public bool NotifyRebootRequired { get; set; } = true;
    public string? DownloadFolder { get; set; }
    public string? BackupFolder { get; set; }
    public int MaxCatalogQueries { get; set; } = 80;

    /// <summary>Effektive Nutzung der Online-Quellen – im Offline-Modus immer false.</summary>
    [JsonIgnore] public bool EffectiveUseWindowsUpdate => !OfflineMode && UseWindowsUpdate;
    [JsonIgnore] public bool EffectiveUseMicrosoftUpdateCatalog => !OfflineMode && UseMicrosoftUpdateCatalog;
    [JsonIgnore] public bool EffectiveUseVendorCatalogs => !OfflineMode && UseVendorCatalogs;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (JsonException) { /* beschädigt → Standardwerte, Datei wird beim Speichern ersetzt */ }
        catch (IOException) { }
        return new AppSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>
/// Datenablage. Portabler Modus, wenn neben der EXE eine Datei "portable.flag" liegt:
/// dann liegen alle Daten im Unterordner "Daten" neben der EXE.
/// </summary>
public sealed class AppPaths
{
    public string DataRoot { get; }
    public bool IsPortable { get; }
    public string Logs => Path.Combine(DataRoot, "Protokolle");
    public string Downloads => Path.Combine(DataRoot, "Downloads");
    public string Backups => Path.Combine(DataRoot, "Treibersicherungen");
    public string Jobs => Path.Combine(DataRoot, "Jobs");
    public string SettingsFile => Path.Combine(DataRoot, "einstellungen.json");
    public string HistoryFile => Path.Combine(DataRoot, "treiberhistorie.jsonl");
    public string Reports => Path.Combine(DataRoot, "Berichte");

    public AppPaths(string? exeFolder = null, string? overrideRoot = null)
    {
        exeFolder ??= AppContext.BaseDirectory;
        if (overrideRoot is not null) { DataRoot = overrideRoot; }
        else if (File.Exists(Path.Combine(exeFolder, "portable.flag")))
        {
            IsPortable = true;
            DataRoot = Path.Combine(exeFolder, "Daten");
        }
        else
        {
            DataRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DriverSuite");
        }
    }

    public void EnsureCreated()
    {
        foreach (var d in new[] { DataRoot, Logs, Downloads, Backups, Jobs, Reports }) Directory.CreateDirectory(d);
    }
}
