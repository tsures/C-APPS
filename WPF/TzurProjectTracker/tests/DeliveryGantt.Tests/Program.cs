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

// Master/child calendar must preserve complete groups and both independent milestones.
ProjectRecord[] hierarchy =
[
    new() { Id = 3, Code = "C-002", MasterProjectId = 1, FollowUpDate = new DateTime(2026, 11, 27, 23, 59, 0) },
    new() { Id = 5, Code = "S-001", DeliveryDate = today, FollowUpDate = today },
    new() { Id = 4, Code = "M-002", IsMaster = true },
    new() { Id = 2, Code = "C-001", MasterProjectId = 1, DeliveryDate = new DateTime(2026, 12, 1) },
    new() { Id = 1, Code = "M-001", IsMaster = true, DeliveryDate = today, FollowUpDate = today },
    new() { Id = 6, Code = "C-003", MasterProjectId = 1 },
    new() { Id = 7, Code = "M-003", IsMaster = true, IsActive = false, DeliveryDate = today }
];
var hierarchyRows = month.CreateHierarchyRows(hierarchy);
Check(hierarchyRows.Select(r => r.Project.Id).SequenceEqual(new long[] { 1, 2, 3, 6, 4, 7 }),
    "Master groups contain only their own children, including undated and out-of-period rows");
Check(hierarchyRows.All(r => r.IsHierarchy) && hierarchyRows[0].IsMaster && hierarchyRows[1].IsChild,
    "Master and child rows are explicitly distinguished");
Check(hierarchyRows[0].Cells.Single(c => c.Day.Date == today) is { IsDelivery: true, IsFollowUp: true },
    "Two same-day milestones are independent");
Check(hierarchyRows[2].Cells.Single(c => c.IsFollowUp).Day.Date == today &&
    !hierarchyRows[2].Cells.Any(c => c.IsDelivery), "Follow-up-only milestone and date normalization");
Check(!hierarchyRows[1].Cells.Any(c => c.IsDelivery || c.IsFollowUp) &&
    !hierarchyRows[3].Cells.Any(c => c.IsDelivery || c.IsFollowUp), "Outside-period and undated rows have no invented milestones");
Check(week.CreateHierarchyRows(hierarchy).Single(r => r.Project.Id == 2).Cells.Single(c => c.IsDelivery).Day.Date == new DateTime(2026, 12, 1),
    "Cross-month weekly delivery milestone");
Check(month.CreateHierarchyRows(hierarchy, p => p.Id == 3).Select(r => r.Project.Id).SequenceEqual(new long[] { 1, 2, 3, 6 }),
    "Searching a child keeps its master and siblings");
Check(month.CreateHierarchyRows(hierarchy, p => p.Id == 4).Single().Project.Id == 4,
    "Searching a childless master preserves its row");
Check(month.CreateHierarchyRows(hierarchy, p => p.Id == 5).Count == 0, "Standalone search never introduces standalone rows");
Check(month.CreateHierarchyRows(Array.Empty<ProjectRecord>()).Count == 0, "Empty hierarchy");
Check(month.CreateRows(hierarchy).All(r => !r.IsHierarchy && !r.Cells.Any(c => c.IsFollowUp)), "Existing delivery-only view remains unchanged");
