using System.Windows;
using ExcelLinkManager.Core;
using ExcelLinkManager.Wpf.ViewModels;

namespace ExcelLinkManager.Wpf.Views;

public partial class SavePreviewWindow:Window
{
    public SavePreviewWindow(SavePlan plan,IReadOnlyList<PreviewRow> rows)
    {
        InitializeComponent();
        DataContext=new PreviewModel(plan,rows);
    }
    private void Commit(object sender,RoutedEventArgs e)=>DialogResult=true;
    private sealed class PreviewModel(SavePlan plan,IReadOnlyList<PreviewRow> rows)
    {
        public string Destination=>plan.Destination;
        public IReadOnlyList<PreviewRow> Rows=>rows;
        public string Summary=>$"{plan.Changes.Count} relationship target(s) will change; {rows.Count} link definition(s) reviewed.";
        public string BackupMessage=>plan.Snapshot.Exists?"An existing file will be replaced. A uniquely named backup will be kept beside it.":"A new workbook copy will be created. The source will not be changed.";
        public string IssuesMessage=>$"{rows.Count(x=>x.FileStatus!="Found")} target(s) not confirmed readable; {rows.Count(x=>x.ReferenceStatus.Contains("Missing worksheet",StringComparison.Ordinal)||x.ReferenceStatus.Contains("Invalid address",StringComparison.Ordinal))} link definition(s) with known reference issues.";
    }
}
