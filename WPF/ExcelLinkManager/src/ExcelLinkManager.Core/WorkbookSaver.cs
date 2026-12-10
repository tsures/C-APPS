using System.IO.Compression;
using System.Xml.Linq;
using static ExcelLinkManager.Core.PackageReader;

namespace ExcelLinkManager.Core;

public sealed class WorkbookSaver
{
    public SaveResult Save(WorkbookAnalysis analysis,SavePlan plan,IProgress<string>? progress,CancellationToken token)
    {
        // Reject caller-supplied unsafe or stale plans, even when bypassing the UI.
        var replacements=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var link in plan.Links)
            if(!string.Equals(link.Target,link.Link.Path.Resolved,StringComparison.Ordinal)) replacements.AddOrMatch(link.Link.GroupKey,link.Target);
        var rebuilt=new SavePlanner().Build(analysis,replacements,plan.Destination);
        // Explicit same-target replacement may still normalize the stored target. Permit only an exact file URI.
        if(plan.Links.Count!=rebuilt.Links.Count || plan.Snapshot!=rebuilt.Snapshot)throw new InvalidOperationException("Destination changed or plan is stale. Preview again.");
        for(int i=0;i<plan.Links.Count;i++)
        {
            var actual=plan.Links[i];var expected=rebuilt.Links[i];
            if(actual.Link!=expected.Link || actual.Target!=expected.Target || actual.StoredTarget!=expected.StoredTarget ||
                !(actual.AlternatePaths ?? Array.Empty<PlannedAlternatePath>()).SequenceEqual(expected.AlternatePaths ?? Array.Empty<PlannedAlternatePath>()))
                throw new InvalidOperationException("Save plan differs from analyzed links.");
        }
        var directory=Path.GetDirectoryName(plan.Destination)!;
        string temp=Path.Combine(directory,".ExcelLinkManager-"+Guid.NewGuid().ToString("N")+".tmp");
        string? backup=null;
        try
        {
            progress?.Report("Checking source and staging a copy...");
            using(var source=new FileStream(analysis.SourcePath,FileMode.Open,FileAccess.Read,FileShare.Read,1024*1024,FileOptions.SequentialScan))
            {
                if(Hash(source,token)!=analysis.Fingerprint)throw new InvalidOperationException("Source workbook changed since analysis. Reopen it before saving.");
                source.Position=0;
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] buffer=new byte[1024*1024];int n;
                    while((n=source.Read(buffer,0,buffer.Length))>0){token.ThrowIfCancellationRequested();output.Write(buffer,0,n);}
                    output.Flush(true);
                }
                var byPart=plan.Changes.GroupBy(x=>x.Link.RelationshipPart).ToDictionary(x=>x.Key,x=>x.ToArray(),StringComparer.Ordinal);
                if(byPart.Count>0)
                {
                    progress?.Report("Updating external relationship targets...");
                    using var archive=ZipFile.Open(temp,ZipArchiveMode.Update);
                    var package=new PackageReader(archive);
                    foreach(var (part,changes) in byPart)
                    {
                        token.ThrowIfCancellationRequested();
                        // ZipArchiveMode.Update does not expose Length for entries opened for writing. Read before replacing.
                        var doc=package.Xml(part);
                        foreach(var change in changes)
                        {
                            var rel=ById(doc.Root!.Elements(P+"Relationship"),change.Link.RelationshipId);
                            if(rel==null||!IsType(rel,"externalLinkPath")||!IsExternal(rel)||(string?)rel.Attribute("Target")!=change.Link.StoredPath)
                                throw new InvalidOperationException("Link metadata changed: "+part);
                            rel.SetAttributeValue("Target",change.StoredTarget);
                            foreach(var alternate in change.AlternatePaths ?? Array.Empty<PlannedAlternatePath>())
                            {
                                var original=change.Link.AlternatePaths?.FirstOrDefault(x=>x.Id==alternate.Id)
                                    ?? throw new InvalidOperationException("Unknown alternate relationship.");
                                var altRel=ById(doc.Root.Elements(P+"Relationship"),alternate.Id);
                                if(altRel==null || !IsType(altRel,"externalLinkPath") || !IsExternal(altRel) ||
                                   (string?)altRel.Attribute("Target")!=original.StoredPath)
                                    throw new InvalidOperationException("Alternate metadata changed: "+part);
                                altRel.SetAttributeValue("Target",alternate.StoredTarget);
                            }
                        }
                        var entry=archive.GetEntry(part)!;var timestamp=entry.LastWriteTime;var attrs=entry.ExternalAttributes;
                        entry.Delete();var replacement=archive.CreateEntry(part,CompressionLevel.Optimal);replacement.LastWriteTime=timestamp;replacement.ExternalAttributes=attrs;
                        using var outStream=replacement.Open();doc.Save(outStream,SaveOptions.DisableFormatting);
                    }
                }
                progress?.Report("Verifying preserved package entries and updated relationships...");
                source.Position=0;
                using var originalZip=new ZipArchive(source,ZipArchiveMode.Read,true);
                using var stagedZip=ZipFile.OpenRead(temp);
                var original=new PackageReader(originalZip);var staged=new PackageReader(stagedZip);
                if(!original.Parts.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(staged.Parts.OrderBy(x=>x,StringComparer.Ordinal)))throw new InvalidDataException("Package parts changed unexpectedly.");
                foreach(var part in original.Parts)
                {
                    token.ThrowIfCancellationRequested();
                    if(byPart.TryGetValue(part,out var changes))
                    {
                        var expected=original.Xml(part);
                        foreach(var change in changes)
                        {
                            ById(expected.Root!.Elements(P+"Relationship"),change.Link.RelationshipId)!.SetAttributeValue("Target",change.StoredTarget);
                            foreach(var alternate in change.AlternatePaths ?? Array.Empty<PlannedAlternatePath>())
                                ById(expected.Root.Elements(P+"Relationship"),alternate.Id)!.SetAttributeValue("Target",alternate.StoredTarget);
                        }
                        if(!XNode.DeepEquals(expected.Root,staged.Xml(part).Root))throw new InvalidDataException("Unexpected relationship XML change: "+part);
                    }
                    else
                    {
                        using var a=original.Entry(part).Open();using var b=staged.Entry(part).Open();
                        if(Hash(a,token)!=Hash(b,token))throw new InvalidDataException("Unrelated part changed: "+part);
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if(SavePlanner.GetSnapshot(plan.Destination)!=plan.Snapshot)throw new InvalidOperationException("Destination changed while staging. Preview again.");
            // Do not cancel once atomic replacement begins; report committed status accurately.
            progress?.Report("Committing verified copy...");
            if(plan.Snapshot.Exists)
            {
                backup=Path.Combine(directory,Path.GetFileNameWithoutExtension(plan.Destination)+".backup-"+Guid.NewGuid().ToString("N")+Path.GetExtension(plan.Destination));
                File.Replace(temp,plan.Destination,backup,false);
            }
            else File.Move(temp,plan.Destination,false);
            return new(plan.Destination,backup);
        }
        finally {try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
internal static class DictionaryExtensions
{
    public static void AddOrMatch(this Dictionary<string,string> values,string key,string value)
    {
        if(values.TryGetValue(key,out var existing) && existing!=value)throw new InvalidOperationException("Inconsistent replacement group.");
        values[key]=value;
    }
}
