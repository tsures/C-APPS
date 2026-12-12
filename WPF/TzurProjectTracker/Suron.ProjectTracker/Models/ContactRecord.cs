using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Mail;

namespace Suron.ProjectTracker.Models;

public sealed record ContactProjectRecord(long Id, string Label);

public sealed class ContactRecord
{
    public long Id { get; set; }
    public string FullName { get; set; } = "";
    public string EmailAddress { get; set; } = "";
    public string Phone1 { get; set; } = "";
    public string Phone2 { get; set; } = "";
    public string BusinessName { get; set; } = "";
    public bool Active { get; set; } = true;
    public List<ContactProjectRecord> Projects { get; } = [];
    public string ActiveLabel => Active ? "פעיל" : "לא פעיל";
    public string ToggleActiveLabel => Active ? "בטל פעילות" : "הפעל";
    public string AssignedProjects => Projects.Count == 0 ? "ללא שיוך" : string.Join("\n", Projects.Select(p => p.Label));
    public string Label => string.IsNullOrWhiteSpace(BusinessName) ? FullName : $"{FullName} · {BusinessName}";
}

public static class ContactRules
{
    public static string? Validate(ContactRecord contact)
    {
        if (string.IsNullOrWhiteSpace(contact.FullName)) return "יש להזין שם מלא.";
        var email = contact.EmailAddress?.Trim() ?? "";
        if (email.Length > 0 && (!MailAddress.TryCreate(email, out var address) ||
            !string.Equals(address.Address, email, StringComparison.OrdinalIgnoreCase)))
            return "יש להזין כתובת דואר אלקטרוני תקינה או להשאיר את השדה ריק.";
        return null;
    }
}
