using ExcelLinkManager.Core;
using ExcelLinkManager.Wpf.ViewModels;

namespace ExcelLinkManager.Wpf.Services;

public interface IDialogService
{
    string? OpenWorkbook();
    string? PickTarget(string current);
    (string OldFolder,string NewFolder)? PickFolderMapping(string oldFolder);
    string? PickDestination(string source);
    bool Confirm(string title,string message);
    bool ConfirmSave(SavePlan plan,IReadOnlyList<PreviewRow> rows);
    void Error(string title,string message);
}
