using ExcelLinkManager.Core;

namespace ExcelLinkManager.Wpf.ViewModels;

public sealed class ReferenceRow
{
    public ReferenceRow(ReferenceRecord reference,ExternalLink? link,TargetInfo original,TargetInfo proposed,string? replacement,LinkValidator validator)
    {
        Reference=reference;Link=link;ProposedReplacement=replacement??"";
        FileStatus=link==null?(reference.ReferenceType.StartsWith("Unsupported",StringComparison.Ordinal)?"Unsupported":"Unresolved"):original.Status;
        ReferenceStatus=FileStatus is "Unsupported" or "Unresolved"?"Not checked":validator.CheckReference(original,reference.TargetSheet,reference.TargetAddress);
        ProposedFileStatus=replacement==null?"":proposed.Status;
        ProposedReferenceStatus=replacement==null?"":validator.CheckReference(proposed,reference.TargetSheet,reference.TargetAddress);
        Detail=string.Join("\n",new[]{reference.Note,link?.BlockReason,link?.Path.Note,original.Detail,replacement==null?null:proposed.Detail}.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct());
    }
    public ReferenceRecord Reference {get;}
    public ExternalLink? Link {get;}
    public string SourceWorksheet=>Reference.SourceWorksheet;
    public string SourceLocation=>Reference.SourceLocation;
    public string ReferenceType=>Reference.ReferenceType;
    public string OriginalReference=>Reference.OriginalReference;
    public string ReferencedWorkbook=>Link?.WorkbookName??"(unknown)";
    public string ReferencedWorksheet=>Reference.TargetSheet;
    public string ReferencedRange=>Reference.TargetAddress;
    public string StoredPath=>Link?.StoredPath??(ReferenceType=="Unsupported relationship"?OriginalReference:"");
    public string ResolvedLocation=>Link?.Path.Resolved??"";
    public string PathType=>Link?.Path.Kind??"Unresolved";
    public string FileStatus{get;}
    public string ReferenceStatus{get;}
    public string ProposedReplacement{get;}
    public string ProposedFileStatus{get;}
    public string ProposedReferenceStatus{get;}
    public string Detail{get;}
    public bool MatchesSearch(string term)=>new[]{SourceWorksheet,SourceLocation,ReferenceType,OriginalReference,ReferencedWorkbook,ReferencedWorksheet,ReferencedRange,StoredPath,ResolvedLocation,PathType,FileStatus,ReferenceStatus,ProposedReplacement,ProposedFileStatus,ProposedReferenceStatus,Detail}.Any(value=>value.Contains(term,StringComparison.OrdinalIgnoreCase));
}
public sealed record WorkbookGroup(string Key,string Label,string Location,int Count,bool CanEdit,
    string FileStatus = "", string Notice = "", string ProposedPath = "")
{
    public bool HasNotice => Notice.Length > 0;
    public bool HasProposal => ProposedPath.Length > 0;
}
public sealed record PreviewRow(string Workbook,string Original,string StoredPath,string Target,string NewStoredPath,string FileStatus,string ReferenceStatus,int References,bool Changed);
