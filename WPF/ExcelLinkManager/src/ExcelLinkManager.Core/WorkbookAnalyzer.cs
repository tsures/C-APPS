using System.IO.Compression;
using System.Xml.Linq;
using static ExcelLinkManager.Core.PackageReader;

namespace ExcelLinkManager.Core;

public sealed class WorkbookAnalyzer
{
    public WorkbookAnalysis Analyze(string file, IProgress<string>? progress, CancellationToken token)
    {
        string source = Path.GetFullPath(file);
        if (!PathResolver.IsSourceFormat(source)) throw new NotSupportedException("Select a transitional .xlsx or .xlsm workbook. Binary, encrypted, strict OOXML and template sources are not supported.");
        progress?.Report("Reading workbook fingerprint...");
        using var stream = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1024*1024, FileOptions.SequentialScan);
        string fingerprint = Hash(stream,token); stream.Position=0;
        using var zip = new ZipArchive(stream,ZipArchiveMode.Read);
        var package = new PackageReader(zip);
        var (workbookPart,doc) = package.Workbook(source,true);
        var root=doc.Root!;
        var rels=package.Relationships(workbookPart);
        var warnings = new HashSet<string>(StringComparer.Ordinal) { "Coverage is static: indexed workbook links in formulas/names and recognized formula XML. Dynamic references, VBA, queries, embedded files and formula evaluation are outside scope. Cached values are not refreshed." };
        var blockers = new HashSet<string>(StringComparer.Ordinal);
        var links=new List<ExternalLink>(); var rows=new List<ReferenceRecord>();
        var visited=new HashSet<string>(StringComparer.Ordinal) {workbookPart};
        if (package.Parts.Any(x => x.StartsWith("_xmlsignatures/",StringComparison.OrdinalIgnoreCase) || x.Contains("vbaProjectSignature",StringComparison.OrdinalIgnoreCase)) || package.Relationships("").Any(x => ((string?)x.Attribute("Type") ?? "").Contains("digital-signature",StringComparison.OrdinalIgnoreCase)))
            blockers.Add("Digitally signed workbook: saving may invalidate a signature.");
        if (package.Parts.Any(x => x.EndsWith("vbaProject.bin",StringComparison.OrdinalIgnoreCase)))
        {
            warnings.Add("VBA project detected. Binary content is preserved; macro-generated links are not inspected or validated.");
            if(Path.GetExtension(source).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))blockers.Add("Macro project in a non-macro workbook format; package is inconsistent.");
        }
        if (package.Parts.Any(x => x.EndsWith("/connections.xml",StringComparison.OrdinalIgnoreCase) || x.Contains("/queryTables/",StringComparison.OrdinalIgnoreCase) || x.Contains("/pivotCache/",StringComparison.OrdinalIgnoreCase)))
            warnings.Add("Connections, query tables or pivot caches are present. Non-formula data dependencies are not exhaustively analyzed; inspect them separately before relocation.");
        int index=0;
        foreach(var external in root.Element(S+"externalReferences")?.Elements(S+"externalReference") ?? Enumerable.Empty<XElement>())
        {
            token.ThrowIfCancellationRequested(); index++;
            string part="", relPart="", id="", stored="", reason="";
            IReadOnlyList<ExternalPathRelationship> alternatePaths=Array.Empty<ExternalPathRelationship>();
            LinkPath resolved=new("Unresolved", "", "No path available.");
            try
            {
                var linkRel=ById(rels,(string?)external.Attribute(R+"id"));
                if (linkRel==null || !IsType(linkRel,"externalLink")) throw new InvalidDataException("Missing externalLink relationship.");
                part=InternalTarget(workbookPart,linkRel); relPart=RelPart(part);
                if (!visited.Add(part)) throw new InvalidDataException("Duplicate external-link part reference.");
                var linkDoc=package.Xml(part);
                if(linkDoc.Root?.Name!=S+"externalLink") throw new InvalidDataException("Unsupported external-link part root.");
                var book=linkDoc.Root.Element(S+"externalBook");
                var pathRels=package.Relationships(part);
                if(book==null)
                {
                    foreach(var other in pathRels.Where(IsExternal))rows.Add(new(null,"(workbook)",$"External link [{index}] / {(string?)other.Attribute("Id")}","Unsupported relationship",(string?)other.Attribute("Target")??"","","","DDE, OLE or unrecognized link metadata."));
                }
                if(book==null) throw new InvalidDataException("DDE, OLE or unrecognized external-link definition.");
                id=(string?)book.Attribute(R+"id") ?? "";
                var pathRel=ById(pathRels,id);
                stored=(string?)pathRel?.Attribute("Target") ?? "";
                if(pathRel==null || !IsExternal(pathRel) || !IsType(pathRel,"externalLinkPath")) throw new InvalidDataException("Unsupported or missing external workbook path relationship.");
                resolved=PathResolver.Resolve(stored,source);
                // Excel 2021+ adds xxl21:alternateUrls. Accept only the known, fully
                // mapped absoluteUrl/relativeUrl relationship forms, never arbitrary extensions.
                XNamespace xxl21="http://schemas.microsoft.com/office/spreadsheetml/2021/extlinks2021";
                var alternateNodes=book.Element(xxl21+"alternateUrls");
                if(book.Elements().Any(x=>x.Name!=S+"sheetNames" && x.Name!=S+"definedNames" && x.Name!=S+"sheetDataSet" && x.Name!=xxl21+"alternateUrls") ||
                   linkDoc.Root.Elements().Count()!=1 ||
                   book.Elements(xxl21+"alternateUrls").Count()>1 ||
                   (alternateNodes!=null && (alternateNodes.Attributes().Any(a=>!a.IsNamespaceDeclaration) ||
                       alternateNodes.Elements().Any(x=>x.Name!=xxl21+"absoluteUrl" && x.Name!=xxl21+"relativeUrl"))))
                    throw new InvalidDataException("Unrecognized external-link extensions or alternate URL metadata.");
                var ids=new HashSet<string>(StringComparer.Ordinal){id};
                var extras=new List<ExternalPathRelationship>();
                if(alternateNodes!=null)
                {
                    foreach(var node in alternateNodes.Elements())
                    {
                        if(node.Attributes().Count(a=>!a.IsNamespaceDeclaration)!=1 || node.Attribute(R+"id")==null || node.HasElements || !string.IsNullOrWhiteSpace(node.Value))
                            throw new InvalidDataException("Unsupported alternate URL element contents.");
                        string alternateId=(string)node.Attribute(R+"id")!;
                        if(!ids.Add(alternateId))throw new InvalidDataException("Duplicate external path relationship ID.");
                        var alternateRel=ById(pathRels,alternateId);
                        if(alternateRel==null || !IsExternal(alternateRel) || !IsType(alternateRel,"externalLinkPath"))
                            throw new InvalidDataException("Missing or unsupported alternate path relationship.");
                        string altStored=(string?)alternateRel.Attribute("Target") ?? "";
                        var altResolved=PathResolver.Resolve(altStored,source);
                        if(!altResolved.IsLocal || !string.Equals(altResolved.Resolved,resolved.Resolved,StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Alternate path does not resolve to the primary local workbook target.");
                        extras.Add(new(alternateId,altStored,node.Name==xxl21+"relativeUrl"));
                    }
                }
                if(pathRels.Length!=ids.Count || pathRels.Any(x=>!ids.Contains((string?)x.Attribute("Id") ?? "")))
                    throw new InvalidDataException("Unmapped external-link path relationships cannot be rewritten safely.");
                alternatePaths=extras.AsReadOnly();
                if(resolved.Resolved.Length==0) throw new InvalidDataException(resolved.Note);
                if(!PathResolver.IsWorkbook(resolved.Resolved)) throw new InvalidDataException("Target URL/path does not expose a recognized workbook filename.");
            }
            catch(Exception ex) when(ex is InvalidDataException or System.Xml.XmlException or ArgumentException or InvalidOperationException or UriFormatException)
            {
                reason=ex.Message; blockers.Add($"Link [{index}]: {reason}");
                if(stored.Length>0 && resolved.Resolved.Length==0) resolved=PathResolver.Resolve(stored,source);
            }
            var link=new ExternalLink(index,part,relPart,id,stored,resolved,reason,alternatePaths);
            links.Add(link);
            rows.Add(new(index,"(workbook)",$"External link [{index}]","Link definition",stored,"","",reason));
        }
        foreach(var rel in rels.Where(x=>IsType(x,"externalLink")))
        {
            try { if(!visited.Contains(InternalTarget(workbookPart,rel))) blockers.Add("Unindexed externalLink relationship: "+(string?)rel.Attribute("Id")); }
            catch(InvalidDataException ex){blockers.Add(ex.Message);}
        }
        foreach(var part in package.Parts.Where(x=>x.Contains("/externalLinks/",StringComparison.OrdinalIgnoreCase) && x.EndsWith(".xml",StringComparison.OrdinalIgnoreCase)))
            if(!visited.Contains(part)) blockers.Add("Unindexed external-link part: "+part);
        var sheets=root.Element(S+"sheets")?.Elements(S+"sheet").ToArray() ?? throw new InvalidDataException("Workbook has no sheet list.");
        var sheetNames=sheets.Select(x=>(string?)x.Attribute("name") ?? "(unknown)").ToArray();
        void Add(string expression,string sheet,string location,string kind)
        {
            token.ThrowIfCancellationRequested();
            foreach(var row in FormulaScanner.Scan(expression,sheet,location,kind)) AddRow(row);
        }
        void AddRow(ReferenceRecord row)
        {
            if(row.LinkIndex is int n && (n<=0 || n>links.Count))
            { row=row with {Note=$"Unknown workbook index [{n}].",ReferenceType="Unresolved expression"}; blockers.Add($"Unknown external workbook index [{n}] at {row.SourceWorksheet}!{row.SourceLocation}."); }
            if(row.ReferenceType=="Coverage notice") warnings.Add("INDIRECT formula(s) present: possible dynamic dependencies are not evaluated.");
            else if(row.LinkIndex==null) blockers.Add($"Unsupported formula at {row.SourceWorksheet}!{row.SourceLocation}: {row.Note}");
            rows.Add(row);
        }
        foreach(var name in root.Element(S+"definedNames")?.Elements(S+"definedName") ?? Enumerable.Empty<XElement>())
        {
            string sheet="(workbook)";
            if(int.TryParse((string?)name.Attribute("localSheetId"),out int local)) sheet=local>=0 && local<sheetNames.Length ? sheetNames[local] : "(unknown scope)";
            Add(name.Value,sheet,(string?)name.Attribute("name") ?? "(unnamed)","Defined name");
        }
        for(int i=0;i<sheets.Length;i++)
        {
            token.ThrowIfCancellationRequested(); string sheet=sheetNames[i]; progress?.Report($"Scanning sheet {i+1}/{sheets.Length}: {sheet}");
            var rel=ById(rels,(string?)sheets[i].Attribute(R+"id"));
            if(rel==null){blockers.Add("Missing worksheet relationship: "+sheet);continue;}
            string part=InternalTarget(workbookPart,rel);
            if(!visited.Add(part)){blockers.Add("Duplicate sheet part: "+part);continue;}
            if(!IsType(rel,"worksheet"))
            {
                warnings.Add("Non-worksheet sheet (chart/dialog/macro sheet): "+sheet+"; cell-level coverage unavailable.");
                ScanOther(package.Xml(part),sheet,part,Add,token); continue;
            }
            var worksheet=package.Xml(part);
            if(worksheet.Root?.Name!=S+"worksheet") throw new InvalidDataException("Invalid worksheet XML: "+part);
            var formulas=worksheet.Descendants(S+"c").Select(c=>(Cell:c,Formula:c.Element(S+"f"))).Where(x=>x.Formula!=null).ToArray();
            var sharedMasters=new Dictionary<string,(string Address,List<ReferenceRecord> Rows)>(StringComparer.Ordinal);
            foreach(var item in formulas)
            {
                token.ThrowIfCancellationRequested(); var f=item.Formula!;
                string cell=(string?)item.Cell.Attribute("r") ?? "(unknown cell)";
                string type=(string?)f.Attribute("t") ?? "normal";
                if(type=="shared" && f.Value.Length==0) continue;
                string kind=type switch {"shared"=>"Shared formula master", "array"=>"Array formula", "dataTable"=>"Data table formula", _=>"Formula"};
                var found=FormulaScanner.Scan(f.Value,sheet,cell,kind);
                if(type=="array" && found.Count>0) found=found.Select(x=>x with {Note=(x.Note+" Array output: "+((string?)f.Attribute("ref")??cell)+"; individual spill cells not inferred.").Trim()}).ToList();
                foreach(var row in found) AddRow(row);
                if(type=="shared")
                {
                    string? si=(string?)f.Attribute("si");
                    if(si==null || !sharedMasters.TryAdd(si,(cell,found))) blockers.Add($"Invalid shared formula master at {sheet}!{cell}.");
                }
            }
            foreach(var item in formulas.Where(x=>(string?)x.Formula!.Attribute("t")=="shared" && x.Formula!.Value.Length==0))
            {
                token.ThrowIfCancellationRequested(); string cell=(string?)item.Cell.Attribute("r")??"(unknown cell)";
                if(!sharedMasters.TryGetValue((string?)item.Formula!.Attribute("si")??"",out var master))
                { AddRow(new(null,sheet,cell,"Unsupported expression","","","","Shared formula master missing.")); continue; }
                foreach(var row in master.Rows) AddRow(row with {SourceLocation=cell, ReferenceType="Shared formula follower", OriginalReference="", TargetAddress="", Note=$"Stored formula is empty; inherited from {master.Address}. Master expression: {row.OriginalReference}. Relative target address not inferred."});
            }
            // Conditional formatting, validation and other recognized formula-bearing nodes.
            ScanOther(worksheet,sheet,part,Add,token,skipCells:true);
        }
        foreach(var part in package.Parts.Where(x=>x.EndsWith(".xml",StringComparison.OrdinalIgnoreCase) && !visited.Contains(x) &&
            (x.Contains("/charts/",StringComparison.OrdinalIgnoreCase) || x.Contains("/tables/",StringComparison.OrdinalIgnoreCase) || x.Contains("/drawings/",StringComparison.OrdinalIgnoreCase))))
        {
            token.ThrowIfCancellationRequested(); progress?.Report("Scanning formula-bearing part: "+part); ScanOther(package.Xml(part),"(package)",part,Add,token);
        }
        // External non-workbook relationships are not edited. Flag recognized workbook targets separately.
        foreach(var part in package.Parts.Where(x=>x.EndsWith(".rels",StringComparison.OrdinalIgnoreCase) && !links.Any(l=>l.RelationshipPart==x)))
        {
            token.ThrowIfCancellationRequested();
            var relDoc=package.Xml(part);
            foreach(var rel in relDoc.Descendants(P+"Relationship").Where(IsExternal))
            {
                var target=(string?)rel.Attribute("Target")??"";
                if(!PathResolver.IsWorkbook(target)) continue;
                if(IsType(rel,"hyperlink")) {warnings.Add("Workbook hyperlinks are outside scope; not rewritten.");continue;}
                blockers.Add("Workbook-like external relationship outside indexed link definitions: "+part);
                rows.Add(new(null,"(package)",part+" / "+(string?)rel.Attribute("Id"),"Unsupported relationship",target,"","","Not an indexed external workbook link."));
            }
        }
        if(rows.Any(x=>x.ReferenceType=="Shared formula follower")) warnings.Add("Shared-formula followers are listed with their master; translated target cell coordinates are not inferred.");
        if(rows.Any(x=>x.OriginalReference.Contains("INDIRECT(",StringComparison.OrdinalIgnoreCase))) warnings.Add("INDIRECT formulas are not evaluated.");
        progress?.Report("Analysis complete.");
        return new(source,fingerprint,links.AsReadOnly(),rows.AsReadOnly(),warnings.ToArray(),blockers.ToArray());
    }
    private static void ScanOther(XDocument doc,string sheet,string part,Action<string,string,string,string> add,CancellationToken token,bool skipCells=false)
    {
        foreach(var node in doc.Descendants())
        {
            token.ThrowIfCancellationRequested();
            string n=node.Name.LocalName;
            if(n is not ("f" or "formula" or "formula1" or "formula2" or "calculatedColumnFormula" or "totalsRowFormula" or "definedName")) continue;
            if(skipCells && node.Name==S+"f" && node.Parent?.Name==S+"c") continue;
            if(node.HasElements) continue;
            string loc=part+" / "+n;
            string? sqref=(string?)node.Ancestors().FirstOrDefault(x=>x.Attribute("sqref")!=null)?.Attribute("sqref");
            if(sqref!=null)loc+=" ("+sqref+")";
            add(node.Value,sheet,loc,"Other formula ("+n+")");
        }
    }
}
