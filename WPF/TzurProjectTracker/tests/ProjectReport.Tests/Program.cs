using System.Net;
using Suron.ProjectTracker.Models;
using Suron.ProjectTracker.Reports;

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}
var generatedAt = new DateTime(2026, 11, 30, 14, 0, 0);
var project = new ProjectRecord
{
    Id = 17, Code = "W-017", Name = "PROJECT-NAME <script>alert(1)</script>",
    CustomerName = "CUSTOMER-NAME", SuronPartNumber = "SP-0123", CustomerPartNumber = "CP-456",
    Quantity = 1250.5, Status = "בייצור", LastNote = "CURRENT-NOTE\n{{Tasks}} & שלום",
    CustomerOrderNumber = "CO-2026-5", SuronOrderNumber = "SO-987", DeliveryDate = generatedAt.AddDays(-1),
    FollowUpDate = generatedAt.Date, IsActive = true, OneNoteUrl = "https://example.invalid/notes?x=1&y=2"
};
TaskRecord[] tasks = [new()
{
    Code = "T-082", ProjectId = 17, Title = "TASK-TITLE", AssignedTo = "TASK-OWNER", Status = "בביצוע",
    Priority = "גבוהה", OpenDate = generatedAt.AddDays(-5), DueDate = generatedAt.AddDays(-1), LastNote = "TASK-NOTE"
}];
var updates = Enumerable.Range(1, 125).Select(i => new ProjectUpdateRecord
{
    Id = i, ProjectId = 17, Note = $"UPDATE-{i:D3}-END", CreatedBy = "UPDATE-AUTHOR", CreatedAtUtc = generatedAt.ToUniversalTime()
}).ToArray();
var report = ProjectReportHtml.Build(project, tasks, updates, generatedAt);
foreach (var value in new[] { "PROJECT-NAME", "W-017", "CUSTOMER-NAME", "SP-0123", "CP-456", "1250.5", "CO-2026-5", "SO-987", "29/11/2026", "30/11/2026", "25/11/2026", "CURRENT-NOTE", "T-082", "TASK-TITLE", "TASK-OWNER", "TASK-NOTE", "UPDATE-AUTHOR", "href=\"https://example.invalid/notes?x=1&amp;y=2\"" })
    Check(report.Contains(value, StringComparison.Ordinal), $"Missing report field: {value}");
for (var i = 1; i <= 125; i++) Check(report.Contains($"UPDATE-{i:D3}-END"), $"Missing history record {i}");
Check(report.Contains("&lt;script&gt;alert(1)&lt;/script&gt;") && !report.Contains("<script>"), "HTML injection not escaped");
Check(report.Contains("{{Tasks}} &amp;"), "Literal template token in user content was recursively substituted");
Check(report.Contains("chip bad") && WebUtility.HtmlDecode(report).Contains("אספקה באיחור"), "Expected overdue delivery/task status");
Check(report.Contains("chip neutral") && WebUtility.HtmlDecode(report).Contains("היום"), "Expected follow-up due today");
var draft = ProjectReportHtml.Build(new ProjectRecord { OneNoteUrl = "javascript:alert(1)" }, [], [], generatedAt);
Check(!draft.Contains("href=\"javascript:"), "Unsafe URL is clickable");
Check(WebUtility.HtmlDecode(draft).Contains("טיוטה") && WebUtility.HtmlDecode(draft).Contains("אין משימות בפרויקט.") && WebUtility.HtmlDecode(draft).Contains("אין היסטוריית עדכונים."), "Draft empty state missing");
Console.WriteLine("PASS: all report fields, 125 updates, date/status calculations, draft, empty states, HTML escaping and URL safety.");

// Task workflow migration and deadline/report consistency.
Check(TrackingRules.TaskStatuses.SequenceEqual(new[] { "התחלה", "בטיפול", "בעבודה", "סיום" }), "Unexpected task workflow choices");
Check(new TaskRecord().Status == "התחלה", "New task must start at התחלה");
foreach (var (oldStatus, expected) in new (string?, string)[]
{
    (null, "התחלה"), ("", "התחלה"), ("חדש", "התחלה"), ("פתוח", "התחלה"),
    ("ממתין", "בטיפול"), ("בביצוע", "בעבודה"), ("הושלם / נסגר", "סיום"),
    ("התחלה", "התחלה"), ("בטיפול", "בטיפול"), ("בעבודה", "בעבודה"), ("סיום", "סיום"),
    ("  בביצוע  ", "בעבודה"), ("סטטוס מותאם", "סטטוס מותאם")
}) Check(TrackingRules.NormalizeTaskStatus(oldStatus) == expected, $"Wrong normalization for {oldStatus}");
foreach (var status in new[] { "הושלם / נסגר", "סיום" })
{
    var finished = new TaskRecord { Status = status, DueDate = generatedAt.AddDays(-10) };
    Check(TrackingRules.GetTaskDeadlineStatus(finished, generatedAt) == "נסגר", "Finished task counted as overdue");
}
foreach (var status in new[] { "התחלה", "בטיפול", "בעבודה" })
    Check(TrackingRules.GetTaskDeadlineStatus(new TaskRecord { Status = status, DueDate = generatedAt.AddDays(-1) }, generatedAt) == "באיחור", "Open task lost overdue status");
var taskWorkflowReport = WebUtility.HtmlDecode(ProjectReportHtml.Build(project,
    [new TaskRecord { Title = "Legacy open", Status = "בביצוע" },
     new TaskRecord { Title = "Legacy completed", Status = TrackingRules.Completed },
     new TaskRecord { Title = "New completed", Status = TrackingRules.TaskFinished }], [], generatedAt));
Check(taskWorkflowReport.Contains("הושלמו: 2") && taskWorkflowReport.Contains("בעבודה") && taskWorkflowReport.Contains("סיום"), "Report did not use new statuses or correct completion count");
Check(!taskWorkflowReport.Contains("בביצוע") && !taskWorkflowReport.Contains(TrackingRules.Completed), "Legacy task status was printed instead of canonical value");
Check(TrackingRules.GetProjectFollowUpStatus(new ProjectRecord { Status = TrackingRules.Completed }, generatedAt) == "נסגר", "Project completion behavior changed");
Console.WriteLine("PASS: four task statuses, legacy compatibility, deadlines and PDF completion totals.");
