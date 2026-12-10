using System.IO.Compression;
using System.Xml.Linq;
using ExcelLinkManager.Core;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("These integration tests require Windows path semantics.");
    return 2;
}
var root = Path.Combine(Path.GetTempPath(), "ExcelLinkManagerTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int failures = 0;
void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
void Test(string name, Action action)
{
    try { action(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failures++; Console.WriteLine("FAIL " + name + ": " + ex); }
}
void Reject(Action action)
{
    try { action(); } catch (InvalidOperationException) { return; }
    throw new Exception("Expected a safety refusal.");
}
string Dir(string name) { var p = Path.Combine(root, name); Directory.CreateDirectory(p); return p; }
string srcDir = Dir("original"), destDir = Dir("relocated"), dataDir = Dir("data"), movedDir = Dir("moved");
string source = Path.Combine(srcDir, "report.xlsm"), target = Path.Combine(dataDir, "source.xlsx"), replacement = Path.Combine(movedDir, "new #%.xlsx");
const string s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
const string r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
const string p = "http://schemas.openxmlformats.org/package/2006/relationships";
const string ct = "http://schemas.openxmlformats.org/package/2006/content-types";
string Rel(string id, string type, string path, bool external = false) => $"<Relationship Id=\"{id}\" Type=\"{r}/{type}\" Target=\"{System.Security.SecurityElement.Escape(path)}\"{(external ? " TargetMode=\"External\"" : "")}/>";
string Rels(params string[] rs) => $"<Relationships xmlns=\"{p}\">{string.Concat(rs)}</Relationships>";
void Make(string file, bool linked, string linkPath = "../data/source.xlsx", bool ambiguous = false, string sheetName = "Data", string? formulaOverride = null)
{
    bool macro = file.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase);
    using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
    void Write(string part, string text) { using var w = new StreamWriter(zip.CreateEntry(part).Open()); w.Write(text); }
    Write("[Content_Types].xml", $"<Types xmlns=\"{ct}\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"{(macro ? "application/vnd.ms-excel.sheet.macroEnabled.main+xml" : "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")}\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>{(linked ? "<Override PartName=\"/xl/externalLinks/externalLink9.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml\"/>" : "")}{(macro ? "<Override PartName=\"/xl/vbaProject.bin\" ContentType=\"application/vnd.ms-office.vbaProject\"/>" : "")}</Types>");
    Write("_rels/.rels", Rels(Rel("rId1", "officeDocument", "xl/workbook.xml")));
    Write("xl/workbook.xml", $"<workbook xmlns=\"{s}\" xmlns:r=\"{r}\"><sheets><sheet name=\"{sheetName}\" sheetId=\"1\" r:id=\"s1\"/></sheets>{(linked ? "<externalReferences><externalReference r:id=\"ext9\"/></externalReferences><definedNames><definedName name=\"ExternalTotal\">'[1]Data'!$A$1</definedName></definedNames>" : "")}</workbook>");
    var rels = new List<string> { Rel("s1", "worksheet", "worksheets/sheet1.xml") };
    if (linked) rels.Add(Rel("ext9", "externalLink", "externalLinks/externalLink9.xml"));
    if (macro) rels.Add(Rel("vba", "vbaProject", "vbaProject.bin"));
    Write("xl/_rels/workbook.xml.rels", Rels(rels.ToArray()));
    string cells = linked ? "<row r=\"1\"><c r=\"A1\"><f>SUM('[1]Data'!$A$1:$A$2)+[1]Data!B3</f><v>42</v></c><c r=\"B1\"><f t=\"shared\" si=\"0\" ref=\"B1:B2\">[1]Data!A1</f></c></row><row r=\"2\"><c r=\"A2\"><f>\"[1]Data!A9\"</f></c><c r=\"B2\"><f t=\"shared\" si=\"0\"/></c></row>" : "<row r=\"1\"><c r=\"A1\"><v>21</v></c></row>";
    if (formulaOverride != null) cells = "<row r=\"1\"><c r=\"A1\"><f>" + System.Security.SecurityElement.Escape(formulaOverride) + "</f></c></row>";
    Write("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{s}\"><sheetData>{cells}</sheetData></worksheet>");
    if (linked)
    {
        Write("xl/externalLinks/externalLink9.xml", $"<externalLink xmlns=\"{s}\" xmlns:r=\"{r}\"><externalBook r:id=\"source\"><sheetNames><sheetName val=\"Data\"/></sheetNames>{(ambiguous ? "<alternateUrls xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2021/extlinks2021\"/>" : "")}</externalBook></externalLink>");
        Write("xl/externalLinks/_rels/externalLink9.xml.rels", Rels(Rel("source", "externalLinkPath", linkPath, true)));
    }
    if (macro) { using var w = zip.CreateEntry("xl/vbaProject.bin").Open(); w.Write(new byte[] { 1, 2, 3, 4 }); }
}
byte[] Bytes(string file, string part) { using var zip = ZipFile.OpenRead(file); using var ms = new MemoryStream(); using var stream = zip.GetEntry(part)!.Open(); stream.CopyTo(ms); return ms.ToArray(); }
try
{
    Make(source, true); Make(target, false); Make(replacement, false);
    var analyzer = new WorkbookAnalyzer(); var validator = new LinkValidator(); var planner = new SavePlanner(); var saver = new WorkbookSaver();
    var none = new Dictionary<string, string>();
    var a = analyzer.Analyze(source, null, default);
    Test("Relative path resolves against source workbook, not XML part", () => Check(a.Links.Single().Path.Resolved == target, a.Links.Single().Path.Resolved));
    Test("Absolute file URI round-trip with # and %", () => Check(PathResolver.Resolve(PathResolver.ToFileUri(replacement), source).Resolved == replacement, "URI round-trip"));
    Test("UNC and URL classify without contacting servers", () => { Check(PathResolver.Resolve(@"\\server\share\book.xlsx", source).Kind == "UNC path", "UNC"); Check(PathResolver.Resolve("https://example.com/a.xlsx", source).Kind == "URL", "URL"); });
    Test("Indexed refs use relationship order; names, repeated refs, shared followers; ignore strings", () => { Check(a.References.Count(x => x.SourceLocation == "A1" && x.LinkIndex == 1) == 2, "A1 references"); Check(a.References.Any(x => x.ReferenceType == "Defined name" && x.LinkIndex == 1), "defined name"); Check(a.References.Any(x => x.SourceLocation == "B2" && x.LinkIndex == 1), "shared follower"); Check(!a.References.Any(x => x.SourceLocation == "A2"), "string literal"); });
    Test("Missing target vs missing worksheet and valid address", () => { var missing = validator.Probe(Path.Combine(root, "missing.xlsx"), false, default); Check(missing.Status == "Missing", missing.Status); var info = validator.Probe(target, false, default); Check(info.Status == "Found", info.Detail); Check(validator.CheckReference(info, "Other", "A1").StartsWith("Missing worksheet"), "missing sheet"); Check(validator.CheckReference(info, "Data", "A1:B2").StartsWith("Sheet found"), "A1"); Check(validator.CheckReference(info, "Data", "XFE1").StartsWith("Invalid address"), "bounds"); });
    Test("Folder mapping preserves subdirectories and rejects sibling prefixes", () => { Check(PathResolver.ReplaceFolder(Path.Combine(dataDir,"sub","a.xlsx"), dataDir,movedDir) == Path.Combine(movedDir,"sub","a.xlsx"), "subfolder"); Check(PathResolver.ReplaceFolder(dataDir+"2\\a.xlsx",dataDir,movedDir) == null, "sibling"); });
    Test("Save As rebases relative links and leaves original and macros unchanged", () => { var output = Path.Combine(destDir, "copy.xlsm"); var before = File.ReadAllBytes(source); var plan = planner.Build(a, none, output); Check(plan.Changes.Count == 1, "rebasing"); saver.Save(a, plan, null, default); var again = analyzer.Analyze(output, null, default); Check(again.Links.Single().Path.Resolved == target, "target changed on relocation"); Check(before.SequenceEqual(File.ReadAllBytes(source)), "source changed"); Check(Bytes(source,"xl/worksheets/sheet1.xml").SequenceEqual(Bytes(output,"xl/worksheets/sheet1.xml")), "formula part changed"); Check(Bytes(source,"xl/vbaProject.bin").SequenceEqual(Bytes(output,"xl/vbaProject.bin")), "VBA bytes changed"); });
    Test("Retargeting changes link once for all references", () => { var output = Path.Combine(destDir,"retarget.xlsm"); var plan = planner.Build(a,new Dictionary<string,string>{{a.Links.Single().GroupKey,replacement}},output); saver.Save(a,plan,null,default); var result = analyzer.Analyze(output,null,default); Check(result.Links.Single().Path.Resolved == replacement, "replacement"); Check(result.References.Count == a.References.Count, "lost references"); });
    Test("Excel 2021 alternate paths for same workbook can be safely retargeted", () =>
    {
        var f=Path.Combine(srcDir,"alternates.xlsx"); Make(f,true,linkPath:PathResolver.ToFileUri(target));
        using(var zip=ZipFile.Open(f,ZipArchiveMode.Update))
        {
            void Rewrite(string part,Func<string,string> transform)
            {
                string text; using(var sr=new StreamReader(zip.GetEntry(part)!.Open()))text=sr.ReadToEnd();
                zip.GetEntry(part)!.Delete();using var sw=new StreamWriter(zip.CreateEntry(part).Open());sw.Write(transform(text));
            }
            const string ns="http://schemas.microsoft.com/office/spreadsheetml/2021/extlinks2021";
            Rewrite("xl/externalLinks/externalLink9.xml",x=>x.Replace("<sheetNames>",
                "<xxl21:alternateUrls xmlns:xxl21=\""+ns+"\"><xxl21:absoluteUrl r:id=\"alt\"/></xxl21:alternateUrls><sheetNames>"));
            Rewrite("xl/externalLinks/_rels/externalLink9.xml.rels",x=>x.Replace("</Relationships>",
                Rel("alt","externalLinkPath",PathResolver.ToFileUri(target),true)+"</Relationships>"));
        }
        var analyzed=analyzer.Analyze(f,null,default);
        Check(analyzed.SaveBlockers.Count==0,"alternate metadata blocked");
        Check(analyzed.Links.Single().AlternatePaths?.Count==1,"alternate not discovered");
        var output=Path.Combine(destDir,"alternates.xlsx");
        var plan=planner.Build(analyzed,new Dictionary<string,string>{{analyzed.Links[0].GroupKey,replacement}},output);
        Check(plan.Changes.Count==1 && plan.Changes[0].AlternatePaths?.Single().StoredTarget==PathResolver.ToFileUri(replacement),"alternate not updated in preview");
        saver.Save(analyzed,plan,null,default);
        var checkedLink=analyzer.Analyze(output,null,default).Links.Single();
        Check(checkedLink.BlockReason.Length==0 && checkedLink.Path.Resolved==replacement,"saved alternate invalid");
        Check(checkedLink.AlternatePaths?.Single().StoredPath==PathResolver.ToFileUri(replacement),"saved alternate stale");
    });
    Test("Unknown alternate relationship is still blocked", () =>
    {
        var f=Path.Combine(srcDir,"unknown-alt.xlsx");Make(f,true,linkPath:PathResolver.ToFileUri(target));
        using(var zip=ZipFile.Open(f,ZipArchiveMode.Update))
        {
            var part="xl/externalLinks/_rels/externalLink9.xml.rels";
            string contents;using(var reader=new StreamReader(zip.GetEntry(part)!.Open()))contents=reader.ReadToEnd();
            zip.GetEntry(part)!.Delete();using var writer=new StreamWriter(zip.CreateEntry(part).Open());
            writer.Write(contents.Replace("</Relationships>",Rel("hidden","externalLinkPath",PathResolver.ToFileUri(target),true)+"</Relationships>"));
        }
        var analyzed=analyzer.Analyze(f,null,default);
        Check(analyzed.SaveBlockers.Count>0,"unmapped alternate must be refused");
        Reject(()=>planner.Build(analyzed,none,Path.Combine(destDir,"unknown-alt.xlsx")));
    });
    Test("Alternate cloud metadata blocks save", () => { var file = Path.Combine(srcDir,"cloud.xlsx"); Make(file,true,ambiguous:true); var result = analyzer.Analyze(file,null,default); Reject(() => planner.Build(result,none,Path.Combine(destDir,"cloud.xlsx"))); });
    Test("Literal external formula blocks save", () => { var file = Path.Combine(srcDir,"literal.xlsx"); Make(file,true,formulaOverride:"'C:\\Data\\[source.xlsx]Data'!A1"); var result = analyzer.Analyze(file,null,default); Reject(() => planner.Build(result,none,Path.Combine(destDir,"literal.xlsx"))); });
    Test("Absolute stored paths stay unchanged on relocation", () => { var f=Path.Combine(srcDir,"absolute.xlsx"); var stored=PathResolver.ToFileUri(target); Make(f,true,linkPath:stored); var analyzed=analyzer.Analyze(f,null,default); var plan=planner.Build(analyzed,none,Path.Combine(destDir,"absolute.xlsx")); Check(plan.Changes.Count==0,"absolute link rewritten"); Check(plan.Links.Single().Target==target,"absolute target"); });
    Test("Missing relative target is retained when relocating", () => { var f=Path.Combine(srcDir,"missing.xlsx"); Make(f,true,linkPath:"../data/absent.xlsx"); var analyzed=analyzer.Analyze(f,null,default); var plan=planner.Build(analyzed,none,Path.Combine(destDir,"missing.xlsx")); Check(validator.Probe(plan.Links.Single().Target,false,default).Status=="Missing","missing target"); saver.Save(analyzed,plan,null,default); Check(analyzer.Analyze(plan.Destination,null,default).Links.Single().Path.Resolved==Path.Combine(dataDir,"absent.xlsx"),"missing location lost"); });
    Test("Duplicate definitions for the same target are updated consistently", () => { var f=Path.Combine(srcDir,"multiple.xlsx"); Make(f,true); using(var zip=ZipFile.Open(f,ZipArchiveMode.Update)) { void Write(string part,string text) { zip.GetEntry(part)?.Delete(); using var w=new StreamWriter(zip.CreateEntry(part).Open());w.Write(text); } string Read(string part) { using var reader=new StreamReader(zip.GetEntry(part)!.Open());return reader.ReadToEnd(); } var wb=Read("xl/workbook.xml").Replace("</externalReferences>","<externalReference r:id=\"ext2\"/></externalReferences>"); Write("xl/workbook.xml",wb); var rels=Read("xl/_rels/workbook.xml.rels").Replace("</Relationships>",Rel("ext2","externalLink","externalLinks/externalLink2.xml")+"</Relationships>"); Write("xl/_rels/workbook.xml.rels",rels); Write("xl/externalLinks/externalLink2.xml",Read("xl/externalLinks/externalLink9.xml")); Write("xl/externalLinks/_rels/externalLink2.xml.rels",Rels(Rel("source","externalLinkPath",PathResolver.ToFileUri(target),true))); var types=Read("[Content_Types].xml").Replace("</Types>","<Override PartName=\"/xl/externalLinks/externalLink2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml\"/></Types>");Write("[Content_Types].xml",types); } var analyzed=analyzer.Analyze(f,null,default); Check(analyzed.Links.Count==2&&analyzed.Links.Select(x=>x.GroupKey).Distinct().Count()==1,"grouping"); var plan=planner.Build(analyzed,new Dictionary<string,string>{{analyzed.Links[0].GroupKey,replacement}},Path.Combine(destDir,"multiple.xlsx")); Check(plan.Changes.Count==2,"not all definitions changed"); saver.Save(analyzed,plan,null,default); Check(analyzer.Analyze(plan.Destination,null,default).Links.All(x=>x.Path.Resolved==replacement),"inconsistent links"); });
    Test("In-place save creates an original-byte backup", () => { var f=Path.Combine(srcDir,"in-place.xlsx"); Make(f,true); var analyzed=analyzer.Analyze(f,null,default); var before=File.ReadAllBytes(f); var plan=planner.Build(analyzed,new Dictionary<string,string>{{analyzed.Links[0].GroupKey,replacement}},f); var saved=saver.Save(analyzed,plan,null,default); Check(saved.BackupPath!=null && File.ReadAllBytes(saved.BackupPath).SequenceEqual(before),"backup mismatch"); Check(analyzer.Analyze(f,null,default).Links.Single().Path.Resolved==replacement,"in-place link not changed"); });
    Test("Canceled save leaves no output", () => { var output=Path.Combine(destDir,"canceled.xlsm"); var plan=planner.Build(a,none,output); using var cts=new CancellationTokenSource();cts.Cancel();try{saver.Save(a,plan,null,cts.Token);throw new Exception("Expected cancellation");}catch(OperationCanceledException){}Check(!File.Exists(output),"canceled output exists"); });
    Test("Stale analysis cannot overwrite source", () => { var output = Path.Combine(destDir,"stale.xlsm"); var plan = planner.Build(a,none,output); using (var zip = ZipFile.Open(source,ZipArchiveMode.Update)) { using var stream = zip.CreateEntry("extra.txt").Open(); stream.WriteByte(1); } Reject(() => saver.Save(a,plan,null,default)); Check(!File.Exists(output),"destination unexpectedly exists"); });
}
finally { Directory.Delete(root,true); }
Console.WriteLine(failures == 0 ? "All integration checks passed." : $"{failures} integration checks failed.");
return failures == 0 ? 0 : 1;
