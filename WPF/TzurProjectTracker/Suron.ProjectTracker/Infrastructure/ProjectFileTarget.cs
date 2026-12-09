using System;
using System.IO;
using System.Linq;

namespace Suron.ProjectTracker.Infrastructure;

/// <summary>Validates file links without contacting the file system or a web server.</summary>
internal static class ProjectFileTarget
{
    internal static bool TryNormalize(string? input, out string target)
    {
        target = "";
        var value = input?.Trim();
        if (string.IsNullOrEmpty(value) || value.Any(char.IsControl)) return false;

        // Test raw Windows paths first so # and % in filenames are not interpreted as URI syntax.
        if (value.StartsWith(@"\\", StringComparison.Ordinal) ||
            (value.Length >= 3 && char.IsAsciiLetter(value[0]) && value[1] == ':' &&
             (value[2] == '\\' || value[2] == '/')))
            return TryNormalizePath(value, out target);

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if ((uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
            !string.IsNullOrEmpty(uri.Host) && uri.IsWellFormedOriginalString())
        {
            target = value;
            return true;
        }
        if (value.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && uri.IsFile &&
            string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment))
            return TryNormalizePath(uri.LocalPath, out target);

        return false;
    }

    private static bool TryNormalizePath(string value, out string target)
    {
        target = "";
        value = value.Replace('/', '\\');
        // Exclude device paths, ambiguous relative paths and Windows alternate data streams.
        if (value.StartsWith(@"\\?\", StringComparison.Ordinal) ||
            value.StartsWith(@"\\.\", StringComparison.Ordinal) ||
            !Path.IsPathFullyQualified(value) || value.EndsWith('\\') ||
            value.Any(char.IsControl)) return false;
        var pathPart = value.Length >= 2 && value[1] == ':' ? value[2..] : value;
        if (pathPart.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0) return false;
        try
        {
            var fullPath = Path.GetFullPath(value);
            var root = Path.GetPathRoot(fullPath);
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(Path.GetFileName(fullPath)) ||
                string.Equals(fullPath.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return false;
            target = fullPath;
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }
    }
}
