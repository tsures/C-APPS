namespace ExcelLinkManager.Core;

public sealed class SavePlanner
{
    public SavePlan Build(WorkbookAnalysis analysis,IReadOnlyDictionary<string,string> replacements,string destination)
    {
        if(analysis.SaveBlockers.Count>0)throw new InvalidOperationException("Saving is blocked:\n"+string.Join("\n",analysis.SaveBlockers.Take(10)));
        destination=Path.GetFullPath(destination);
        if(!string.Equals(Path.GetExtension(analysis.SourcePath),Path.GetExtension(destination),StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Save As must preserve the original workbook extension (.xlsx or .xlsm).");
        bool relocated=!string.Equals(Path.GetDirectoryName(analysis.SourcePath),Path.GetDirectoryName(destination),StringComparison.OrdinalIgnoreCase);
        var result=new List<PlannedLink>();
        foreach(var link in analysis.Links)
        {
            if(!link.CanEdit)throw new InvalidOperationException("Unsupported link ["+link.Index+"].");
            bool replaced=replacements.TryGetValue(link.GroupKey,out string? newPath);
            string target=replaced?Path.GetFullPath(newPath!):link.Path.Resolved;
            string stored=link.StoredPath;
            if(replaced || relocated && link.Path.Kind=="Relative path")
            {
                if(!Path.IsPathFullyQualified(target) || !PathResolver.IsWorkbook(target))throw new InvalidOperationException("Replacement is not a fully qualified workbook path: "+target);
                stored=PathResolver.ToFileUri(target);
                var check=PathResolver.Resolve(stored,destination);
                if(!check.IsLocal || !string.Equals(check.Resolved,target,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Path cannot be safely encoded: "+target);
            }
            if((replaced||link.Path.IsLocal) && string.Equals(target,destination,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Destination would overwrite an external target: "+target);
            var alternates=new List<PlannedAlternatePath>();
            foreach(var alternate in link.AlternatePaths ?? Array.Empty<ExternalPathRelationship>())
            {
                string alternateStored=alternate.StoredPath;
                if(replaced || relocated && link.Path.Kind=="Relative path" || relocated && alternate.IsRelative)
                {
                    if(alternate.IsRelative)
                    {
                        alternateStored=PathResolver.ToRelativeUri(Path.GetDirectoryName(destination)!,target);
                    }
                    else alternateStored=PathResolver.ToFileUri(target);
                    var verified=PathResolver.Resolve(alternateStored,destination);
                    if(!verified.IsLocal || !string.Equals(verified.Resolved,target,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Alternate target path cannot be encoded safely.");
                }
                alternates.Add(new(alternate.Id,alternateStored));
            }
            result.Add(new(link,target,stored,alternates.AsReadOnly()));
        }
        if(replacements.Keys.Any(key=>!analysis.Links.Any(l=>l.GroupKey==key)))throw new InvalidOperationException("Replacement no longer corresponds to an analyzed workbook.");
        return new(destination,result.AsReadOnly(),GetSnapshot(destination));
    }
    internal static DestinationSnapshot GetSnapshot(string path)
    {
        var info=new FileInfo(path);
        return info.Exists?new(true,info.Length,info.LastWriteTimeUtc):new(false,0,DateTime.MinValue);
    }
}
