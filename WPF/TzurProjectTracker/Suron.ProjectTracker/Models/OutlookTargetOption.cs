namespace Suron.ProjectTracker.Models;

public sealed class OutlookTargetOption
{
    public OutlookTargetOption(OutlookTarget value, string displayName)
    {
        Value = value;
        DisplayName = displayName;
    }

    public OutlookTarget Value { get; }
    public string DisplayName { get; }
}
