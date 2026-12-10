using System.IO;
using System.Windows;
using Microsoft.Win32;
using ExcelLinkManager.Core;
using ExcelLinkManager.Wpf.ViewModels;
using ExcelLinkManager.Wpf.Views;

namespace ExcelLinkManager.Wpf.Services;

public sealed class DialogService : IDialogService
{
    private static Window Owner=>Application.Current.MainWindow;
    public string? OpenWorkbook()
    {
        var dialog=new OpenFileDialog {Title="Analyze an Excel workbook",Filter="Supported workbooks (*.xlsx;*.xlsm)|*.xlsx;*.xlsm|All files (*.*)|*.*",CheckFileExists=true,Multiselect=false};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public string? PickTarget(string current)
    {
        var dialog=new OpenFileDialog{Title="Select replacement workbook",Filter="Excel workbooks|*.xlsx;*.xlsm;*.xls;*.xlsb;*.xltx;*.xltm;*.xlt;*.xlam;*.xla",CheckFileExists=true,Multiselect=false};
        if(Path.IsPathFullyQualified(current) && !current.StartsWith(@"\\"))dialog.FileName=Path.GetFileName(current);
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public (string OldFolder,string NewFolder)? PickFolderMapping(string oldFolder)
    {
        var window=new FolderMapWindow(oldFolder){Owner=Owner};
        return window.ShowDialog()==true?(window.OldFolder,window.NewFolder):null;
    }
    public string? PickDestination(string source)
    {
        string ext=Path.GetExtension(source);
        var dialog=new SaveFileDialog{Title="Save updated workbook as",Filter=$"Excel workbook (*{ext})|*{ext}",DefaultExt=ext,AddExtension=true,OverwritePrompt=false,CheckPathExists=true,FileName=Path.GetFileNameWithoutExtension(source)+" - updated"+ext,InitialDirectory=Path.GetDirectoryName(source)};
        return dialog.ShowDialog(Owner)==true?dialog.FileName:null;
    }
    public bool Confirm(string title,string message)=>MessageBox.Show(Owner,message,title,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    public bool ConfirmSave(SavePlan plan,IReadOnlyList<PreviewRow> rows)=>new SavePreviewWindow(plan,rows){Owner=Owner}.ShowDialog()==true;
    public void Error(string title,string message)=>MessageBox.Show(Owner,message,title,MessageBoxButton.OK,MessageBoxImage.Error);
}
