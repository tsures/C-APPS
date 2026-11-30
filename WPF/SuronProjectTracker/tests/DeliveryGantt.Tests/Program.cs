using Suron.ProjectTracker.Models;

static void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    Console.WriteLine($"PASS: {description}");
}

var today = new DateTime(2026, 11, 27);
var month = new DeliveryCalendarPeriod(today, false, today);
Check(month.Start == new DateTime(2026, 11, 1) && month.End == new DateTime(2026, 11, 30), "Calendar month boundaries");
Check(month.Days.Count == 30 && month.Days.Single(d => d.IsToday).Date == today, "Correct day count and today marker");
Check(month.Days.Count(d => d.IsWeekend) == 8, "Friday/Saturday weekends");
var leap = new DeliveryCalendarPeriod(new DateTime(2028, 2, 15), false, today);
Check(leap.Days.Count == 29 && leap.End.Day == 29, "Leap year February");
var week = new DeliveryCalendarPeriod(new DateTime(2026, 12, 1), true, today);
Check(week.Start == new DateTime(2026, 11, 29) && week.End == new DateTime(2026, 12, 5), "Sunday-Saturday cross-month week");
Check(week.Days.Count == 7, "Seven days in weekly view");
var yearEnd = new DeliveryCalendarPeriod(new DateTime(2027, 1, 1), true, today);
Check(yearEnd.Start.Year == 2026 && yearEnd.End.Year == 2027, "Cross-year week");
Check(new DeliveryCalendarPeriod(DateTime.MinValue, true, today).Start == DateTime.MinValue.Date, "Minimum date boundary");
Check(new DeliveryCalendarPeriod(DateTime.MaxValue, true, today).End == DateTime.MaxValue.Date, "Maximum date boundary");

ProjectRecord[] projects =
[
    new() { Code = "W-004", DeliveryDate = new DateTime(2026, 11, 30, 23, 59, 0) },
    new() { Code = "W-003", DeliveryDate = new DateTime(2026, 11, 27), Status = TrackingRules.Completed },
    new() { Code = "W-002", DeliveryDate = new DateTime(2026, 11, 27) },
    new() { Code = "W-001", DeliveryDate = new DateTime(2026, 11, 1) },
    new() { Code = "W-005", DeliveryDate = new DateTime(2026, 12, 1), IsActive = false },
    new() { Code = "W-006", DeliveryDate = null },
    new() { Code = "W-007", DeliveryDate = new DateTime(2026, 10, 31) }
];
var monthRows = month.CreateRows(projects);
Check(monthRows.Select(r => r.Project.Code).SequenceEqual(new[] { "W-001", "W-002", "W-003", "W-004" }),
    "Month filters by delivery date, excludes undated projects, sorts same-date projects by code");
Check(monthRows.All(r => r.Cells.Count == 30 && r.Cells.Count(c => c.IsDelivery) == 1 &&
    r.Cells.Single(c => c.IsDelivery).Day.Date == r.Project.DeliveryDate!.Value.Date), "Exactly one correctly positioned milestone per project");
Check(monthRows[0].DeliveryStatus == "אספקה באיחור" && monthRows[1].DeliveryStatus == "אספקה ב-7 ימים" &&
    monthRows[2].DeliveryStatus == "לא רלוונטי", "Existing delivery status rules preserved");
var weekRows = week.CreateRows(projects);
Check(weekRows.Select(r => r.Project.Code).SequenceEqual(new[] { "W-004", "W-005" }), "Cross-month week includes both months and inactive projects");
Check(weekRows[1].DeliveryStatus == "לא רלוונטי" && weekRows.All(r => r.Cells.Count == 7), "Inactive status and weekly cells");
Check(leap.CreateRows(projects).Count == 0, "Empty period");
