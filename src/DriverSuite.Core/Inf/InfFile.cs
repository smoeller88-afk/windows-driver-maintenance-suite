using System.Text;

namespace DriverSuite.Core.Inf;

/// <summary>
/// Minimaler, robuster INF-Parser nach der Microsoft-Spezifikation
/// (Abschnitte, Schlüssel/Werte, Kommentare, Fortsetzungszeilen, %Strings%-Ersetzung).
/// </summary>
public sealed class InfFile
{
    private readonly Dictionary<string, List<InfLine>> _sections = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

    public string? Path { get; private init; }
    public IReadOnlyCollection<string> SectionNames => _sections.Keys;

    public static InfFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return Parse(Decode(bytes), path);
    }

    /// <summary>INF-Dateien sind ANSI (Windows-1252) oder UTF-16 LE mit BOM, seltener UTF-8 mit BOM.</summary>
    public static string Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return Encoding.Latin1.GetString(bytes);
    }

    public static InfFile Parse(string text, string? path = null)
    {
        var inf = new InfFile { Path = path };
        List<InfLine>? current = null;
        var pending = new StringBuilder();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = StripComment(rawLine.TrimEnd('\r'));
            if (line.EndsWith('\\'))
            {
                pending.Append(line[..^1]);
                continue;
            }
            if (pending.Length > 0) { pending.Append(line); line = pending.ToString(); pending.Clear(); }
            line = line.Trim();
            if (line.Length == 0) continue;

            if (line.StartsWith('[') && line.Contains(']'))
            {
                var name = line[1..line.IndexOf(']')].Trim();
                if (!inf._sections.TryGetValue(name, out current))
                    inf._sections[name] = current = [];
                continue;
            }
            if (current is null) continue;
            current.Add(InfLine.Parse(line));
        }

        // Strings: Standardabschnitt, danach lokalisierte (z. B. Strings.0407) nur als Ergänzung.
        foreach (var (name, lines) in inf._sections.Where(s => s.Key.Equals("Strings", StringComparison.OrdinalIgnoreCase))
                     .Concat(inf._sections.Where(s => s.Key.StartsWith("Strings.", StringComparison.OrdinalIgnoreCase))))
        {
            foreach (var l in lines)
                if (l.Key is not null && !inf._strings.ContainsKey(l.Key))
                    inf._strings[l.Key] = l.Values.Count > 0 ? l.Values[0] : string.Empty;
        }
        return inf;
    }

    public bool HasSection(string name) => _sections.ContainsKey(name);

    public IReadOnlyList<InfLine> Section(string name) =>
        _sections.TryGetValue(name, out var l) ? l : [];

    /// <summary>Liefert den ersten Wert eines Schlüssels mit aufgelösten %Strings%.</summary>
    public string? GetValue(string section, string key)
    {
        var line = Section(section).FirstOrDefault(l => string.Equals(l.Key, key, StringComparison.OrdinalIgnoreCase));
        return line is null ? null : Expand(string.Join(",", line.Values));
    }

    public string Expand(string value)
    {
        if (!value.Contains('%')) return value;
        var sb = new StringBuilder();
        var i = 0;
        while (i < value.Length)
        {
            var start = value.IndexOf('%', i);
            if (start < 0) { sb.Append(value, i, value.Length - i); break; }
            var end = value.IndexOf('%', start + 1);
            if (end < 0) { sb.Append(value, i, value.Length - i); break; }
            sb.Append(value, i, start - i);
            var key = value[(start + 1)..end];
            if (key.Length == 0) sb.Append('%');
            else sb.Append(_strings.TryGetValue(key, out var s) ? s : value[start..(end + 1)]);
            i = end + 1;
        }
        return sb.ToString();
    }

    private static string StripComment(string line)
    {
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inQuotes = !inQuotes;
            else if (line[i] == ';' && !inQuotes) return line[..i];
        }
        return line;
    }
}

/// <summary>Eine INF-Zeile: optionaler Schlüssel und kommagetrennte Werte.</summary>
public sealed record InfLine(string? Key, IReadOnlyList<string> Values)
{
    public static InfLine Parse(string line)
    {
        string? key = null;
        var valuePart = line;
        var eq = IndexOutsideQuotes(line, '=');
        if (eq >= 0)
        {
            key = Unquote(line[..eq].Trim());
            valuePart = line[(eq + 1)..];
        }
        var values = SplitOutsideQuotes(valuePart).Select(v => Unquote(v.Trim())).ToList();
        if (values.Count == 1 && values[0].Length == 0 && key is not null) values.Clear();
        return new InfLine(key, values);
    }

    private static int IndexOutsideQuotes(string s, char c)
    {
        var q = false;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') q = !q;
            else if (s[i] == c && !q) return i;
        }
        return -1;
    }

    private static List<string> SplitOutsideQuotes(string s)
    {
        var list = new List<string>();
        var q = false;
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') q = !q;
            else if (s[i] == ',' && !q) { list.Add(s[start..i]); start = i + 1; }
        }
        list.Add(s[start..]);
        return list;
    }

    private static string Unquote(string s) =>
        s.Length >= 2 && s[0] == '"' && s[^1] == '"' ? s[1..^1].Replace("\"\"", "\"") : s;
}
