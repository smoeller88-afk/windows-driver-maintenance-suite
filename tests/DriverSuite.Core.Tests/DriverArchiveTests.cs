using System.IO.Compression;
using DriverSuite.Core.Archive;

namespace DriverSuite.Core.Tests;

public class DriverArchiveTests
{
    private static string MakePackage(string root, string name, bool withInf = true)
    {
        var dir = Path.Combine(root, name);
        Directory.CreateDirectory(dir);
        if (withInf) File.WriteAllText(Path.Combine(dir, "treiber.inf"), "[Version]\nClass=Net\n");
        File.WriteAllText(Path.Combine(dir, "treiber.sys"), "binaer-" + name);
        return dir;
    }

    [Fact]
    public async Task ExportImportRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory("arch");
        try
        {
            var src = MakePackage(dir.FullName, "IntelLan");
            var zip = Path.Combine(dir.FullName, "paket.zip");
            var manifest = await DriverArchive.ExportAsync([new ArchiveSource("Intel LAN", src, "treiber.inf")], zip);
            Assert.True(File.Exists(zip));
            Assert.Single(manifest.Packages);

            var dest = Path.Combine(dir.FullName, "ziel");
            var report = await DriverArchive.ImportAsync(zip, dest);
            var r = Assert.Single(report.Results);
            Assert.Equal(ImportDecision.Imported, r.Decision);
            Assert.True(File.Exists(Path.Combine(dest, "Intel_LAN", "treiber.inf")));
            Assert.True(File.Exists(Path.Combine(dest, "Intel_LAN", "treiber.sys")));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ReimportIsDuplicate()
    {
        var dir = Directory.CreateTempSubdirectory("arch");
        try
        {
            var src = MakePackage(dir.FullName, "Audio");
            var zip = Path.Combine(dir.FullName, "p.zip");
            await DriverArchive.ExportAsync([new ArchiveSource("Audio", src, "treiber.inf")], zip);
            var dest = Path.Combine(dir.FullName, "ziel");
            await DriverArchive.ImportAsync(zip, dest);
            var again = await DriverArchive.ImportAsync(zip, dest);
            Assert.Equal(ImportDecision.Duplicate, again.Results[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task TamperedPackageIsCorrupt()
    {
        var dir = Directory.CreateTempSubdirectory("arch");
        try
        {
            var src = MakePackage(dir.FullName, "Chipset");
            var zip = Path.Combine(dir.FullName, "p.zip");
            await DriverArchive.ExportAsync([new ArchiveSource("Chipset", src, "treiber.inf")], zip);

            // Eine Paketdatei im ZIP nachträglich verändern – Prüfsumme stimmt dann nicht mehr.
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Update))
            {
                var entry = z.Entries.First(e => e.Name == "treiber.sys");
                using var s = entry.Open();
                s.SetLength(0);
                using var w = new StreamWriter(s);
                w.Write("MANIPULIERT");
            }

            var dest = Path.Combine(dir.FullName, "ziel");
            var report = await DriverArchive.ImportAsync(zip, dest);
            Assert.Equal(ImportDecision.Corrupt, report.Results[0].Decision);
            Assert.False(Directory.Exists(Path.Combine(dest, "Chipset")));
            Assert.True(report.AnyProblem);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task PackageWithoutInfIsRejected()
    {
        var dir = Directory.CreateTempSubdirectory("arch");
        try
        {
            var src = MakePackage(dir.FullName, "NoInf", withInf: false);
            var zip = Path.Combine(dir.FullName, "p.zip");
            await DriverArchive.ExportAsync([new ArchiveSource("NoInf", src, "fehlt.inf")], zip);
            var report = await DriverArchive.ImportAsync(zip, Path.Combine(dir.FullName, "ziel"));
            Assert.Equal(ImportDecision.NoInf, report.Results[0].Decision);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task NonArchiveZipIsReportedAsError()
    {
        var dir = Directory.CreateTempSubdirectory("arch");
        try
        {
            var zip = Path.Combine(dir.FullName, "fremd.zip");
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
                z.CreateEntry("irgendwas.txt");
            var report = await DriverArchive.ImportAsync(zip, Path.Combine(dir.FullName, "ziel"));
            Assert.Equal(ImportDecision.Error, report.Results[0].Decision);
        }
        finally { dir.Delete(true); }
    }
}
