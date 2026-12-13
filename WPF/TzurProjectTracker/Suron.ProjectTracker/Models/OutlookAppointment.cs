using System;

namespace Suron.ProjectTracker.Models;

public sealed class OutlookAppointment
{
    public OutlookAppointment(string subject, DateTime startLocal, int durationMinutes)
    {
        if (string.IsNullOrWhiteSpace(subject))
            throw new ArgumentException("Enter an appointment title.", nameof(subject));

        if (durationMinutes <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationMinutes));

        Subject = subject.Trim();
        StartLocal = DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified);
        EndLocal = StartLocal.AddMinutes(durationMinutes);

        if (TimeZoneInfo.Local.IsInvalidTime(StartLocal) ||
            TimeZoneInfo.Local.IsInvalidTime(EndLocal))
        {
            throw new ArgumentException("The chosen time does not exist in the PC's local time zone because of daylight saving time. Choose a different time.");
        }
    }

    public string Subject { get; }
    public DateTime StartLocal { get; }
    public DateTime EndLocal { get; }
}
