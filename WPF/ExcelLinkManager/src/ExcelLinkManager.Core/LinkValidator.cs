using System.IO.Compression;
using System.Text.RegularExpressions;
using static ExcelLinkManager.Core.PackageReader;

namespace ExcelLinkManager.Core;

public sealed class LinkValidator
{
    private static readonly Regex Cell = new(@"^\$?([A-Za-z]{1,3})\$?([0-9]+)$",RegexOptions.CultureInvariant);
    private static readonly Regex Col = new(@"^\$?([A-Za-z]{1,3})$",RegexOptions.CultureInvariant);
    private static readonly Regex Row = new(@"^\$?([0-9]+)$",RegexOptions.CultureInvariant);
    public TargetInfo Probe(string location,bool checkNetwork,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(location.Length==0) return new("Unresolved","No usable location.");
        if(Uri.TryCreate(location,UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https") return new("Unresolved","URL not contacted; authentication and workbook contents not checked.");
        // Mapped drive letters can also be remote. If a drive is unavailable the probe remains explicit.
        if(!checkNetwork && IsRemoteOrUnknown(location)) return new("Unresolved","Network/unknown drive probe disabled. Enable network validation only for trusted links.");
        try
        {
            using var stream=new FileStream(location,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            token.ThrowIfCancellationRequested();
            if(!PathResolver.IsXmlWorkbook(location)) return new("Found","File readable; binary/legacy target content not inspected.");
            try
            {
                using var zip=new ZipArchive(stream,ZipArchiveMode.Read);
                var package=new PackageReader(zip); var (_,doc)=package.Workbook(location,false);
                var names=doc.Root!.Element(S+"sheets")?.Elements(S+"sheet").Select(x=>(string?)x.Attribute("name")??"").ToArray() ?? throw new InvalidDataException("No sheet list.");
                var global=new HashSet<string>(StringComparer.OrdinalIgnoreCase); var locals=new Dictionary<string,HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                foreach(var name in doc.Root.Element(S+"definedNames")?.Elements(S+"definedName") ?? Enumerable.Empty<System.Xml.Linq.XElement>())
                {
                    token.ThrowIfCancellationRequested(); string n=(string?)name.Attribute("name")??"";
                    if(int.TryParse((string?)name.Attribute("localSheetId"),out int i) && i>=0 && i<names.Length)
                    {if(!locals.TryGetValue(names[i],out var set)) locals[names[i]]=set=new(StringComparer.OrdinalIgnoreCase);set.Add(n);}
                    else if(name.Attribute("localSheetId")==null) global.Add(n);
                }
                return new("Found","File readable; sheet/name catalog inspected (not cell values).",new HashSet<string>(names,StringComparer.OrdinalIgnoreCase),global,locals);
            }
            catch(Exception ex) when(ex is InvalidDataException or IOException or System.Xml.XmlException or InvalidOperationException or ArgumentException or UriFormatException)
            {return new("Found","File readable, but workbook content could not be inspected: "+ex.Message);}
        }
        catch(FileNotFoundException ex){return new("Missing",ex.Message);}
        catch(DirectoryNotFoundException ex){return new(IsRemoteOrUnknown(location)?"Inaccessible":"Missing",ex.Message);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException){return new("Inaccessible",ex.Message);}
    }
    private static bool IsRemoteOrUnknown(string location)
    {
        if(location.StartsWith(@"\\"))return true;
        try { return new DriveInfo(Path.GetPathRoot(location)!).DriveType is DriveType.Network or DriveType.Unknown or DriveType.NoRootDirectory; }
        catch {return true;}
    }
    public string CheckReference(TargetInfo target,string sheet,string address)
    {
        if(target.Status!="Found")return "Not checked ("+target.Status+")";
        if(target.Sheets==null)return "Not checked (target contents unavailable)";
        if(sheet.Contains(':'))return "Not checked (3-D sheet range)";
        if(sheet.Length>0 && !target.Sheets.Contains(sheet))return "Missing worksheet: "+sheet;
        if(address.Length==0)return sheet.Length==0?"Workbook only; no cell/range": "Sheet found; address not checked";
        if(address.StartsWith("#REF!",StringComparison.OrdinalIgnoreCase))return "Invalid address (#REF!)";
        if(address.EndsWith('#'))return "Not checked (dynamic spill range)";
        var parts=address.Split(':');
        bool cells=parts.Length<=2 && parts.All(x=>Cell.IsMatch(x));
        bool cols=parts.Length==2 && parts.All(x=>Col.IsMatch(x));
        bool rows=parts.Length==2 && parts.All(x=>Row.IsMatch(x));
        if(cells || cols || rows)
        {
            bool valid=parts.All(x=>cells?ValidCell(x):cols?ValidCol(Col.Match(x).Groups[1].Value):ValidRow(Row.Match(x).Groups[1].Value));
            if(!valid)return "Invalid address (outside Excel bounds)";
            return sheet.Length>0?"Sheet found; A1 bounds valid (values not checked)":"Address bounds valid; sheet unspecified";
        }
        if(target.WorkbookNames?.Contains(address)==true || sheet.Length>0 && target.LocalNames?.TryGetValue(sheet,out var local)==true && local.Contains(address))return "Defined name found; definition not evaluated";
        return "Not checked (name or complex address not verified)";
    }
    private static bool ValidCell(string value){var m=Cell.Match(value);return ValidCol(m.Groups[1].Value)&&ValidRow(m.Groups[2].Value);}
    private static bool ValidCol(string value){int n=0;foreach(char c in value.ToUpperInvariant())n=n*26+c-'A'+1;return n is >=1 and <=16384;}
    private static bool ValidRow(string value)=>int.TryParse(value,out int n)&&n is >=1 and <=1048576;
    public Dictionary<string,TargetInfo> Validate(IEnumerable<string> locations,bool checkNetwork,IProgress<string>? progress,CancellationToken token)
    {
        var result=new Dictionary<string,TargetInfo>(StringComparer.Ordinal);
        var unique=locations.Distinct(StringComparer.Ordinal).ToArray();
        for(int i=0;i<unique.Length;i++)
        {token.ThrowIfCancellationRequested();progress?.Report($"Validating target {i+1}/{unique.Length}: {unique[i]}");result[unique[i]]=Probe(unique[i],checkNetwork,token);}
        return result;
    }
}
