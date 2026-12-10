namespace ExcelLinkManager.Core;

public sealed record LinkPath(string Kind, string Resolved, string Note = "")
{
    public bool IsLocal => Kind is "Absolute path" or "Relative path" or "UNC path";
}
public sealed record ExternalPathRelationship(string Id, string StoredPath, bool IsRelative);
public sealed record ExternalLink(int Index, string Part, string RelationshipPart, string RelationshipId,
    string StoredPath, LinkPath Path, string BlockReason, IReadOnlyList<ExternalPathRelationship>? AlternatePaths = null)
{
    public string GroupKey => Path.IsLocal && Path.Resolved.Length > 0 ? "file:" + Path.Resolved.ToUpperInvariant()
        : Path.Kind == "URL" ? "url:" + Path.Resolved : "index:" + Index;
    public string WorkbookName => PathResolver.WorkbookName(Path.Resolved.Length > 0 ? Path.Resolved : StoredPath);
    public bool CanEdit => BlockReason.Length == 0 && Path.Resolved.Length > 0;
}
public sealed record ReferenceRecord(int? LinkIndex, string SourceWorksheet, string SourceLocation,
    string ReferenceType, string OriginalReference, string TargetSheet, string TargetAddress, string Note = "");
public sealed record WorkbookAnalysis(string SourcePath, string Fingerprint, IReadOnlyList<ExternalLink> Links,
    IReadOnlyList<ReferenceRecord> References, IReadOnlyList<string> Warnings, IReadOnlyList<string> SaveBlockers);
public sealed record TargetInfo(string Status, string Detail, IReadOnlySet<string>? Sheets = null,
    IReadOnlySet<string>? WorkbookNames = null, IReadOnlyDictionary<string, HashSet<string>>? LocalNames = null);
public sealed record PlannedAlternatePath(string Id, string StoredTarget);
public sealed record PlannedLink(ExternalLink Link, string Target, string StoredTarget, IReadOnlyList<PlannedAlternatePath>? AlternatePaths = null)
{
    public bool Changed => !string.Equals(Link.StoredPath, StoredTarget, StringComparison.Ordinal) ||
        (AlternatePaths?.Any(x => Link.AlternatePaths?.FirstOrDefault(y => y.Id == x.Id)?.StoredPath != x.StoredTarget) ?? false);
}
public sealed record DestinationSnapshot(bool Exists, long Length, DateTime LastWriteUtc);
public sealed record SavePlan(string Destination, IReadOnlyList<PlannedLink> Links, DestinationSnapshot Snapshot)
{
    public IReadOnlyList<PlannedLink> Changes => Links.Where(x => x.Changed).ToArray();
}
public sealed record SaveResult(string Destination, string? BackupPath);
