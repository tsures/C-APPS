using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Bridge
{
    internal static void Run(string port,int mode,Screen? screen,int rows,bool benchmark,Action<string> result,IProgress<string> status,CancellationToken token)
    {
        int width=mode<2?320:480,height=mode<2?480:320;
        using var serial=new Link(port);
        void Write(byte[] data)=>serial.Write(data,0,data.Length);
        Write(Protocol.Command(109));
        Write(Protocol.Orientation(mode,width,height));
        Write(Protocol.Command(110,64));
        if(benchmark)
        {
            result(Benchmark(serial,width,height,status,token));
            return;
        }
        var bounds=screen?.Bounds??new Rectangle(0,0,width,height);
        using var capture=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format32bppRgb);
        using var canvas=Graphics.FromImage(capture);
        using var image=new Bitmap(width,height,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(image);
        g.InterpolationMode=InterpolationMode.HighQualityBilinear;
        double scale=Math.Min((double)width/bounds.Width,(double)height/bounds.Height);
        int w=(int)Math.Round(bounds.Width*scale),h=(int)Math.Round(bounds.Height*scale);
        var target=new Rectangle((width-w)/2,(height-h)/2,w,h);
        byte[] bgra=new byte[width*height*4],current=new byte[width*height*2];
        var panel=new Panel(width,height,serial.Write);
        Point? Locate()
        {
            var mouse=Cursor.Position;
            if(!bounds.Contains(mouse)) return null;
            return new Point(target.X+(int)((long)(mouse.X-bounds.X)*w/bounds.Width),
                             target.Y+(int)((long)(mouse.Y-bounds.Y)*h/bounds.Height));
        }
        long lastBytes=0;
        int lastMoves=0, updates=0;
        var timer=Stopwatch.StartNew();
        status.Report("Connected to "+port+". Sending pixels…");
        while(!token.IsCancellationRequested)
        {
            long start=Environment.TickCount64;
            if(screen==null)
            {
                g.Clear(Color.Black);
                using var font=new Font("Segoe UI",20,FontStyle.Bold,GraphicsUnit.Pixel);
                g.DrawString($"TURZX   {width} × {height}   TOP",font,Brushes.White,16,16);
                Brush[] colors=[Brushes.Red,Brushes.Lime,Brushes.Blue];
                for(int i=0;i<3;i++) g.FillRectangle(colors[i],12+i*(width-24)/3,64,(width-24)/3,height-85);
                g.DrawRectangle(Pens.White,2,2,width-5,height-5);
            }
            else
            {
                if(!Array.Exists(Screen.AllScreens,s=>s.DeviceName==screen.DeviceName && s.Bounds==bounds))
                    throw new InvalidOperationException("Display layout changed. Refresh and reselect the source.");
                canvas.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
                canvas.Flush();
                g.Clear(Color.Black);
                g.DrawImage(capture,target,0,0,bounds.Width,bounds.Height,GraphicsUnit.Pixel);
            }
            g.Flush();
            var locked=image.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,image.PixelFormat);
            try{Marshal.Copy(locked.Scan0,bgra,0,bgra.Length);}
            finally{image.UnlockBits(locked);}
            Protocol.Pack(bgra,current);
            if(screen==null)
            {
                panel.Sweep(current,rows,()=>null,()=>token.IsCancellationRequested);
                break;
            }
            if(panel.Sweep(current,rows,Locate,()=>token.IsCancellationRequested)) updates++;
            double seconds=timer.Elapsed.TotalSeconds;
            if(seconds>=1)
            {
                status.Report($"{screen.DeviceName}   •   {updates/seconds:F1} desktop updates/s   •   {(panel.Bytes-lastBytes)/1024/seconds:F1} KiB/s\n{(panel.Moves-lastMoves)/seconds:F1} cursor changes/s   •   {rows} rows per strip");
                lastBytes=panel.Bytes;
                lastMoves=panel.Moves;
                updates=0;
                timer.Restart();
            }
            // Limit capture on a static desktop while polling the pointer more often.
            while(!token.IsCancellationRequested && Environment.TickCount64-start<33)
            {
                panel.Move(Locate());
                token.WaitHandle.WaitOne(5);
            }
        }
    }

    private static string Benchmark(Link serial,int width,int height,IProgress<string> status,CancellationToken token)
    {
        byte[] header=Protocol.Command(197,0,0,width-1,height-1);
        byte[][] frames=[new byte[width*height*2],new byte[width*height*2]];
        for(int n=0;n<2;n++)
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int rgb=((x*31/width)<<11)|((y*50/height)<<5)|(n==0?10:20);
            int i=(y*width+x)*2;
            frames[n][i]=(byte)rgb;
            frames[n][i+1]=(byte)(rgb>>8);
        }
        if(serial.Direct)
        {
            var output=new System.Text.StringBuilder("WinUSB • v4 queued benchmark • 3 frames/test");
            var cases=new[]{(16384,0),(16384,1),(16384,2),(16384,4),(16384,8),(16384,16),(65536,4),(65536,8)};
            int testIndex=0;
            foreach(var (size,depth) in cases)
            {
                string label=$"{size/1024} KiB / {(depth==0?"sync":$"Q{depth}")}";
                status.Report($"Test {++testIndex}/{cases.Length}: {label}");
                double total=0,max=0; int count=0;
                var watch=Stopwatch.StartNew();
                for(int i=0;i<3;i++)
                {
                    if(token.IsCancellationRequested) return output.ToString()+"\nStopped.";
                    serial.Write(header,0,header.Length);
                    byte[] pixels=frames[i%2];
                    if(depth>0)
                    {
                        var timing=serial.WriteQueued(pixels,size,depth);
                        total+=timing.totalMs; count+=timing.count; max=Math.Max(max,timing.maxMs);
                    }
                    else for(int offset=0;offset<pixels.Length;offset+=size)
                    {
                        long start=Stopwatch.GetTimestamp();
                        serial.Write(pixels,offset,Math.Min(size,pixels.Length-offset));
                        double ms=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        total+=ms; count++; max=Math.Max(max,ms);
                    }
                }
                double rate=900/watch.Elapsed.TotalSeconds;
                output.Append($"\n{label}: {rate:F1} KiB/s | {rate/300:F2} FPS | {total/count:F1}/{max:F1} ms avg/max");
            }
            return output.ToString();
        }
        var report=new System.Text.StringBuilder((serial.Direct?"WinUSB":"Serial")+"   •   Host transfer speed   •   3 frames per test");
        int index=0;
        var tests=serial.Direct ? new[]{(width*8,false),(16384,false),(65536,false),(307200,false)}
            : new[]{(width*8,true),(width*8,false),(16384,false),(65536,false)};
        foreach(var (size,flush) in tests)
        {
            string label=$"{size:N0} B   {(serial.Direct?"bulk":flush?"flush each":"batch")}";
            status.Report($"Test {++index}/4   •   {label}\nSending three 300 KiB gradients…");
            var clock=Stopwatch.StartNew();
            for(int i=0;i<3;i++)
            {
                if(token.IsCancellationRequested) return "Benchmark stopped.";
                serial.Write(header,0,header.Length);
                byte[] pixels=frames[i%2];
                for(int pos=0;pos<pixels.Length;pos+=size)
                    serial.Write(pixels,pos,Math.Min(size,pixels.Length-pos));
                if(flush) serial.Flush();
            }
            if(!flush) serial.Flush();
            clock.Stop();
            double rate=900/clock.Elapsed.TotalSeconds;
            report.Append($"\n{label}   •   {rate:F1} KiB/s   •   {rate/300:F2} full frames/s");
        }
        return report.ToString();
    }
}
