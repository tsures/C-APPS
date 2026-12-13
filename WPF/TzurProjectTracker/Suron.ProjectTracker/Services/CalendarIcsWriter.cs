using System;
using System.Globalization;
using System.Text;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Services;

/// <summary>Serializes a single Outlook appointment as an RFC 5545 iCalendar file.</summary>
public sealed class CalendarIcsWriter
{
    public string Create(OutlookAppointment appointment)
    {
        if (appointment == null)
            throw new ArgumentNullException(nameof(appointment));

        var timeZone = TimeZoneInfo.Local;
        DateTime startUtc = TimeZoneInfo.ConvertTimeToUtc(appointment.StartLocal, timeZone);
        DateTime endUtc = TimeZoneInfo.ConvertTimeToUtc(appointment.EndLocal, timeZone);
        var result = new StringBuilder();

        AppendContentLine(result, "BEGIN:VCALENDAR");
        AppendContentLine(result, "VERSION:2.0");
        AppendContentLine(result, "PRODID:-//Outlook Calendar Quick Add//EN");
        AppendContentLine(result, "CALSCALE:GREGORIAN");
        AppendContentLine(result, "BEGIN:VEVENT");
        AppendContentLine(result, "UID:" + Guid.NewGuid().ToString("N") + "@outlook-calendar-quick-add.local");
        AppendContentLine(result, "DTSTAMP:" + FormatUtc(DateTime.UtcNow));
        AppendContentLine(result, "DTSTART:" + FormatUtc(startUtc));
        AppendContentLine(result, "DTEND:" + FormatUtc(endUtc));
        AppendContentLine(result, "SUMMARY:" + EscapeText(appointment.Subject));
        AppendContentLine(result, "END:VEVENT");
        AppendContentLine(result, "END:VCALENDAR");

        return result.ToString();
    }

    private static string FormatUtc(DateTime value)
    {
        return value.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
    }

    private static string EscapeText(string value)
    {
        return value.Replace("\\", "\\\\")
                    .Replace(";", "\\;")
                    .Replace(",", "\\,")
                    .Replace("\r\n", "\\n")
                    .Replace("\r", "\\n")
                    .Replace("\n", "\\n");
    }

    // RFC 5545 limits physical content lines to 75 UTF-8 octets.
    private static void AppendContentLine(StringBuilder builder, string line)
    {
        int byteCountOnLine = 0;

        for (int index = 0; index < line.Length;)
        {
            int charCount = char.IsHighSurrogate(line[index]) &&
                            index + 1 < line.Length &&
                            char.IsLowSurrogate(line[index + 1]) ? 2 : 1;

            string segment = line.Substring(index, charCount);
            int segmentBytes = Encoding.UTF8.GetByteCount(segment);

            if (byteCountOnLine + segmentBytes > 75)
            {
                builder.Append("\r\n ");
                byteCountOnLine = 1;
            }

            builder.Append(segment);
            byteCountOnLine += segmentBytes;
            index += charCount;
        }

        builder.Append("\r\n");
    }
}
