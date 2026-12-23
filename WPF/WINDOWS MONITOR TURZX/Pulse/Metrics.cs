using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

sealed class Metrics
{
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle,out ulong kernel,out ulong user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    [StructLayout(LayoutKind.Sequential)]
    struct Memory { public uint size,load; public ulong total,free,page,pageFree,virt,virtFree,extended; }
    public static readonly string[] Names=["CPU","RAM","Download","Upload","Processes","Used RAM"];
    public double[] Values=new double[6];
    public double[][] History=Names.Select(_=>new double[60]).ToArray();
    public record Row(string Name,int Id,double Cpu,double Mb);
    public List<Row> Rows=new();
    Dictionary<int,double> previous=new();
    Dictionary<string,(long rx,long tx)> net=new();
    ulong lastTotal,lastIdle;
    long stamp;
    public double Capacity;
    public void Sample()
    {
        long now=Stopwatch.GetTimestamp();
        double dt=Math.Max(.001,Stopwatch.GetElapsedTime(stamp,now).TotalSeconds);
        if(!GetSystemTimes(out var idle,out var kernel,out var user)) throw new InvalidOperationException("CPU counters unavailable");
        ulong total=kernel+user;
        Values[0]=lastTotal>0 && total>lastTotal ? Math.Clamp(100*(1-(double)(idle-lastIdle)/(total-lastTotal)),0,100):0;
        lastTotal=total;lastIdle=idle;
        Memory m=new(){size=(uint)Marshal.SizeOf<Memory>()};
        if(!GlobalMemoryStatusEx(ref m)) throw new InvalidOperationException("Memory counters unavailable");
        Capacity=m.total/1073741824d;
        Values[5]=(m.total-m.free)/1073741824d;
        Values[1]=100*Values[5]/Capacity;
        var next=new Dictionary<string,(long,long)>();
        Values[2]=Values[3]=0;
        foreach(var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(n.OperationalStatus!=OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            try {
                var s=n.GetIPStatistics();
                next[n.Id]=(s.BytesReceived,s.BytesSent);
                if(net.TryGetValue(n.Id,out var old)){
                    Values[2]+=Math.Max(0,s.BytesReceived-old.rx)*8e-6/dt;
                    Values[3]+=Math.Max(0,s.BytesSent-old.tx)*8e-6/dt;
                }
            } catch(NetworkInformationException){}
        }
        net=next;
        var times=new Dictionary<int,double>();
        var rows=new List<Row>();
        var processes=Process.GetProcesses();
        Values[4]=processes.Length;
        foreach(var p in processes) using(p)
        {
            try {
                if(p.Id==0)continue;
                double cpu=p.TotalProcessorTime.TotalSeconds;
                times[p.Id]=cpu;
                double pct=previous.TryGetValue(p.Id,out double old)?Math.Clamp((cpu-old)*100/dt/Environment.ProcessorCount,0,100):0;
                rows.Add(new(p.ProcessName,p.Id,pct,p.WorkingSet64/1048576d));
            } catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ArgumentException){}
        }
        Rows=rows;previous=times;stamp=now;
        for(int i=0;i<6;i++){Array.Copy(History[i],1,History[i],0,59);History[i][59]=Values[i];}
    }
    public string Format(int i,double v)=>i switch{
        0 or 1=>$"{v:F0}%",2 or 3=>v<1?$"{v*1000:F0} Kbps":$"{v:F1} Mbps",5=>$"{v:F1} GiB",_=>$"{v:F0}"};
    public string Read(int i)=>Format(i,Values[i]);
}
