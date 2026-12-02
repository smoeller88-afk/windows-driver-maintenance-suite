using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace DriverSuite.Core.Logging;

public enum LogLevel { Debug, Info, Warning, Error }

public enum LogCategory
{
    General, SystemAnalysis, Hardware, DriverSearch, Source, Download, Signature, Installation, Backup, Restore, Elevation, Reboot,
}

public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, LogCategory Category, string Message, string? Detail = null, int? ErrorCode = null);

/// <summary>
/// Protokollierung in zwei Formen: lesbares Textprotokoll (für Benutzer) und JSON-Lines
/// (technisch, maschinenlesbar). Eine Datei pro Tag. Thread-sicher.
/// </summary>
public sealed class AppLog : IDisposable
{
    private readonly string _folder;
    private readonly object _lock = new();
    private readonly ConcurrentQueue<LogEntry> _recent = new();
    private const int RecentMax = 2000;

    public event Action<LogEntry>? EntryWritten;
    public string Folder => _folder;

    public AppLog(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
    }

    public IReadOnlyCollection<LogEntry> Recent => _recent.ToArray();

    public string TextLogPath(DateTimeOffset day) => Path.Combine(_folder, $"protokoll_{day:yyyy-MM-dd}.log");
    public string JsonLogPath(DateTimeOffset day) => Path.Combine(_folder, $"protokoll_{day:yyyy-MM-dd}.jsonl");

    public void Write(LogLevel level, LogCategory category, string message, string? detail = null, int? errorCode = null)
    {
        var e = new LogEntry(DateTimeOffset.Now, level, category, message, detail, errorCode);
        _recent.Enqueue(e);
        while (_recent.Count > RecentMax && _recent.TryDequeue(out _)) { }
        try
        {
            lock (_lock)
            {
                var text = new StringBuilder()
                    .Append(e.Time.ToString("yyyy-MM-dd HH:mm:ss")).Append(" [").Append(LevelText(level)).Append("] [")
                    .Append(category).Append("] ").Append(message);
                if (errorCode is not null) text.Append($" (Code {errorCode}, 0x{errorCode:X8})");
                if (detail is not null) text.Append(Environment.NewLine).Append("    ").Append(detail.Replace("\n", "\n    "));
                File.AppendAllText(TextLogPath(e.Time), text.AppendLine().ToString(), Encoding.UTF8);
                File.AppendAllText(JsonLogPath(e.Time), JsonSerializer.Serialize(e) + "\n", Encoding.UTF8);
            }
        }
        catch (IOException) { /* Protokollfehler dürfen die Anwendung nie abstürzen lassen. */ }
        catch (UnauthorizedAccessException) { }
        EntryWritten?.Invoke(e);
    }

    public void Info(LogCategory c, string m, string? d = null) => Write(LogLevel.Info, c, m, d);
    public void Warn(LogCategory c, string m, string? d = null, int? code = null) => Write(LogLevel.Warning, c, m, d, code);
    public void Error(LogCategory c, string m, string? d = null, int? code = null) => Write(LogLevel.Error, c, m, d, code);
    public void Debug(LogCategory c, string m, string? d = null) => Write(LogLevel.Debug, c, m, d);

    public static string LevelText(LogLevel l) => l switch
    {
        LogLevel.Debug => "DEBUG", LogLevel.Info => "INFO", LogLevel.Warning => "WARNUNG", _ => "FEHLER",
    };

    public IEnumerable<string> LogFiles() =>
        Directory.EnumerateFiles(_folder, "protokoll_*.log").OrderByDescending(f => f);

    public void Dispose() { }
}
