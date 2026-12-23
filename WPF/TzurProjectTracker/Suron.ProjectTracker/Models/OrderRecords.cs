using System.Globalization;

namespace Suron.ProjectTracker.Models;

public static class DeliveryRules
{
    public const string Planned = "מתוכנן";
    public const string Delivered = "סופק";
    public const string NoApproval = "לא נדרש";
    public const string AwaitingApproval = "ממתין לאישור";
    public const string Approved = "אושר";
    public const string Rejected = "נדחה";

    public static readonly string[] States = [Planned, Delivered];
    public static readonly string[] Types = ["דוגמאות לאישור", "אספקה רגילה", "אחר"];
    public static readonly string[] Approvals = [NoApproval, AwaitingApproval, Approved, Rejected];

    public static bool IsValidQuantity(double value) => double.IsFinite(value) && value > 0;

    public static double Remaining(double ordered, double delivered) => Math.Max(0, ordered - delivered);

    public static string ProgressText(double ordered, double delivered) =>
        ordered <= 0 ? "0%" : $"{Math.Min(100, 100 * delivered / ordered):0.#}%";
}

public sealed class ProjectOrderLineRecord
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public int LineNumber { get; set; }
    public string ItemName { get; set; } = "";
    public double OrderedQuantity { get; set; }
    public double DeliveredQuantity { get; set; }
    public double RemainingQuantity => DeliveryRules.Remaining(OrderedQuantity, DeliveredQuantity);
    public double ProgressPercent => OrderedQuantity <= 0 ? 0 : Math.Min(100, 100 * DeliveredQuantity / OrderedQuantity);
    public string ProgressText => DeliveryRules.ProgressText(OrderedQuantity, DeliveredQuantity);
    public string QuantityState => RemainingQuantity <= 0.000000001 ? "סופק במלואו" :
        DeliveredQuantity <= 0 ? "טרם סופק" : "סופק חלקית";
}

public sealed class ProjectDeliveryRecord
{
    public long Id { get; set; }
    public long OrderLineId { get; set; }
    public DateTime DeliveryDate { get; set; } = DateTime.Today;
    public double Quantity { get; set; }
    public string DeliveryType { get; set; } = DeliveryRules.Types[1];
    public string DeliveryState { get; set; } = DeliveryRules.Planned;
    public string ApprovalStatus { get; set; } = DeliveryRules.NoApproval;
    public string DateText => DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
