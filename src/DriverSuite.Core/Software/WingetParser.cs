namespace DriverSuite.Core.Software;

/// <summary>Eine Zeile aus der winget-Tabellenausgabe.</summary>
public sealed record WingetRow(string Name, string Id, string Version, string? Available, string? Source);

/// <summary>
/// Parst die Tabellenausgabe von <c>winget list</c> und <c>winget upgrade</c>.
/// winget gibt feste Spalten aus: eine Kopfzeile (Name, Id, Version, [Available], [Source]),
/// darunter eine Trennzeile aus Bindestrichen, dann die Datenzeilen. Die Spaltengrenzen werden
/// aus den Startpositionen der Kopfzeilen-Begriffe bestimmt. Reine Textlogik – ohne Windows testbar.
/// </summary>
public static class WingetParser
{
    private static readonly string[] HeaderNames = ["Name", "Id", "Version", "Available", "Source", "Verfügbar", "Quelle"];

    public static IReadOnlyList<WingetRow> Parse(string output)
    {
        var rows = new List<WingetRow>();
        // winget überschreibt Fortschrittsanzeigen mit einzelnem '\r' in derselben Zeile:
        // sichtbar ist nur der Teil nach dem letzten '\r'.
        var lines = output.Replace("\r\n", "\n").Split('\n')
            .Select(l => l[(l.LastIndexOf('\r') + 1)..])
            .ToArray();

        int headerIndex = FindHeader(lines);
        if (headerIndex < 0) return rows;
        var header = lines[headerIndex];

        // Spaltenstartpositionen aus der Kopfzeile ermitteln.
        var cols = ColumnStarts(header);
        int Col(params string[] names)
        {
            foreach (var n in names)
            {
                int idx = cols.FindIndex(c => c.Title.Equals(n, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0) return idx;
            }
            return -1;
        }
        int cName = Col("Name"), cId = Col("Id"), cVer = Col("Version"), cAvail = Col("Available", "Verfügbar"), cSrc = Col("Source", "Quelle");

        for (int i = headerIndex + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (IsSeparator(line)) continue;
            if (string.IsNullOrWhiteSpace(line)) continue;
            // Fortschritts-/Hinweiszeilen (z. B. "x Upgrades verfügbar") überspringen.
            if (cols.Count > 1 && line.Length <= cols[1].Start) continue;

            string Field(int c) => c < 0 ? "" : Slice(line, cols, c);
            var name = Field(cName);
            var id = Field(cId);
            if (name.Length == 0 && id.Length == 0) continue;

            var available = cAvail < 0 ? null : NullIfEmpty(Field(cAvail));
            var source = cSrc < 0 ? null : NullIfEmpty(Field(cSrc));
            rows.Add(new WingetRow(name, id, Field(cVer), available, source));
        }
        return rows;
    }

    /// <summary>Wandelt eine upgrade-Ausgabe in konkrete App-Updates um (nur Zeilen mit verfügbarer Version).</summary>
    public static IReadOnlyList<AppUpdate> ParseUpgrades(string output)
    {
        var list = new List<AppUpdate>();
        foreach (var r in Parse(output))
        {
            if (string.IsNullOrWhiteSpace(r.Id)) continue;
            if (string.IsNullOrWhiteSpace(r.Available)) continue;
            list.Add(new AppUpdate
            {
                Name = r.Name, Id = r.Id, CurrentVersion = r.Version, AvailableVersion = r.Available,
                Source = SoftwareSource.Winget, WingetSource = r.Source,
            });
        }
        return list;
    }

    private static int FindHeader(string[] lines)
    {
        for (int i = 0; i < lines.Length - 1; i++)
        {
            var l = lines[i];
            // Groß-/Kleinschreibung ignorieren: englisches winget schreibt "Id", deutsches "ID".
            if (l.Contains("Name", StringComparison.OrdinalIgnoreCase) && l.Contains("Id", StringComparison.OrdinalIgnoreCase)
                && l.Contains("Version", StringComparison.OrdinalIgnoreCase) && IsSeparator(lines[i + 1]))
                return i;
        }
        return -1;
    }

    private static bool IsSeparator(string line)
    {
        var t = line.Trim();
        if (t.Length == 0) return false;
        foreach (var ch in t) if (ch != '-' && ch != '─') return false; // ASCII- und Box-Drawing-Striche
        return true;
    }

    private sealed record Column(string Title, int Start);

    private static List<Column> ColumnStarts(string header)
    {
        var cols = new List<Column>();
        int i = 0;
        while (i < header.Length)
        {
            if (char.IsWhiteSpace(header[i])) { i++; continue; }
            int start = i;
            while (i < header.Length && !(header[i] == ' ' && i + 1 < header.Length && header[i + 1] == ' ')) i++;
            var title = header[start..Math.Min(i, header.Length)].Trim();
            if (title.Length > 0) cols.Add(new Column(title, start));
        }
        return cols;
    }

    private static string Slice(string line, List<Column> cols, int colIndex)
    {
        int start = cols[colIndex].Start;
        if (start >= line.Length) return "";
        int end = colIndex + 1 < cols.Count ? Math.Min(cols[colIndex + 1].Start, line.Length) : line.Length;
        return line[start..end].Trim();
    }

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
