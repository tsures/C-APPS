using System.Windows;
using ExcelLinkManager.Core;
using ExcelLinkManager.Wpf.Services;
using ExcelLinkManager.Wpf.ViewModels;
using ExcelLinkManager.Wpf.Views;

namespace ExcelLinkManager.Wpf;

public partial class App : Application
{
    private void OnStartup(object sender,StartupEventArgs e)
    {
        var viewModel=new MainViewModel(new WorkbookAnalyzer(),new LinkValidator(),new SavePlanner(),new WorkbookSaver(),new DialogService());
        MainWindow=new MainWindow {DataContext=viewModel};
        MainWindow.Show();
    }
}
