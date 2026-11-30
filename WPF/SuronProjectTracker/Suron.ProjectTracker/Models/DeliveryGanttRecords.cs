using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Suron.ProjectTracker.Models;

public sealed class DeliveryCalendarPeriod
{
    private static readonly CultureInfo Hebrew = CultureInfo.GetCultureInfo("he-IL");
    private readonly DateTime _today;

    public DeliveryCalendarPeriod(DateTime anchor, bool isWeekly, DateTime today)
    {
        anchor = anchor.Date;
        _today = today.Date;
        if (isWeekly)
        {
            // Israeli calendar: Sunday through Saturday, including cross-month weeks.
            Start = new DateTime(Math.Max(DateTime.MinValue.Ticks,
                anchor.Ticks - (int)anchor.DayOfWeek * TimeSpan.TicksPerDay));
            End = new DateTime(Math.Min(DateTime.MaxValue.Date.Ticks,
                anchor.Ticks + (6 - (int)anchor.DayOfWeek) * TimeSpan.TicksPerDay));
        }
        else
        {
            Start = new DateTime(anchor.Year, anchor.Month, 1);
            End = new DateTime(anchor.Year, anchor.Month, DateTime.DaysInMonth(anchor.Year, anchor.Month));
        }

        Days = Enumerable.Range(0, (End - Start).Days + 1)
            .Select(offset => new DeliveryCalendarDay(Start.AddDays(offset), _today))
            .ToArray();
        Title = isWeekly
            ? $"{Start:dd/MM/yyyy} – {End:dd/MM/yyyy}"
            : Start.ToString("MMMM yyyy", Hebrew);
    }

    public DateTime Start { get; }
    public DateTime End { get; }
    public string Title { get; }
    public IReadOnlyList<DeliveryCalendarDay> Days { get; }
    public bool Contains(DateTime date) => date.Date >= Start && date.Date <= End;

    public IReadOnlyList<DeliveryGanttRow> CreateRows(IEnumerable<ProjectRecord> projects) => projects
        .Where(p => p.DeliveryDate.HasValue && Contains(p.DeliveryDate.Value))
        .OrderBy(p => p.DeliveryDate!.Value.Date)
        .ThenBy(p => p.Code, StringComparer.OrdinalIgnoreCase)
        .Select(p => new DeliveryGanttRow(p, Days, _today))
        .ToArray();
}

public sealed class DeliveryCalendarDay
{
    private static readonly string[] DayNames = ["א׳", "ב׳", "ג׳", "ד׳", "ה׳", "ו׳", "ש׳"];

    public DeliveryCalendarDay(DateTime date, DateTime today)
    {
        Date = date.Date;
        IsToday = Date == today.Date;
    }

    public DateTime Date { get; }
    public int DayNumber => Date.Day;
    public string DayName => DayNames[(int)Date.DayOfWeek];
    public bool IsToday { get; }
    public bool IsWeekend => Date.DayOfWeek is DayOfWeek.Friday or DayOfWeek.Saturday;
    public string DateText => Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    public string HeaderTooltip => $"{DateText} · הצגת שבוע";
}

public sealed class DeliveryGanttRow
{
    public DeliveryGanttRow(ProjectRecord project, IReadOnlyList<DeliveryCalendarDay> days, DateTime today)
    {
        Project = project;
        DeliveryStatus = TrackingRules.GetDeliveryStatus(project, today);
        var deliveryDate = project.DeliveryDate?.Date;
        var tooltip = $"{project.Label}\n{project.DeliveryDateText}\n{DeliveryStatus}";
        Cells = days.Select(day => new DeliveryGanttCell(day, day.Date == deliveryDate,
            DeliveryStatus, tooltip)).ToArray();
    }

    public ProjectRecord Project { get; }
    public string DeliveryStatus { get; }
    public IReadOnlyList<DeliveryGanttCell> Cells { get; }
}

public sealed class DeliveryGanttCell
{
    public DeliveryGanttCell(DeliveryCalendarDay day, bool isDelivery, string deliveryStatus, string tooltip)
    {
        Day = day;
        IsDelivery = isDelivery;
        DeliveryStatus = deliveryStatus;
        Tooltip = tooltip;
    }

    public DeliveryCalendarDay Day { get; }
    public bool IsDelivery { get; }
    public string DeliveryStatus { get; }
    public string Tooltip { get; }
}
