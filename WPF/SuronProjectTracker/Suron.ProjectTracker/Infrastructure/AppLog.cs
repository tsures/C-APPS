using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using System.Threading;

namespace Suron.ProjectTracker.Infrastructure;

/// <summary>Local diagnostic and user-action log, independent of the SQLite audit table.</summary>
public static class AppLog
{
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private const int RetentionDays = 30;
    private static readonly object Gate = new();
    private static readonly string SessionId = Guid.NewGuid().ToString("N");
    private static readonly AsyncLocal<string?> CurrentOperation = new();
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };
    private static long _sequence;
    private static int _part = 1;
    private static string _fileDate = string.Empty;
    private static bool _useFallback;
    private static bool _primaryPrepared;
    private static bool _fallbackPrepared;

    public static void Debug(string operation, string message) => Write("DEBUG", operation, message);
    public static void Info(string operation, string message) => Write("INFO", operation, message);
    public static void Warn(string operation, string message, Exception? exception = null) =>
        Write("WARN", operation, message, exception);
    public static void Error(string operation, string message, Exception exception) =>
        Write("ERROR", operation, message, exception);
    public static void Fatal(string operation, string message, Exception exception) =>
        Write("FATAL", operation, message, exception);

    public static Operation Begin(string name, string context = "", string level = "INFO") =>
        new(name, context, level);

    private static void Write(string level, string operation, string message, Exception? exception = null)
    {
        // Diagnostics must never prevent an existing application operation from completing.
        try
        {
            lock (Gate)
            {
                var now = DateTimeOffset.UtcNow;
                var line = JsonSerializer.Serialize(new
                {
                    timestampUtc = now.ToString("O"),
                    sequence = ++_sequence,
                    level,
                    sessionId = SessionId,
                    operationId = CurrentOperation.Value,
                    processId = Environment.ProcessId,
                    threadId = Environment.CurrentManagedThreadId,
                    user = Environment.UserName,
                    machine = Environment.MachineName,
                    operation,
                    message = Redact(message),
                    exception = Redact(exception?.ToString())
                }, JsonOptions) + Environment.NewLine;

                if (!_useFallback)
                {
                    try
                    {
                        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "Suron", "ProjectTracker", "Logs");
                        Append(directory, now, line, ref _primaryPrepared);
                        return;
                    }
                    catch (Exception ex)
                    {
                        _useFallback = true;
                        System.Diagnostics.Trace.WriteLine($"ProjectTracker primary log unavailable: {ex.Message}");
                    }
                }

                try
                {
                    var directory = Path.Combine(Path.GetTempPath(), "Suron", "ProjectTracker", "Logs");
                    Append(directory, now, line, ref _fallbackPrepared);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Trace.WriteLine($"ProjectTracker fallback log unavailable: {ex.Message}");
                    System.Diagnostics.Trace.WriteLine(line);
                }
            }
        }
        catch
        {
            // Never recursively log failures of the logger itself.
        }
    }

    private static string? Redact(string? value)
    {
        if (value is null) return null;
        // Library exception messages can contain URLs or credential assignments.
        // Preserve the exception type, stack trace and safe operational context.
        value = Regex.Replace(value, @"(?i)\b(?:https?://|onenote:)[^\s""'<>]+", "[URL redacted]");
        value = Regex.Replace(value, @"(?i)\b(?:password|pwd|access[_-]?token|refresh[_-]?token|client[_-]?secret|api[_-]?key)\s*[:=]\s*(?:""[^""]*""|'[^']*'|[^;\s,]+)", "[credential redacted]");
        return Regex.Replace(value, @"(?i)\b(?:Bearer|Basic)\s+[A-Za-z0-9+/_.=~-]+", "[authorization redacted]");
    }

    private static void Append(string directory, DateTimeOffset now, string line, ref bool prepared)
    {
        if (!prepared)
        {
            Directory.CreateDirectory(directory);
            Cleanup(directory, now.UtcDateTime);
            prepared = true;
        }
        var date = now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        if (_fileDate != date)
        {
            _fileDate = date;
            _part = 1;
        }
        var file = Path.Combine(directory, $"tracker-{date}-{SessionId}-{_part:D3}.jsonl");
        while (File.Exists(file) && new FileInfo(file).Length + Utf8.GetByteCount(line) > MaxFileBytes)
        {
            _part++;
            file = Path.Combine(directory, $"tracker-{date}-{SessionId}-{_part:D3}.jsonl");
        }
        // Each record is written and closed immediately; there is no in-memory log queue to lose on a crash.
        File.AppendAllText(file, line, Utf8);
    }

    private static void Cleanup(string directory, DateTime nowUtc)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "tracker-*.jsonl"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < nowUtc.AddDays(-RetentionDays))
                        File.Delete(file);
                }
                catch { /* Retention is best effort. */ }
            }
        }
        catch { /* Retention must not interfere with recording new events. */ }
    }

    public sealed class Operation : IDisposable
    {
        private readonly string _name;
        private readonly string _context;
        private readonly string _level;
        private readonly string? _parentId;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private bool _finished;
        private bool _disposed;

        internal Operation(string name, string context, string level)
        {
            _name = name;
            _context = context;
            _level = level;
            _parentId = CurrentOperation.Value;
            CurrentOperation.Value = Guid.NewGuid().ToString("N");
            Write(level, name, $"START {context}; parentOperationId={_parentId ?? "none"}");
        }

        public string Stage { get; set; } = "initializing";

        public void Complete(string details = "")
        {
            _finished = true;
            Write(_level, _name, $"SUCCESS elapsedMs={_watch.ElapsedMilliseconds}; {_context}; {details}");
        }

        public void Fail(Exception exception)
        {
            _finished = true;
            Write("ERROR", _name, $"FAILED elapsedMs={_watch.ElapsedMilliseconds}; stage={Stage}; {_context}", exception);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_finished)
                Write("WARN", _name, $"EXIT without completion elapsedMs={_watch.ElapsedMilliseconds}; stage={Stage}; {_context}");
            CurrentOperation.Value = _parentId;
        }
    }
}
