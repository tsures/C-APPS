using System;
using System.Linq;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Screen=System.Windows.Forms.Screen;

public partial class MainWindow : Window
{
    [STAThread]
    public static void Main() => new Application().Run(new MainWindow());
    private CancellationTokenSource? active;
    private bool closing;
    private Screen[] screens=[];
    public MainWindow()
    {
        InitializeComponent();
        Refresh(this,new RoutedEventArgs());
        Closing+=(_,e)=>{
            if(active==null) return;
            e.Cancel=true;
            closing=true;
            Halt(this,new RoutedEventArgs());
        };
    }
    private void Refresh(object sender,RoutedEventArgs args)
    {
        Ports.ItemsSource=null;
        try
        {
            string activeLink=Link.Detect();
            Ports.ItemsSource=new[]{activeLink};
            Ports.SelectedIndex=0;
            Status.Text=activeLink=="WinUSB"?"WinUSB detected. Run Test pattern before benchmarking.":"Serial baseline on "+activeLink+". Run Benchmark and save the readings before switching drivers.";
        }
        catch(Exception ex){Status.Text=ex.Message;}
        screens=Screen.AllScreens;
        Displays.ItemsSource=screens.Select(s=>$"{s.DeviceName}   {s.Bounds.Width} × {s.Bounds.Height}   {(s.Primary?"Primary":"")}").ToArray();
        Displays.SelectedIndex=-1;
    }
    private void Halt(object sender,RoutedEventArgs args)
    {
        active?.Cancel();
        Status.Text="Finishing the current transfer…";
    }
    private async void Start(object sender,RoutedEventArgs args)
    {
        if(active!=null) return;
        if(Ports.SelectedItem is not string port){Status.Text="Connect the panel and click Refresh.";return;}
        bool benchmark=sender==Bench;
        bool test=sender==Test || benchmark;
        int rows=new[]{8,16,32,64}[Strip.SelectedIndex];
        string? report=null;
        if(!test && Displays.SelectedIndex<0){Status.Text="Choose the Windows display to capture first.";return;}
        var source=test ? null : screens[Displays.SelectedIndex];
        int mode=Mode.SelectedIndex;
        using var stop=new CancellationTokenSource();
        active=stop;
        Bench.IsEnabled=Options.IsEnabled=Test.IsEnabled=Stream.IsEnabled=false;
        Stop.IsEnabled=true;
        Status.Text="Checking USB identity on "+port+"…";
        try
        {
            var progress=new Progress<string>(s=>{if(active==stop && !stop.IsCancellationRequested) Status.Text=s;});
            await Task.Run(()=>{
                Bridge.Run(port,mode,source,rows,benchmark,s=>report=s,progress,stop.Token);
            });
            Status.Text=report ?? (test && !stop.IsCancellationRequested ? "Pattern sent. Check for red, green and blue bars, upright text and a complete border." : "Stopped. The panel retains the last image.");
        }
        catch(UnauthorizedAccessException){Status.Text="Access denied. Exit the vendor utility in the system tray and retry.";}
        catch(Exception ex){Status.Text=ex.Message;}
        finally
        {
            active=null;
            Bench.IsEnabled=Options.IsEnabled=Test.IsEnabled=Stream.IsEnabled=true;
            Stop.IsEnabled=false;
            if(closing) Close();
        }
    }
}
