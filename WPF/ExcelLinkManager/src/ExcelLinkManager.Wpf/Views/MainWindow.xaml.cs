using System.ComponentModel;
using System.Windows;
using ExcelLinkManager.Wpf.ViewModels;

namespace ExcelLinkManager.Wpf.Views;

public partial class MainWindow : Window
{
    public MainWindow()=>InitializeComponent();
    private void OnClosing(object? sender,CancelEventArgs e)
    {if(DataContext is MainViewModel vm&&!vm.CanClose())e.Cancel=true;}
}
