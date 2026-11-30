using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Suron.ProjectTracker.Models;

namespace Suron.ProjectTracker.Reports;

internal static class ProjectReportHtml
{
    private const string ResourcePrefix = "Suron.ProjectTracker.Reports.";
    private static readonly Regex Tokens = new(@"\{\{([A-Za-z]+)\}\}", RegexOptions.CultureInvariant);
    private static readonly Lazy<string> MainTemplate = new(() => ReadTemplate("ProjectReportTemplate.html"));
    private static readonly Lazy<string> TaskTemplate = new(() => ReadTemplate("ProjectReportTask.html"));
    private static readonly Lazy<string> UpdateTemplate = new(() => ReadTemplate("ProjectReportUpdate.html"));

    public static string Build(ProjectRecord project, IReadOnlyList<TaskRecord> tasks,
        IReadOnlyList<ProjectUpdateRecord> updates, DateTime generatedAt)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(updates);
        var today = generatedAt.Date;
        var deliveryStatus = TrackingRules.GetDeliveryStatus(project, today);
        var trackingStatus = TrackingRules.GetProjectFollowUpStatus(project, today);
        var taskHtml = new StringBuilder();
        foreach (var task in tasks)
        {
            var deadlineStatus = TrackingRules.GetTaskDeadlineStatus(task, today);
            taskHtml.Append(Render(TaskTemplate.Value, new Dictionary<string, string>
            {
                ["Title"] = Text(task.Title), ["Code"] = Text(task.Code),
                ["AssignedTo"] = Text(task.AssignedTo), ["Status"] = Text(TrackingRules.NormalizeTaskStatus(task.Status)),
                ["Priority"] = Text(task.Priority), ["OpenDate"] = Date(task.OpenDate),
                ["DueDate"] = Date(task.DueDate), ["DeadlineStatus"] = Text(deadlineStatus),
                ["DeadlineClass"] = StatusClass(deadlineStatus), ["LastNote"] = Text(task.LastNote)
            }));
        }
        var updateHtml = new StringBuilder();
        foreach (var update in updates)
        {
            updateHtml.Append(Render(UpdateTemplate.Value, new Dictionary<string, string>
            {
                ["CreatedBy"] = Text(update.CreatedBy), ["DisplayDate"] = Text(update.DisplayDate),
                ["Note"] = Text(update.Note)
            }));
        }
        var completed = tasks.Count(t => TrackingRules.IsTaskCompleted(t.Status));
        return Render(MainTemplate.Value, new Dictionary<string, string>
        {
            ["Title"] = Text(string.IsNullOrWhiteSpace(project.DisplayTitle) ? "פרויקט ללא שם" : project.DisplayTitle),
            ["Code"] = Text(project.Id == 0 ? "טיוטה" : project.Code),
            ["Id"] = project.Id == 0 ? "טרם נשמר" : project.Id.ToString(CultureInfo.InvariantCulture),
            ["GeneratedAt"] = generatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            ["SourceNote"] = project.Id == 0
                ? "טיוטה — הפרויקט טרם נשמר. אין עדיין משימות או היסטוריית עדכונים שמורות."
                : "הדוח משקף את נתוני הטופס בעת ההפקה, לרבות שינויים שטרם נשמרו אם קיימים. המשימות והיסטוריית העדכונים הן מהנתונים השמורים.",
            ["Status"] = Text(project.Status), ["ActiveLabel"] = Text(project.ActiveLabel),
            ["ActiveClass"] = project.IsActive ? "good" : "inactive",
            ["DeliveryDate"] = Date(project.DeliveryDate), ["DeliveryStatus"] = Text(deliveryStatus),
            ["DeliveryClass"] = StatusClass(deliveryStatus), ["FollowUpDate"] = Date(project.FollowUpDate),
            ["TrackingStatus"] = Text(trackingStatus), ["TrackingClass"] = StatusClass(trackingStatus),
            ["Name"] = Text(project.Name), ["CustomerName"] = Text(project.CustomerName),
            ["SuronPartNumber"] = Text(project.SuronPartNumber), ["CustomerPartNumber"] = Text(project.CustomerPartNumber),
            ["SuronOrderNumber"] = Text(project.SuronOrderNumber), ["CustomerOrderNumber"] = Text(project.CustomerOrderNumber),
            ["Quantity"] = project.Quantity.HasValue ? Text(project.Quantity.Value.ToString("G", CultureInfo.InvariantCulture)) : "—",
            ["OneNoteLink"] = Link(project.OneNoteUrl), ["LastNote"] = Text(project.LastNote),
            ["TaskSummary"] = Text($"{CountLabel(tasks.Count, "משימה", "משימות")} | הושלמו: {completed}"),
            ["Tasks"] = tasks.Count == 0 ? "<p class=\"empty\">אין משימות בפרויקט.</p>" : taskHtml.ToString(),
            ["UpdateSummary"] = Text(CountLabel(updates.Count, "עדכון", "עדכונים")),
            ["Updates"] = updates.Count == 0 ? "<p class=\"empty\">אין היסטוריית עדכונים.</p>" : updateHtml.ToString()
        });
    }

    private static string CountLabel(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";

    private static string Text(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : WebUtility.HtmlEncode(value);
    private static string Date(DateTime? value) => value?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

    private static string Link(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "<span class=\"value\">—</span>";
        var label = Text(value);
        if (Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == "onenote"))
            return $"<a class=\"link\" href=\"{WebUtility.HtmlEncode(uri.AbsoluteUri)}\">{label}</a>";
        return $"<span class=\"link\">{label}</span>";
    }

    private static string StatusClass(string status) => status switch
    {
        "באיחור" or "אספקה באיחור" => "bad",
        "חסר תאריך" or "חסר תאריך אספקה" or "חסר תאריך מעקב" or "בקרוב" or "אספקה ב-7 ימים" => "warn",
        "תקין" => "good",
        "לא רלוונטי" or "לא פעיל" or "נסגר" => "inactive",
        _ => "neutral"
    };

    // A single pass prevents a placeholder-like value entered by a user from being interpreted again.
    private static string Render(string template, Dictionary<string, string> values) =>
        Tokens.Replace(template, match => values.TryGetValue(match.Groups[1].Value, out var value)
            ? value : throw new InvalidOperationException($"Unknown report template token: {match.Groups[1].Value}"));

    private static string ReadTemplate(string name)
    {
        using var stream = typeof(ProjectReportHtml).Assembly.GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"Missing embedded report template: {name}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
