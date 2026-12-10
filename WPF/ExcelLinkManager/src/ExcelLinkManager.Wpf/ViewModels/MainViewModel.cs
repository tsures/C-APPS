using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Input;
using ExcelLinkManager.Core;
using ExcelLinkManager.Wpf.Infrastructure;
using ExcelLinkManager.Wpf.Services;

namespace ExcelLinkManager.Wpf.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly WorkbookAnalyzer _analyzer;
    private readonly LinkValidator _validator;
    private readonly SavePlanner _planner;
    private readonly WorkbookSaver _saver;
    private readonly IDialogService _dialogs;
    private WorkbookAnalysis? _analysis;
    private Dictionary<string,string> _replacements=new(StringComparer.Ordinal);
    private Dictionary<string,TargetInfo> _validation=new(StringComparer.Ordinal);
    private CancellationTokenSource? _cancellation;
    private bool _isBusy,_checkNetwork;
    private string _search="",_statusFilter="All statuses",_status="Open a workbook to begin.",_workbookPath="No workbook selected";
    private ReferenceRow? _selectedRow;
    private WorkbookGroup? _selectedGroup;
    private IReadOnlyList<ReferenceRow> _rows=Array.Empty<ReferenceRow>();
    private IReadOnlyList<WorkbookGroup> _groups=Array.Empty<WorkbookGroup>();
    private ICollectionView _results;
    public MainViewModel(WorkbookAnalyzer analyzer,LinkValidator validator,SavePlanner planner,WorkbookSaver saver,IDialogService dialogs)
    {
        _analyzer=analyzer;_validator=validator;_planner=planner;_saver=saver;_dialogs=dialogs;
        _results=CollectionViewSource.GetDefaultView(_rows);_results.Filter=Matches;
        OpenCommand=new AsyncRelayCommand(OpenAsync,()=>!IsBusy);
        ValidateCommand=new AsyncRelayCommand(ValidateAsync,()=>HasWorkbook&&!IsBusy);
        ReplaceCommand=new AsyncRelayCommand(ReplaceAsync,()=>!IsBusy&&CanSave&&ActiveGroup?.CanEdit==true);
        FolderCommand=new AsyncRelayCommand(FolderAsync,()=>!IsBusy&&CanSave&&_analysis?.Links.Any(x=>x.CanEdit&&x.Path.IsLocal)==true);
        DiscardCommand=new RelayCommand(Discard,()=>!IsBusy&&HasPending);
        SaveCommand=new AsyncRelayCommand(()=>SaveAsync(false),()=>!IsBusy&&CanSave&&HasPending);
        SaveAsCommand=new AsyncRelayCommand(()=>SaveAsync(true),()=>!IsBusy&&CanSave);
        CancelCommand=new RelayCommand(Cancel,()=>IsBusy&&_cancellation?.IsCancellationRequested==false);
    }
    public AsyncRelayCommand OpenCommand{get;}
    public AsyncRelayCommand ValidateCommand{get;}
    public AsyncRelayCommand ReplaceCommand{get;}
    public AsyncRelayCommand FolderCommand{get;}
    public RelayCommand DiscardCommand{get;}
    public AsyncRelayCommand SaveCommand{get;}
    public AsyncRelayCommand SaveAsCommand{get;}
    public RelayCommand CancelCommand{get;}
    public string WorkbookPath{get=>_workbookPath;private set=>SetProperty(ref _workbookPath,value);}
    public string Status{get=>_status;private set=>SetProperty(ref _status,value);}
    public bool IsBusy{get=>_isBusy;private set{if(SetProperty(ref _isBusy,value)){Raise(nameof(IsIdle));RefreshCommands();}}}
    public bool IsIdle=>!IsBusy;
    public bool CheckNetwork{get=>_checkNetwork;set=>SetProperty(ref _checkNetwork,value);}
    public bool HasWorkbook=>_analysis!=null;
    public bool HasPending=>_replacements.Count>0;
    public bool CanSave=>HasWorkbook&&_analysis!.SaveBlockers.Count==0;
    public string SaveState=>!HasWorkbook?"NO WORKBOOK":CanSave?"EDITABLE LINK METADATA":"READ-ONLY / SAVE BLOCKED";
    public string Coverage=>!HasWorkbook?"No analysis yet.":string.Join("\n",_analysis!.SaveBlockers.Select(x=>"BLOCK: "+x).Concat(_analysis.Warnings.Select(x=>"NOTE: "+x)));
    public int WorkbookCount=>_analysis?.Links.Select(x=>x.GroupKey).Distinct().Count()??0;
    public int ReferenceCount=>_rows.Count;
    public int ProblemCount=>_rows.Count(x=>x.FileStatus!="Found"||x.ReferenceStatus.StartsWith("Missing",StringComparison.Ordinal)||x.ReferenceStatus.StartsWith("Invalid",StringComparison.Ordinal));
    public int PendingCount=>_rows.Count(x=>x.ProposedReplacement.Length>0);
    public int VisibleCount=>_results is ListCollectionView view ? view.Count : _results.Cast<object>().Count();
    public string EmptyMessage=>!HasWorkbook?"Open an Excel workbook to inspect its outgoing links.":ReferenceCount==0?"No supported external link records found. Review coverage notes.":"No records match the current filters.";
    public string Search{get=>_search;set{if(SetProperty(ref _search,value))RefreshFilter();}}
    public string[] StatusOptions{get;}=["All statuses","Found","Missing","Inaccessible","Unresolved","Unsupported","Reference issues","Pending changes"];
    public string StatusFilter{get=>_statusFilter;set{if(SetProperty(ref _statusFilter,value))RefreshFilter();}}
    public ICollectionView Results=>_results;
    public IReadOnlyList<WorkbookGroup> Groups=>_groups;
    public WorkbookGroup? SelectedGroup{get=>_selectedGroup;set{if(SetProperty(ref _selectedGroup,value)){RefreshFilter();Raise(nameof(SelectionSummary));RefreshCommands();}}}
    public ReferenceRow? SelectedRow{get=>_selectedRow;set{if(SetProperty(ref _selectedRow,value)){Raise(nameof(SelectionSummary));RefreshCommands();}}}
    private WorkbookGroup? ActiveGroup=>SelectedGroup is {Key.Length:>0}?SelectedGroup:_groups.FirstOrDefault(x=>x.Key==SelectedRow?.Link?.GroupKey&&x.Key.Length>0);
    public string SelectionSummary=>ActiveGroup is { } g ? $"Selected workbook: {g.Label}  |  {g.Count} displayed-reference records" : "Select a workbook group or a reference row to replace its target.";
    private bool Matches(object obj)
    {
        if(obj is not ReferenceRow row)return false;
        if(SelectedGroup is {Key.Length:>0} group && row.Link?.GroupKey!=group.Key)return false;
        if(StatusFilter=="Reference issues" && !row.ReferenceStatus.StartsWith("Missing",StringComparison.Ordinal) && !row.ReferenceStatus.StartsWith("Invalid",StringComparison.Ordinal))return false;
        if(StatusFilter=="Pending changes"&&row.ProposedReplacement.Length==0)return false;
        if(StatusFilter is not ("All statuses" or "Reference issues" or "Pending changes")&&row.FileStatus!=StatusFilter)return false;
        return string.IsNullOrWhiteSpace(Search)||row.MatchesSearch(Search.Trim());
    }
    private void RefreshFilter(){_results.Refresh();Raise(nameof(VisibleCount));Raise(nameof(EmptyMessage));}
    private void RefreshCommands()
    {
        OpenCommand.Refresh();ValidateCommand.Refresh();ReplaceCommand.Refresh();FolderCommand.Refresh();DiscardCommand.Refresh();SaveCommand.Refresh();SaveAsCommand.Refresh();CancelCommand.Refresh();
    }
    private void NotifyState()
    {
        foreach(string name in new[]{nameof(HasWorkbook),nameof(HasPending),nameof(CanSave),nameof(SaveState),nameof(Coverage),nameof(WorkbookCount),nameof(ReferenceCount),nameof(ProblemCount),nameof(PendingCount),nameof(VisibleCount),nameof(EmptyMessage),nameof(SelectionSummary)})Raise(name);
        RefreshCommands();
    }
    private void RebuildRows(bool resetGroups=false)
    {
        if(_analysis==null)return;
        string? groupKey=SelectedGroup?.Key;var selected=SelectedRow?.Reference;
        var links=_analysis.Links.ToDictionary(x=>x.Index);
        var unknown=new TargetInfo("Unresolved","No target validation available.");
        TargetInfo Get(string key)=>_validation.TryGetValue(key,out var info)?info:unknown;
        _rows=_analysis.References.Select(reference=>{
            ExternalLink? link=reference.LinkIndex is int i&&links.TryGetValue(i,out var l)?l:null;
            string? replacement=link!=null&&_replacements.TryGetValue(link.GroupKey,out var path)?path:null;
            return new ReferenceRow(reference,link,Get(link?.Path.Resolved??""),Get(replacement??""),replacement,_validator);
        }).ToArray();
        // Recreate group status badges whenever validation or a proposal changes.
        // Preserve the selected group key so the UI does not jump to "All workbooks".
        var counts=_rows.Where(x=>x.Link!=null)
            .GroupBy(x=>x.Link!.GroupKey)
            .ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.Ordinal);
        _groups=new[]{new WorkbookGroup("","All workbooks","",_rows.Count,false)}
            .Concat(_analysis.Links.GroupBy(x=>x.GroupKey).Select(g=>
            {
                var link=g.First();
                var status=Get(link.Path.Resolved).Status;
                string proposed=_replacements.GetValueOrDefault(g.Key,"");
                string notice=status switch
                {
                    "Missing" => "MISSING FILE — expected at: " + link.Path.Resolved,
                    "Inaccessible" => "CANNOT ACCESS — check permissions or connectivity: " + link.Path.Resolved,
                    "Unresolved" => "NOT VERIFIED — original target location could not be confirmed.",
                    "Unsupported" => "UNSUPPORTED — this link cannot be repaired safely.",
                    _ => ""
                };
                if(link.BlockReason.Length>0)
                    notice+=(notice.Length>0?"\n":"")+"LINK EDITING BLOCKED — "+link.BlockReason;
                return new WorkbookGroup(g.Key,link.WorkbookName,link.Path.Resolved,
                    counts.GetValueOrDefault(g.Key),g.All(x=>x.CanEdit),status,notice,proposed);
            }).OrderBy(x=>x.Label,StringComparer.OrdinalIgnoreCase)).ToArray();
        Raise(nameof(Groups));
        _selectedGroup=_groups.FirstOrDefault(x=>x.Key==groupKey)??_groups[0];
        Raise(nameof(SelectedGroup));
        var sorts=_results.SortDescriptions.ToArray();
        _results=new ListCollectionView(_rows.ToList());_results.Filter=Matches;
        foreach(var sort in sorts)_results.SortDescriptions.Add(sort);
        Raise(nameof(Results));SelectedRow=_rows.FirstOrDefault(x=>x.Reference==selected);NotifyState();
    }
    private async Task RunAsync(Func<CancellationToken,IProgress<string>,Task> operation)
    {
        if(IsBusy)return;
        using var cts=new CancellationTokenSource();_cancellation=cts;IsBusy=true;
        var progress=new Progress<string>(value=>{if(!cts.IsCancellationRequested)Status=value;});
        try{await operation(cts.Token,progress);}
        catch(OperationCanceledException){Status="Operation canceled. No pending changes were applied by the canceled operation.";}
        catch(Exception ex){Status="Operation failed: "+ex.Message;_dialogs.Error("Excel Link Manager",ex.Message);}
        finally{_cancellation=null;IsBusy=false;NotifyState();}
    }
    private void Cancel(){_cancellation?.Cancel();Status="Cancellation requested. Waiting for any active filesystem call to return...";RefreshCommands();}
    public bool CanClose()
    {
        if(IsBusy){Cancel();return false;}
        return !HasPending||_dialogs.Confirm("Discard pending changes?","Close without saving pending workbook link changes?");
    }
    private Task OpenAsync()=>RunAsync(async(token,progress)=>{
        if(HasPending&&!_dialogs.Confirm("Discard pending changes?","Opening another workbook will discard unsaved replacements."))return;
        var path=_dialogs.OpenWorkbook();if(path==null)return;
        bool network=CheckNetwork;
        var data=await Task.Run(()=>{
            var analysis=_analyzer.Analyze(path,progress,token);
            var validation=_validator.Validate(analysis.Links.Select(x=>x.Path.Resolved),network,progress,token);
            return (analysis,validation);
        },token);
        token.ThrowIfCancellationRequested();_analysis=data.analysis;_validation=data.validation;_replacements=new(StringComparer.Ordinal);WorkbookPath=_analysis.SourcePath;
        _search="";_statusFilter="All statuses";_selectedGroup=null;_selectedRow=null;Raise(nameof(Search));Raise(nameof(StatusFilter));RebuildRows(true);
        Status=$"Analysis complete: {WorkbookCount} workbook target group(s), {ReferenceCount} records. {(_analysis.SaveBlockers.Count>0?"Saving blocked; review coverage notes.":"Ready for review.")}";
    });
    private Task ValidateAsync()=>RunAsync(async(token,progress)=>{
        var analysis=_analysis!;bool network=CheckNetwork;var paths=analysis.Links.Select(x=>x.Path.Resolved).Concat(_replacements.Values).ToArray();
        var validation=await Task.Run(()=>_validator.Validate(paths,network,progress,token),token);
        token.ThrowIfCancellationRequested();_validation=validation;RebuildRows();Status="Validation completed. File and reference states are independent.";
    });
    private Task ReplaceAsync()=>RunAsync(async(token,progress)=>{
        var group=ActiveGroup;if(group==null||!group.CanEdit)return;
        var current=_replacements.GetValueOrDefault(group.Key,group.Location);
        var path=_dialogs.PickTarget(current);if(path==null)return;
        var draft=new Dictionary<string,string>(_replacements,StringComparer.Ordinal){[group.Key]=Path.GetFullPath(path)};
        await ApplyDraftAsync(draft,token,progress);
        Status="Replacement staged for "+group.Label+". Review proposed columns; workbook is unchanged.";
    });
    private Task FolderAsync()=>RunAsync(async(token,progress)=>{
        string defaultFolder=ActiveGroup?.Location is string location&&Path.IsPathFullyQualified(location)?Path.GetDirectoryName(location)??"":"";
        var mapping=_dialogs.PickFolderMapping(defaultFolder);if(mapping==null)return;
        var draft=new Dictionary<string,string>(_replacements,StringComparer.Ordinal);int changed=0;
        foreach(var group in _analysis!.Links.Where(x=>x.CanEdit).GroupBy(x=>x.GroupKey))
        {
            var link=group.First();if(!link.Path.IsLocal&&!draft.ContainsKey(group.Key))continue;
            string current=draft.GetValueOrDefault(group.Key,link.Path.Resolved);
            string? target=PathResolver.ReplaceFolder(current,mapping.Value.OldFolder,mapping.Value.NewFolder);
            if(target==null||string.Equals(target,current,StringComparison.OrdinalIgnoreCase))continue;
            draft[group.Key]=target;changed++;
        }
        if(changed==0){Status="No matching targets under the old folder.";return;}
        await ApplyDraftAsync(draft,token,progress);Status=$"Folder mapping staged for {changed} workbook group(s), including subdirectories. Nothing saved.";
    });
    private async Task ApplyDraftAsync(Dictionary<string,string> draft,CancellationToken token,IProgress<string> progress)
    {
        foreach(var (key,path) in draft)
        {
            if(!PathResolver.IsWorkbook(path)||!Path.IsPathFullyQualified(path))throw new InvalidOperationException("Invalid replacement workbook: "+path);
            if(!_analysis!.Links.Any(x=>x.GroupKey==key))throw new InvalidOperationException("Unknown workbook group.");
        }
        bool network=CheckNetwork;
        var validation=await Task.Run(()=>_validator.Validate(draft.Values,network,progress,token),token);
        token.ThrowIfCancellationRequested();foreach(var (key,value) in validation)_validation[key]=value;
        _replacements=draft;RebuildRows();
    }
    private void Discard()
    {
        if(!HasPending)return;_replacements=new(StringComparer.Ordinal);RebuildRows();Status="All pending replacements discarded. Source workbook unchanged.";
    }
    private Task SaveAsync(bool saveAs)=>RunAsync(async(token,progress)=>{
        var analysis=_analysis!;
        string? destination=saveAs?_dialogs.PickDestination(analysis.SourcePath):analysis.SourcePath;
        if(destination==null)return;
        var draft=new Dictionary<string,string>(_replacements,StringComparer.Ordinal);bool network=CheckNetwork;
        var preview=await Task.Run(()=>{
            progress.Report("Building destination-aware save preview...");var plan=_planner.Build(analysis,draft,destination);
            var validation=_validator.Validate(plan.Links.Select(x=>x.Target),network,progress,token);
            var byIndex=analysis.References.Where(x=>x.LinkIndex.HasValue).GroupBy(x=>x.LinkIndex!.Value).ToDictionary(x=>x.Key,x=>x.ToArray());
            var rows=plan.Links.Select(x=>{
                var records=byIndex.GetValueOrDefault(x.Link.Index,Array.Empty<ReferenceRecord>());var info=validation[x.Target];
                var referenceStates=records.Where(r=>r.ReferenceType!="Link definition").Select(r=>_validator.CheckReference(info,r.TargetSheet,r.TargetAddress)).Distinct().ToArray();
                return new PreviewRow(x.Link.WorkbookName,x.Link.Path.Resolved,x.Link.StoredPath,x.Target,x.StoredTarget,info.Status,referenceStates.Length==0?"Workbook definition only":string.Join("; ",referenceStates),records.Length,x.Changed);
            }).ToArray();return(plan,rows);
        },token);
        token.ThrowIfCancellationRequested();
        if(!_dialogs.ConfirmSave(preview.plan,preview.rows)){Status="Save canceled in preview. Pending replacements retained.";return;}
        token.ThrowIfCancellationRequested();
        var result=await Task.Run(()=>_saver.Save(analysis,preview.plan,progress,token),token);
        // Commit has completed. Do not allow a canceled reload to masquerade as a canceled save.
        _replacements=new(StringComparer.Ordinal);_analysis=null;_rows=[];_groups=[];_selectedRow=null;_selectedGroup=null;
        _results=new ListCollectionView(new List<ReferenceRow>());_results.Filter=Matches;Raise(nameof(Results));Raise(nameof(Groups));Raise(nameof(SelectedRow));Raise(nameof(SelectedGroup));WorkbookPath=result.Destination;NotifyState();
        string message="Saved: "+result.Destination+(result.BackupPath==null?"":" | Backup: "+result.BackupPath);
        try
        {
            var loaded=await Task.Run(()=>{
                var current=_analyzer.Analyze(result.Destination,progress,token);
                var validation=_validator.Validate(current.Links.Select(x=>x.Path.Resolved),network,progress,token);return(current,validation);
            },token);
            _analysis=loaded.current;_validation=loaded.validation;RebuildRows(true);Status=message;
        }
        catch(Exception ex){Status=message+" | Reload did not complete: "+ex.Message;_dialogs.Error("Workbook saved; reload unavailable",Status);}
    });
}
