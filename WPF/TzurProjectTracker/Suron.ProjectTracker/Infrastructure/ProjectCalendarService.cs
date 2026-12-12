using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Infrastructure;

public enum ProjectCalendarDateKind
{
    Delivery,
    FollowUp
}

/// <summary>Creates portable, date-only calendar appointments without Outlook interop.</summary>
public static class ProjectCalendarService
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private const string DateFormat = "yyyyMMdd";

    public static string BuildEvent(ProjectRecord project, ProjectCalendarDateKind kind, DateTime date)
    {
        ArgumentNullException.ThrowIfNull(project);
        date = date.Date;
        if (date == DateTime.MaxValue.Date)
            throw new ArgumentOutOfRangeException(nameof(date), "Calendar event must have a valid end date.");

        string eventType = kind switch
        {
            ProjectCalendarDateKind.Delivery => "אספקה",
            ProjectCalendarDateKind.FollowUp => "מעקב",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        string title = string.IsNullOrWhiteSpace(project.DisplayTitle) ? "פרויקט חדש" : project.DisplayTitle.Trim();
        string code = project.Code?.Trim() ?? "";
        string projectLabel = code.Length > 0 && !string.Equals(code, title, StringComparison.Ordinal)
            ? $"{code} · {title}" : title;
        string description = $"{eventType} – {projectLabel}\nתאריך: {date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";
        if (!string.IsNullOrWhiteSpace(project.CustomerName))
            description += $"\nלקוח: {project.CustomerName.Trim()}";

        // DATE values preserve the chosen calendar day regardless of time zone or DST.
        // DTEND is exclusive, so the next date makes this a one-day event.
        string[] lines =
        [
            "BEGIN:VCALENDAR",
            "VERSION:2.0",
            "PRODID:-//Tzur Project Tracker//Project Calendar//EN",
            "CALSCALE:GREGORIAN",
            "BEGIN:VEVENT",
            $"UID:{Guid.NewGuid():N}@tzur-project-tracker",
            "DTSTAMP:" + DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture),
            "DTSTART;VALUE=DATE:" + date.ToString(DateFormat, CultureInfo.InvariantCulture),
            "DTEND;VALUE=DATE:" + date.AddDays(1).ToString(DateFormat, CultureInfo.InvariantCulture),
            "SUMMARY:" + EscapeText($"{eventType} – {projectLabel}"),
            "DESCRIPTION:" + EscapeText(description),
            // A project milestone is a reminder, not a full-day busy meeting.
            "TRANSP:TRANSPARENT",
            "END:VEVENT",
            "END:VCALENDAR"
        ];
        var result = new StringBuilder();
        foreach (string line in lines) AppendFoldedLine(result, line);
        return result.ToString();
    }

    public static string SuggestedFileName(ProjectCalendarDateKind kind, DateTime date)
    {
        string prefix = kind switch
        {
            ProjectCalendarDateKind.Delivery => "Delivery",
            ProjectCalendarDateKind.FollowUp => "FollowUp",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return $"{prefix}_{date.ToString(DateFormat, CultureInfo.InvariantCulture)}.ics";
    }

    public static void SaveFile(string path, string contents)
    {
        if (!string.Equals(Path.GetExtension(path), ".ics", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The calendar file must have an .ics extension.", nameof(path));
        File.WriteAllText(path, contents, Utf8);
    }

    public static string CreateTemporaryFile(string contents)
    {
        // Keep the file available for Outlook to read after the shell launch returns.
        string directory = Path.Combine(Path.GetTempPath(), "TzurProjectTracker", "Calendar");
        Directory.CreateDirectory(directory);
        CleanupTemporaryFiles(directory);
        string path = Path.Combine(directory, $"event-{Guid.NewGuid():N}.ics");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, Utf8))
            writer.Write(contents);
        return path;
    }

    public static void OpenFile(string path)
    {
        // Windows chooses the installed application associated with .ics files.
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static void CleanupTemporaryFiles(string directory)
    {
        // Only remove our own old, generated files; never touch user exports.
        try
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (string file in Directory.EnumerateFiles(directory, "event-*.ics"))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (!name.StartsWith("event-", StringComparison.Ordinal) ||
                    !Guid.TryParseExact(name[6..], "N", out _)) continue;
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string EscapeText(string value)
    {
        string normalized = value.Replace("\r\n", "\n").Replace('\r', '\n');
        var result = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            switch (c)
            {
                case '\\': result.Append("\\\\"); break;
                case ';': result.Append("\\;"); break;
                case ',': result.Append("\\,"); break;
                case '\n': result.Append("\\n"); break;
                default: result.Append(char.IsControl(c) && c != '\t' ? ' ' : c); break;
            }
        }
        return result.ToString();
    }

    private static void AppendFoldedLine(StringBuilder result, string line)
    {
        // RFC 5545 limits physical lines to 75 octets; fold at Unicode scalar
        // boundaries so Hebrew and supplementary characters are never split.
        int length = 0;
        foreach (Rune rune in line.EnumerateRunes())
        {
            if (length + rune.Utf8SequenceLength > 75)
            {
                result.Append("\r\n ");
                length = 1;
            }
            result.Append(rune.ToString());
            length += rune.Utf8SequenceLength;
        }
        result.Append("\r\n");
    }
}
