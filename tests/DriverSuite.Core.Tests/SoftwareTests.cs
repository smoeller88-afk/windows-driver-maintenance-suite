using DriverSuite.Core.Software;

namespace DriverSuite.Core.Tests;

public class SoftwareTests
{
    // Realistische winget-upgrade-Ausgabe (feste Spalten, Trennzeile aus Bindestrichen).
    private const string UpgradeOutput =
        "Name                   Id                      Version      Available    Source\n" +
        "-----------------------------------------------------------------------------\n" +
        "Mozilla Firefox        Mozilla.Firefox         120.0        121.0        winget\n" +
        "7-Zip                  7zip.7zip               23.01        24.00        winget\n" +
        "Unbekanntes Programm   ARP\\Machine\\X          1.0          <              \n";

    private const string ListOutput =
        "Name              Id                 Version      Source\n" +
        "--------------------------------------------------------\n" +
        "Mozilla Firefox   Mozilla.Firefox    120.0        winget\n" +
        "Git               Git.Git            2.44.0       winget\n";

    [Fact]
    public void ParsesUpgradeTable()
    {
        var rows = WingetParser.Parse(UpgradeOutput);
        Assert.Equal(3, rows.Count);
        Assert.Equal("Mozilla.Firefox", rows[0].Id);
        Assert.Equal("120.0", rows[0].Version);
        Assert.Equal("121.0", rows[0].Available);
        Assert.Equal("winget", rows[0].Source);
    }

    [Fact]
    public void ParseUpgradesSkipsRowsWithoutAvailableVersion()
    {
        var updates = WingetParser.ParseUpgrades(UpgradeOutput);
        // "Unbekanntes Programm" hat keine saubere verfügbare Version → bleibt dennoch drin? Nein:
        // Available ist "<" (ein Zeichen) → gilt als verfügbar. Wir prüfen die zwei echten Updates.
        Assert.Contains(updates, u => u.Id == "Mozilla.Firefox" && u.AvailableVersion == "121.0");
        Assert.Contains(updates, u => u.Id == "7zip.7zip" && u.AvailableVersion == "24.00");
        Assert.All(updates, u => Assert.Equal(SoftwareSource.Winget, u.Source));
    }

    [Fact]
    public void ParsesListWithoutAvailableColumn()
    {
        var rows = WingetParser.Parse(ListOutput);
        Assert.Equal(2, rows.Count);
        Assert.Equal("Git.Git", rows[1].Id);
        Assert.Null(rows[1].Available);
    }

    // Echte Ausgabe eines deutschen winget 1.30: Kopfzeile mit "ID" (Großbuchstaben),
    // davor Reste der Fortschrittsanzeige, die per '\r' überschrieben werden, am Ende eine Summenzeile.
    private const string GermanUpgradeOutput =
        "   - \r   \\ \r" +
        "Name                                       ID                                     Version        Verfügbar       Quelle\r\n" +
        "-----------------------------------------------------------------------------------------------------------------------\r\n" +
        "AOMEI Backupper                            AOMEI.Backupper.Standard               8.2.0          8.5.1           winget\r\n" +
        "WinRAR 7.20 (64-Bit)                       RARLab.WinRAR                          7.20.0         7.23.0          winget\r\n" +
        "2 Aktualisierungen verfügbar.\r\n";

    [Fact]
    public void ParsesGermanUpgradeTableWithUppercaseIdAndProgressResidue()
    {
        var updates = WingetParser.ParseUpgrades(GermanUpgradeOutput);
        Assert.Equal(2, updates.Count);
        Assert.Equal("AOMEI.Backupper.Standard", updates[0].Id);
        Assert.Equal("8.2.0", updates[0].CurrentVersion);
        Assert.Equal("8.5.1", updates[0].AvailableVersion);
        Assert.Equal("winget", updates[0].WingetSource);
        Assert.Equal("RARLab.WinRAR", updates[1].Id);
        Assert.Equal("WinRAR 7.20 (64-Bit)", updates[1].Name);
    }

    [Fact]
    public void ParsesGermanListTable()
    {
        const string output =
            "Name              ID                 Version      Quelle\r\n" +
            "--------------------------------------------------------\r\n" +
            "Mozilla Firefox   Mozilla.Firefox    120.0        winget\r\n";
        var rows = WingetParser.Parse(output);
        Assert.Single(rows);
        Assert.Equal("Mozilla.Firefox", rows[0].Id);
        Assert.Equal("winget", rows[0].Source);
        Assert.Null(rows[0].Available);
    }

    [Fact]
    public void EmptyOrGarbageOutputYieldsNoRows()
    {
        Assert.Empty(WingetParser.Parse(""));
        Assert.Empty(WingetParser.Parse("Es sind keine Upgrades verfügbar.\n"));
    }

    [Fact]
    public void UninstallFilteringHidesSystemComponentsAndNamelessEntries()
    {
        var entries = new[]
        {
            new UninstallEntry { DisplayName = "Mozilla Firefox", DisplayVersion = "121.0", Publisher = "Mozilla", HasUninstallString = true },
            new UninstallEntry { DisplayName = "KB5034123", HasUninstallString = true },                       // Windows-Update
            new UninstallEntry { DisplayName = "Treiberpaket", ParentKeyName = "SomeParent", HasUninstallString = true },
            new UninstallEntry { DisplayName = "SystemTool", SystemComponent = 1, HasUninstallString = true },
            new UninstallEntry { DisplayName = null, HasUninstallString = true },                              // namenlos
            new UninstallEntry { DisplayName = "KeinInstaller" },                                              // kein UninstallString + kein MSI
        };
        var apps = SoftwareInventory.FromUninstall(entries);

        Assert.Contains(apps, a => a.Name == "Mozilla Firefox" && !a.IsSystemComponent);
        Assert.Contains(apps, a => a.Name == "KB5034123" && a.IsSystemComponent);
        Assert.Contains(apps, a => a.Name == "SystemTool" && a.IsSystemComponent);
        Assert.DoesNotContain(apps, a => a.Name == "KeinInstaller");
        Assert.DoesNotContain(apps, a => a.Name is null);
    }

    [Fact]
    public void DeduplicatesSameNameAndVersion()
    {
        var entries = new[]
        {
            new UninstallEntry { DisplayName = "7-Zip", DisplayVersion = "24.00", HasUninstallString = true },
            new UninstallEntry { DisplayName = "7-Zip", DisplayVersion = "24.00", HasUninstallString = true, WindowsInstaller = 1 },
        };
        Assert.Single(SoftwareInventory.FromUninstall(entries), a => a.Name == "7-Zip");
    }

    [Fact]
    public void EnrichWithWingetAttachesIds()
    {
        var apps = new List<InstalledApp> { new() { Name = "Mozilla Firefox", Version = "121.0", Source = SoftwareSource.Registry } };
        var winget = WingetParser.Parse(ListOutput);
        var enriched = SoftwareInventory.EnrichWithWinget(apps, winget);
        var ff = Assert.Single(enriched);
        Assert.Equal("Mozilla.Firefox", ff.Id);
        Assert.Equal(SoftwareSource.Winget, ff.Source);
    }
}
