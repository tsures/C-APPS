using System.Text.RegularExpressions;

namespace ExcelLinkManager.Core;

public static class PathResolver
{
    private static readonly Regex Drive = new(@"^[A-Za-z]:[\\/]", RegexOptions.CultureInvariant);
    private static readonly Regex DrivePrefix = new(@"^[A-Za-z]:", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> WorkbookExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".xlsx", ".xlsm", ".xlsb", ".xls", ".xltx", ".xltm", ".xlt", ".xlam", ".xla" };
    public static bool IsWorkbook(string path) => WorkbookExtensions.Contains(System.IO.Path.GetExtension(WorkbookName(path)));
    public static bool IsXmlWorkbook(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm" or ".xltx" or ".xltm" or ".xlam";
    public static bool IsSourceFormat(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() is ".xlsx" or ".xlsm";
    public static string WorkbookName(string path)
    {
        if (string.IsNullOrEmpty(path)) return "(unknown)";
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            return Uri.UnescapeDataString(uri.Segments.LastOrDefault()?.TrimEnd('/') ?? "");
        return path.Replace('\\', '/').TrimEnd('/').Split('/').LastOrDefault() ?? path;
    }
    public static LinkPath Resolve(string stored, string sourceWorkbook)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(stored)) return new("Unresolved", "", "Empty relationship target.");
            if (stored.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(stored.Replace('\\','/'), UriKind.Absolute, out var fileUri) || !fileUri.IsFile ||
                    fileUri.Query.Length != 0 || fileUri.Fragment.Length != 0)
                    return new("Unresolved", "", "Malformed or ambiguous file URI.");
                var local = fileUri.LocalPath;
                if (!Path.IsPathFullyQualified(local)) return new("Unresolved", "", "File URI is not fully qualified.");
                return Local(local, local.StartsWith(@"\\") ? "UNC path" : "Absolute path");
            }
            if (DrivePrefix.IsMatch(stored) && !Drive.IsMatch(stored)) return new("Unresolved", "", "Drive-relative path depends on current working directory.");
            if (!Drive.IsMatch(stored) && !stored.StartsWith(@"\\") && !stored.StartsWith("//") &&
                Uri.TryCreate(stored, UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                return uri.Scheme is "http" or "https" ? new("URL", stored, "Remote URL is not fetched or authenticated.") : new("Unresolved", "", "Unsupported URI scheme.");
            }
            // Relationship targets are URI references; decode percent escapes once, never twice.
            var decoded = Uri.UnescapeDataString(stored).Replace('/', '\\');
            if (decoded.StartsWith(@"\\?\") || decoded.StartsWith(@"\\.\")) return new("Unresolved", "", "Device paths are unsupported.");
            if (decoded.StartsWith(@"\\")) return Local(decoded, "UNC path");
            if (Drive.IsMatch(decoded)) return Local(decoded, "Absolute path");
            if (DrivePrefix.IsMatch(decoded)) return new("Unresolved", "", "Drive-relative target.");
            if (decoded.StartsWith('\\'))
            {
                // Excel can store root-relative paths on the original drive/share.
                var root = Path.GetPathRoot(sourceWorkbook) ?? throw new InvalidOperationException("Missing original root.");
                return Local(Path.Combine(root, decoded.TrimStart('\\')), "Relative path");
            }
            return Local(Path.Combine(Path.GetDirectoryName(sourceWorkbook)!, decoded), "Relative path");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UriFormatException or InvalidOperationException)
        { return new("Unresolved", "", ex.Message); }
    }
    private static LinkPath Local(string path, string kind)
    {
        var normalized = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(normalized) || normalized.StartsWith(@"\\?\") || normalized.StartsWith(@"\\.\"))
            return new("Unresolved", "", "Not a supported fully qualified file path.");
        if (normalized.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || normalized.AsSpan((Path.GetPathRoot(normalized) ?? "").Length).Contains(':'))
            return new("Unresolved", "", "Invalid file path or alternate data stream.");
        if (!IsWorkbook(normalized)) return new("Unresolved", "", "Target is not a recognized Excel workbook extension.");
        return new(kind, normalized);
    }
    public static string ToRelativeUri(string sourceDirectory, string target)
    {
        var relative=Path.GetRelativePath(sourceDirectory,target);
        if(Path.IsPathFullyQualified(relative))return ToFileUri(target);
        return string.Join("/",relative.Split('\\').Select(Uri.EscapeDataString));
    }
    public static string ToFileUri(string path)
    {
        var full = Path.GetFullPath(path);
        if (!Path.IsPathFullyQualified(full) || full.StartsWith(@"\\?\") || full.StartsWith(@"\\.\")) throw new InvalidOperationException("Unsupported destination path.");
        string Encode(string value) => string.Join("/", value.Split('\\').Select(Uri.EscapeDataString));
        if (full.StartsWith(@"\\"))
        {
            var fields = full[2..].Split('\\', 2);
            if (fields.Length != 2) throw new InvalidOperationException("UNC target must include share and file.");
            return "file://" + fields[0] + "/" + Encode(fields[1]);
        }
        return "file:///" + full[..2] + "/" + Encode(full[3..]);
    }
    public static string? ReplaceFolder(string target, string oldFolder, string newFolder)
    {
        if (!Path.IsPathFullyQualified(oldFolder) || !Path.IsPathFullyQualified(newFolder)) throw new InvalidOperationException("Both folders must be fully qualified local or UNC paths.");
        var oldRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(oldFolder));
        var prefix = oldRoot.EndsWith(Path.DirectorySeparatorChar) ? oldRoot : oldRoot + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(target);
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFullPath(Path.Combine(newFolder, full[prefix.Length..]));
    }
}
