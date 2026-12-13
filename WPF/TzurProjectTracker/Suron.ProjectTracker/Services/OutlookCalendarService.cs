using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Services;

/// <summary>
/// Opens an editable appointment draft in Classic Outlook or Outlook on the web.
/// The user must save the appointment in Outlook; this service never submits it.
/// </summary>
public sealed class OutlookCalendarService
{
    private readonly CalendarIcsWriter _icsWriter;

    public OutlookCalendarService() : this(new CalendarIcsWriter())
    {
    }

    public OutlookCalendarService(CalendarIcsWriter icsWriter)
    {
        _icsWriter = icsWriter ?? throw new ArgumentNullException(nameof(icsWriter));
    }

    public void OpenAppointment(OutlookAppointment appointment, OutlookTarget target)
    {
        if (appointment == null)
            throw new ArgumentNullException(nameof(appointment));

        switch (target)
        {
            case OutlookTarget.Classic:
                OpenClassic(appointment);
                break;
            case OutlookTarget.NewWorkOrSchool:
                OpenWeb(appointment, "https://outlook.office.com");
                break;
            case OutlookTarget.NewPersonal:
                OpenWeb(appointment, "https://outlook.live.com");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(target));
        }
    }

    private void OpenClassic(OutlookAppointment appointment)
    {
        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OutlookCalendarQuickAdd", "Drafts");
        Directory.CreateDirectory(directory);

        // Outlook may read the file after the shell launch returns. Do not delete it.
        string filePath = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".ics");
        File.WriteAllText(filePath, _icsWriter.Create(appointment), new UTF8Encoding(false));

        Process.Start(new ProcessStartInfo
        {
            FileName = "outlook.exe",
            Arguments = "/ical \"" + filePath + "\"",
            UseShellExecute = true
        });
    }

    private static void OpenWeb(OutlookAppointment appointment, string host)
    {
        string url = BuildWebAppointmentUrl(appointment, host);
        Process.Start(new ProcessStartInfo
        {
            FileName = url,
            UseShellExecute = true
        });
    }

    public static string BuildWebAppointmentUrl(OutlookAppointment appointment, string host)
    {
        if (appointment == null)
            throw new ArgumentNullException(nameof(appointment));

        if (host != "https://outlook.office.com" && host != "https://outlook.live.com")
            throw new ArgumentException("Unsupported Outlook host.", nameof(host));

        DateTime startUtc = TimeZoneInfo.ConvertTimeToUtc(appointment.StartLocal, TimeZoneInfo.Local);
        DateTime endUtc = TimeZoneInfo.ConvertTimeToUtc(appointment.EndLocal, TimeZoneInfo.Local);

        return host + "/calendar/0/deeplink/compose" +
               "?path=%2Fcalendar%2Faction%2Fcompose&rru=addevent" +
               "&subject=" + Uri.EscapeDataString(appointment.Subject) +
               "&startdt=" + Uri.EscapeDataString(FormatWebDate(startUtc)) +
               "&enddt=" + Uri.EscapeDataString(FormatWebDate(endUtc));
    }

    private static string FormatWebDate(DateTime dateTimeUtc)
    {
        return dateTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }
}
