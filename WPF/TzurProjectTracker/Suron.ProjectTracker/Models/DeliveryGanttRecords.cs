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

    // Keep complete two-level groups, even when some projects have no milestone in this period.
    public IReadOnlyList<DeliveryGanttRow> CreateHierarchyRows(IEnumerable<ProjectRecord> projects,
        Func<ProjectRecord, bool>? matches = null)
    {
        var snapshot = projects.ToArray();
        var childrenByMaster = snapshot.Where(p => !p.IsMaster && p.MasterProjectId.HasValue)
            .OrderBy(p => p.Code, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id)
            .ToLookup(p => p.MasterProjectId!.Value);
        var rows = new List<DeliveryGanttRow>();
        foreach (var master in snapshot.Where(p => p.IsMaster && !p.MasterProjectId.HasValue)
                     .OrderBy(p => p.Code, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id))
        {
            var children = childrenByMaster[master.Id];
            if (matches != null && !matches(master) && !children.Any(matches)) continue;
            rows.Add(new DeliveryGanttRow(master, Days, _today, isHierarchy: true));
            rows.AddRange(children.Select(p => new DeliveryGanttRow(p, Days, _today, isHierarchy: true)));
        }
        return rows;
    }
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
    public DeliveryGanttRow(ProjectRecord project, IReadOnlyList<DeliveryCalendarDay> days, DateTime today,
        bool isHierarchy = false)
    {
        Project = project;
        IsHierarchy = isHierarchy;
        DeliveryStatus = TrackingRules.GetDeliveryStatus(project, today);
        FollowUpStatus = isHierarchy ? TrackingRules.GetProjectFollowUpStatus(project, today) : "";
        var deliveryDate = project.DeliveryDate?.Date;
        var followUpDate = isHierarchy ? project.FollowUpDate?.Date : null;
        var tooltip = $"{project.Label}\n{project.DeliveryDateText}\n{DeliveryStatus}";
        var deliveryTooltip = $"{project.Label}\nתאריך אספקה: {project.DeliveryDateText}\n{DeliveryStatus}";
        var followUpTooltip = $"{project.Label}\nתאריך מעקב: {project.FollowUpDateText}\n{FollowUpStatus}";
        Cells = days.Select(day => new DeliveryGanttCell(day, day.Date == deliveryDate,
            DeliveryStatus, isHierarchy ? deliveryTooltip : tooltip, isHierarchy,
            day.Date == followUpDate, FollowUpStatus, followUpTooltip)).ToArray();
    }

    public ProjectRecord Project { get; }
    public bool IsHierarchy { get; }
    public bool IsDeliveryOnly => !IsHierarchy;
    public bool IsMaster => IsHierarchy && Project.IsMaster;
    public bool IsChild => IsHierarchy && Project.MasterProjectId.HasValue;
    public string DeliveryStatus { get; }
    public string FollowUpStatus { get; }
    public IReadOnlyList<DeliveryGanttCell> Cells { get; }
}

public sealed class DeliveryGanttCell
{
    public DeliveryGanttCell(DeliveryCalendarDay day, bool isDelivery, string deliveryStatus, string tooltip,
        bool isHierarchy = false, bool isFollowUp = false, string followUpStatus = "", string followUpTooltip = "")
    {
        Day = day;
        IsDelivery = isDelivery;
        DeliveryStatus = deliveryStatus;
        Tooltip = tooltip;
        IsHierarchy = isHierarchy;
        IsFollowUp = isFollowUp;
        FollowUpStatus = followUpStatus;
        FollowUpTooltip = followUpTooltip;
    }

    public DeliveryCalendarDay Day { get; }
    public bool IsDelivery { get; }
    public bool IsHierarchy { get; }
    public bool IsDeliveryOnly => !IsHierarchy;
    public bool IsFollowUp { get; }
    public string DeliveryStatus { get; }
    public string FollowUpStatus { get; }
    public string Tooltip { get; }
    public string FollowUpTooltip { get; }
}
