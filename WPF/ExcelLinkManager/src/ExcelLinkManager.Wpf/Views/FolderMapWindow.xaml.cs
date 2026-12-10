using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace ExcelLinkManager.Wpf.Views;

public partial class FolderMapWindow:Window
{
    public FolderMapWindow(string oldFolder){InitializeComponent();OldPath.Text=oldFolder;}
    public string OldFolder=>OldPath.Text.Trim();
    public string NewFolder=>NewPath.Text.Trim();
    private void BrowseOld(object sender,RoutedEventArgs e){var path=Browse("Select old folder");if(path!=null)OldPath.Text=path;}
    private void BrowseNew(object sender,RoutedEventArgs e){var path=Browse("Select new folder");if(path!=null)NewPath.Text=path;}
    private string? Browse(string title){var dialog=new OpenFolderDialog{Title=title,Multiselect=false};return dialog.ShowDialog(this)==true?dialog.FolderName:null;}
    private void Accept(object sender,RoutedEventArgs e)
    {
        if(!Path.IsPathFullyQualified(OldFolder)||!Path.IsPathFullyQualified(NewFolder)){ErrorText.Text="Enter two fully qualified folder paths.";return;}
        DialogResult=true;
    }
}
