using System.Globalization;

namespace Suron.ProjectTracker.Models;

public sealed class ProjectRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string SuronPartNumber { get; set; } = "";
    public string CustomerPartNumber { get; set; } = "";
    public double? Quantity { get; set; }
    public string Status { get; set; } = "חדש";
    public bool IsCompleted => Status == TrackingRules.Completed;
    public string LastNote { get; set; } = "";
    public string CustomerOrderNumber { get; set; } = "";
    public string SuronOrderNumber { get; set; } = "";
    public DateTime? DeliveryDate { get; set; }
    public DateTime? FollowUpDate { get; set; }
    public bool IsActive { get; set; } = true;
    public string OneNoteUrl { get; set; } = "";
    public bool IsMaster { get; set; }
    public long? MasterProjectId { get; set; }
    public string MasterProjectLabel { get; set; } = "";
    public string ProjectRole => IsMaster ? "פרויקט אב" : MasterProjectId.HasValue ? "פרויקט בן" : "פרויקט עצמאי";
    public string DisplayTitle => string.IsNullOrWhiteSpace(Name)
        ? (!string.IsNullOrWhiteSpace(SuronPartNumber) ? SuronPartNumber :
           !string.IsNullOrWhiteSpace(CustomerName) ? CustomerName : Code)
        : Name;
    public string ActiveLabel => IsActive ? "פעיל" : "לא פעיל";
    public string TrackingStatus => TrackingRules.GetProjectFollowUpStatus(this, DateTime.Today);
    public string DeliveryStatus => TrackingRules.GetDeliveryStatus(this, DateTime.Today);
    public string DeliveryDateText => DeliveryDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    public string FollowUpDateText => FollowUpDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    public string Label => $"{Code} · {DisplayTitle}";

    public ProjectRecord Clone() => (ProjectRecord)MemberwiseClone();
}

public sealed class TaskRecord
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public long? ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectTitle { get; set; } = "";
    public string ProjectRole { get; set; } = "—";
    public string Title { get; set; } = "";
    public string AssignedTo { get; set; } = "";
    public string Status { get; set; } = TrackingRules.TaskStarted;
    public bool IsCompleted => TrackingRules.IsTaskCompleted(Status);
    public string Priority { get; set; } = "בינונית";
    public DateTime? OpenDate { get; set; } = DateTime.Today;
    public DateTime? DueDate { get; set; }
    public string LastNote { get; set; } = "";
    public string DeadlineStatus => TrackingRules.GetTaskDeadlineStatus(this, DateTime.Today);
    public string DueDateText => DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    public string ProjectDisplay => string.IsNullOrWhiteSpace(ProjectCode) ? "משימה כללית" : $"{ProjectCode} · {ProjectTitle}";
    public TaskRecord Clone() => (TaskRecord)MemberwiseClone();
}

public sealed class ProjectFileLinkRecord
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public string Target { get; set; } = "";
    public string Description { get; set; } = "";
}

public sealed class ProjectUpdateRecord
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public string Note { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public string CreatedBy { get; set; } = "";
    public string DisplayDate => CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}

public sealed class ActivityRecord
{
    public long Id { get; set; }
    public string EntityType { get; set; } = "";
    public long EntityId { get; set; }
    public string Action { get; set; } = "";
    public string Description { get; set; } = "";
    public string Actor { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; }
    public string DisplayDate => CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}

public static class TrackingRules
{
    public const string Completed = "הושלם / נסגר";
    public static readonly string[] ProjectStatuses =
    [
        "חדש", "בתכנון / הכנה", "ממתין להתחלת ייצור", "בייצור",
        "ממתין לחו״ג / רכש", "ממתין לקבלן משנה", "ממתין ללקוח",
        "בבדיקה / ביקורת", "מוכן לאספקה", Completed, "מוקפא"
    ];
    public const string TaskStarted = "התחלה";
    public const string TaskInTreatment = "בטיפול";
    public const string TaskInProgress = "בעבודה";
    public const string TaskFinished = "סיום";
    public static readonly string[] TaskStatuses = [TaskStarted, TaskInTreatment, TaskInProgress, TaskFinished];

    // Preserve unknown historical values until the user explicitly assigns a new status.
    public static string NormalizeTaskStatus(string? status) => status?.Trim() switch
    {
        null or "" or "חדש" or "פתוח" or TaskStarted => TaskStarted,
        "ממתין" or TaskInTreatment => TaskInTreatment,
        "בביצוע" or TaskInProgress => TaskInProgress,
        Completed or TaskFinished => TaskFinished,
        _ => status!
    };

    public static bool IsTaskCompleted(string? status) => NormalizeTaskStatus(status) == TaskFinished;
    public static readonly string[] Priorities = ["גבוהה", "בינונית", "נמוכה"];

    public static string GetProjectFollowUpStatus(ProjectRecord project, DateTime today)
    {
        if (!project.IsActive) return "לא פעיל";
        if (project.Status == Completed) return "נסגר";
        return DueStatus(project.FollowUpDate, today, "חסר תאריך מעקב");
    }

    public static string GetDeliveryStatus(ProjectRecord project, DateTime today)
    {
        if (!project.IsActive || project.Status == Completed) return "לא רלוונטי";
        if (!project.DeliveryDate.HasValue) return "חסר תאריך אספקה";
        if (project.DeliveryDate.Value.Date < today.Date) return "אספקה באיחור";
        if (project.DeliveryDate.Value.Date <= today.Date.AddDays(7)) return "אספקה ב-7 ימים";
        return "תקין";
    }

    public static string GetTaskDeadlineStatus(TaskRecord task, DateTime today) =>
        IsTaskCompleted(task.Status) ? "נסגר" : DueStatus(task.DueDate, today, "חסר תאריך");

    private static string DueStatus(DateTime? date, DateTime today, string missing)
    {
        if (!date.HasValue) return missing;
        if (date.Value.Date < today.Date) return "באיחור";
        if (date.Value.Date == today.Date) return "היום";
        if (date.Value.Date <= today.Date.AddDays(3)) return "בקרוב";
        return "תקין";
    }
}
