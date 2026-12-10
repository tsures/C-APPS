using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace ExcelLinkManager.Core;

internal sealed class PackageReader
{
    public static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static readonly XNamespace P = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static readonly XNamespace CT = "http://schemas.openxmlformats.org/package/2006/content-types";
    public static readonly XNamespace Chart = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private readonly Dictionary<string, ZipArchiveEntry> _entries;
    public PackageReader(ZipArchive zip)
    {
        _entries = new(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
        {
            if (!_entries.TryAdd(e.FullName,e)) throw new InvalidDataException("Duplicate ZIP part: " + e.FullName);
        }
        if (_entries.Keys.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new InvalidDataException("Case-conflicting ZIP part names.");
    }
    public IEnumerable<string> Parts => _entries.Keys;
    public bool Exists(string part) => _entries.ContainsKey(part);
    public ZipArchiveEntry Entry(string part) => _entries.TryGetValue(part,out var value) ? value : throw new InvalidDataException("Missing package part: " + part);
    public XDocument Xml(string part)
    {
        var entry = Entry(part);
        if (entry.Length > 256L * 1024 * 1024) throw new InvalidDataException("XML part exceeds the 256 MiB inspection limit: " + part);
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 256L * 1024 * 1024 });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }
    public static string RelPart(string part)
    {
        if (part.Length == 0) return "_rels/.rels";
        int slash = part.LastIndexOf('/');
        return part[..(slash+1)] + "_rels/" + part[(slash+1)..] + ".rels";
    }
    public XElement[] Relationships(string part)
    {
        var relPart = RelPart(part);
        if (!Exists(relPart)) return [];
        var root = Xml(relPart).Root;
        if (root?.Name != P + "Relationships") throw new InvalidDataException("Invalid relationships: " + relPart);
        var rels = root.Elements(P + "Relationship").ToArray();
        if (rels.Any(x => string.IsNullOrEmpty((string?)x.Attribute("Id"))) || rels.GroupBy(x => (string?)x.Attribute("Id")).Any(g => g.Count() != 1))
            throw new InvalidDataException("Missing or duplicate relationship ID: " + relPart);
        return rels;
    }
    public static XElement? ById(IEnumerable<XElement> rels, string? id) => id == null ? null : rels.SingleOrDefault(x => (string?)x.Attribute("Id") == id);
    public static bool IsType(XElement rel,string type) => (string?)rel.Attribute("Type") == R.NamespaceName + "/" + type;
    public static bool IsExternal(XElement rel) => (string?)rel.Attribute("TargetMode") == "External";
    public static string InternalTarget(string owner, XElement rel)
    {
        if (IsExternal(rel)) throw new InvalidDataException("Expected internal relationship.");
        var target = (string?)rel.Attribute("Target") ?? throw new InvalidDataException("Missing relationship target.");
        if (target.Contains('\\') || target.Contains('#') || target.Contains('?') || target.StartsWith("//") || Uri.TryCreate(target,UriKind.Absolute,out var abs) && !abs.IsFile)
            throw new InvalidDataException("Invalid internal relationship target: " + target);
        var resolved = new Uri(new Uri("https://package.invalid/" + owner), target);
        if (resolved.Host != "package.invalid") throw new InvalidDataException("External package part URI.");
        return Uri.UnescapeDataString(resolved.AbsolutePath).TrimStart('/');
    }
    public (string Part, XDocument Document) Workbook(string path, bool source)
    {
        var rootRel = Relationships("").SingleOrDefault(x => IsType(x,"officeDocument")) ?? throw new InvalidDataException("Not a supported transitional OOXML workbook (missing officeDocument relationship).");
        string part = InternalTarget("",rootRel);
        var types = Xml("[Content_Types].xml").Root;
        if (types?.Name != CT+"Types") throw new InvalidDataException("Invalid content types.");
        string? type = (string?)types.Elements(CT+"Override").SingleOrDefault(x => (string?)x.Attribute("PartName") == "/"+part)?.Attribute("ContentType");
        var allowed = new[] { "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml", "application/vnd.ms-excel.sheet.macroEnabled.main+xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml", "application/vnd.ms-excel.template.macroEnabled.main+xml", "application/vnd.ms-excel.addin.macroEnabled.main+xml" };
        if (!allowed.Contains(type)) throw new InvalidDataException("Unsupported workbook content type: " + type);
        if (source && type != (Path.GetExtension(path).Equals(".xlsm",StringComparison.OrdinalIgnoreCase) ? allowed[1] : allowed[0])) throw new InvalidDataException("File extension does not match the workbook package type.");
        var doc = Xml(part);
        if (doc.Root?.Name != S+"workbook") throw new InvalidDataException("Strict OOXML or invalid workbook root is unsupported.");
        return (part,doc);
    }
    public static string Hash(Stream stream, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1024*1024];
        int read;
        while ((read=stream.Read(buffer,0,buffer.Length)) != 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer,0,read); }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
