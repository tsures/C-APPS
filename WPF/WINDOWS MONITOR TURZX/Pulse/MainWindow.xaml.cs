using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

public partial class MainWindow:Window
{
    [STAThread] public static void Main()=>new Application().Run(new MainWindow());
    readonly string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TurzxPulse","settings.json");
    readonly Metrics metrics=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};
    readonly WriteableBitmap bitmap=new(480,320,96,96,PixelFormats.Bgr32,null);
    readonly ComboBox[] slots;
    Settings s=new();
    int page;
    long since;
    bool updating,busy,ready,closing;
    byte[]? latest;
    CancellationTokenSource? stop;
    public MainWindow(){
        InitializeComponent();
        try{if(File.Exists(path)&&JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)) is Settings cfg && cfg.Valid())s=cfg;}
        catch(Exception ex){Note.Text=ex.Message;}
        Preview.Source=bitmap;
        slots=[One,Two,Three,Four];
        void Bind(ComboBox box,string[] options,int index){
            box.ItemsSource=options;box.SelectedIndex=index;box.SelectionChanged+=(_,_)=>Change();
        }
        Bind(Theme,["Neon HUD","Minimal","Ultraviolet"],s.Theme);
        Bind(Accent,["Theme default","Cyan","Mint","Amber","Rose"],s.Accent);
        Bind(Sort,["CPU usage","Memory usage"],s.ByMemory?1:0);
        for(int i=0;i<4;i++)Bind(slots[i],Metrics.Names,s.Slots[i]);
        Delay.Value=s.Seconds;DurationChanged(null!,null!);
        Flip.IsChecked=s.Flip;Play.IsChecked=s.Rotate;
        Flip.Click+=(_,_)=>Change();Play.Click+=(_,_)=>Change();
        page=s.Order.First(i=>s.Enabled[i]);RefreshList(page);since=Environment.TickCount64;
        Closing+=(_,e)=>{if(stop!=null){e.Cancel=true;closing=true;timer.Stop();stop.Cancel();}};
        timer.Tick+=async(_,_)=>await Tick();
        Loaded+=async(_,_)=>{timer.Start();await Tick();};
    }
    void DurationChanged(object o,RoutedPropertyChangedEventArgs<double> e){
        if(Delay==null)return;
        Duration.Text=$"Rotate every {Delay.Value:0} seconds";
        if(IsLoaded)Change();
    }
    void Change(){
        s.Theme=Theme.SelectedIndex;s.Accent=Accent.SelectedIndex;s.Rotate=Play.IsChecked==true;
        s.ByMemory=Sort.SelectedIndex==1;s.Flip=Flip.IsChecked==true;s.Seconds=(int)Delay.Value;
        s.Slots=slots.Select(c=>c.SelectedIndex).ToArray();
        since=Environment.TickCount64;
        try{
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(s));File.Move(path+".tmp",path,true);Note.Text="";
        }catch(Exception ex){Note.Text="Settings could not be saved. "+ex.Message;}
        Render();
    }
    void RefreshList(int id){
        updating=true;
        Pages.ItemsSource=s.Order.Select(i=>"  "+Dashboard.Pages[i]+(s.Enabled[i]?"":"   (hidden)")).ToArray();
        Pages.SelectedIndex=Array.IndexOf(s.Order,id);updating=false;
        ToggleButton.Content=s.Enabled[id]?"Hide":"Show";
    }
    void Choose(object o,SelectionChangedEventArgs e){
        if(updating||Pages.SelectedIndex<0)return;
        int id=s.Order[Pages.SelectedIndex];ToggleButton.Content=s.Enabled[id]?"Hide":"Show";
        if(s.Enabled[id]){page=id;since=Environment.TickCount64;Render();}
    }
    void Move(int d){
        int i=Pages.SelectedIndex,j=i+d;if(i<0||j<0||j>=5)return;
        (s.Order[i],s.Order[j])=(s.Order[j],s.Order[i]);RefreshList(s.Order[j]);Change();
    }
    void Up(object o,RoutedEventArgs e)=>Move(-1);
    void Down(object o,RoutedEventArgs e)=>Move(1);
    void Toggle(object o,RoutedEventArgs e){
        if(Pages.SelectedIndex<0)return;
        int id=s.Order[Pages.SelectedIndex];
        if(s.Enabled[id]&&s.Enabled.Count(v=>v)==1){Note.Text="Keep at least one screen visible.";return;}
        s.Enabled[id]=!s.Enabled[id];
        if(!s.Enabled[page])page=s.Order.First(i=>s.Enabled[i]);
        if(s.Enabled[id])page=id;
        RefreshList(page);Change();
    }
    void Step(int d){
        var ids=s.Order.Where(i=>s.Enabled[i]).ToArray();
        page=ids[(Array.IndexOf(ids,page)+ids.Length+d)%ids.Length];
        RefreshList(page);since=Environment.TickCount64;Render();
    }
    void Back(object o,RoutedEventArgs e)=>Step(-1);
    void Forward(object o,RoutedEventArgs e)=>Step(1);
    async Task Tick(){
        if(busy)return;
        busy=true;ready=false;
        try{
            await Task.Run(metrics.Sample);ready=true;
            if(s.Rotate&&Environment.TickCount64-since>=s.Seconds*1000)Step(1);else Render();
        }catch(Exception ex){Note.Text=ex.Message;}
        finally{busy=false;}
    }
    void Render(){
        if(!ready)return;
        byte[] bytes=Dashboard.Draw(metrics,s,page);
        bitmap.WritePixels(new Int32Rect(0,0,480,320),bytes,1920,0);
        byte[] rgb=new byte[307200];Protocol.Pack(bytes,rgb);Interlocked.Exchange(ref latest,rgb);
    }
    async void Connect(object o,RoutedEventArgs e){
        if(stop!=null){stop.Cancel();Usb.IsEnabled=false;return;}
        using var source=new CancellationTokenSource();stop=source;
        int mode=s.Flip?3:2;
        Usb.Content="Disconnect";Flip.IsEnabled=false;Status.Text="Opening WinUSB…";
        try{
            await Task.Run(()=>{
                using var link=new Link("WinUSB");
                void Send(byte[] v)=>link.Write(v,0,v.Length);
                Send(Protocol.Command(109));Send(Protocol.Orientation(mode,480,320));Send(Protocol.Command(110,64));
                var device=new Panel(480,320,link.Write);
                byte[]? sent=null;
                while(!source.IsCancellationRequested){
                    var frame=Volatile.Read(ref latest);
                    if(frame!=null&&sent!=frame){
                        long before=device.Bytes;
                        device.Sweep(frame,16,()=>null,()=>source.IsCancellationRequested);
                        sent=frame;
                        string msg=$"WinUSB connected   •   {(device.Bytes-before)/1024d:F1} KiB sent in last update";
                        Dispatcher.InvokeAsync(()=>Status.Text=msg);
                    }
                    source.Token.WaitHandle.WaitOne(35);
                }
            });
            Status.Text="Preview only";
        }catch(Exception ex){Status.Text=ex.Message;}
        finally{stop=null;Usb.Content="Connect WinUSB";Usb.IsEnabled=Flip.IsEnabled=true;if(closing)Close();}
    }
}
