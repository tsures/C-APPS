using System;
using System.ComponentModel;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

internal sealed class Link : IDisposable
{
    const string Id=@"USB\VID_1A86&PID_5722\USB35INCHIPSV2";
    const string Root=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum\"+Id;
    const string Params=Root+@"\Device Parameters";
    SerialPort? serial;
    SafeFileHandle? file;
    IntPtr control,data;
    public bool Direct=>serial==null;
    public static string Detect()
    {
        if(CM_Locate_DevNodeW(out _,Id,0)!=0) throw new IOException("USB35INCHIPSV2 offline. Reconnect the panel and click Refresh.");
        string service=Registry.GetValue(Root,"Service","") as string ?? "";
        if(service.Equals("WinUSB",StringComparison.OrdinalIgnoreCase)) return "WinUSB";
        if(service.Equals("usbser",StringComparison.OrdinalIgnoreCase) &&
            Registry.GetValue(Params,"PortName",null) is string name &&
            SerialPort.GetPortNames().Contains(name,StringComparer.OrdinalIgnoreCase)) return name;
        throw new IOException("No active usbser or WinUSB binding for this panel. Check Device Manager.");
    }

    public Link(string selected)
    {
        if(Detect()!=selected) throw new IOException("USB binding changed. Click Refresh.");
        try
        {
            if(selected!="WinUSB")
            {
                serial=new SerialPort(selected,115200){Handshake=Handshake.RequestToSend,WriteTimeout=2500,DtrEnable=true};
                serial.Open();
                return;
            }
            string path=FindPath();
            file=CreateFileW(path,0xC0000000,3,IntPtr.Zero,3,0x40000080,IntPtr.Zero);
            Check(!file.IsInvalid,"Opening TURZX");
            Check(WinUsb_Initialize(file,out control),"WinUSB initialization");
            Check(WinUsb_GetAssociatedInterface(control,0,out data),"Opening CDC data interface");
            byte[] descriptor=new byte[9];
            Check(WinUsb_QueryInterfaceSettings(data,0,descriptor),"Interface descriptor");
            bool found=false;
            for(byte i=0;i<descriptor[4];i++)
            {
                Check(WinUsb_QueryPipe(data,0,i,out Pipe pipe),"Pipe descriptor");
                found|=UsbRules.Accept(descriptor[2],descriptor[5],pipe.Type,pipe.Address,pipe.MaxPacket);
            }
            if(!found) throw new IOException("Expected interface 1, bulk OUT 02, 64-byte packets. No pixels sent.");
            uint timeout=4000;
            Check(WinUsb_SetPipePolicy(data,2,3,4,ref timeout),"Setting write timeout");
            // Match the Windows serial session: CDC SET_LINE_CODING and DTR/RTS.
            Request(0x20,0,[0,194,1,0,0,0,8]);
            Request(0x22,3,[]);
        }
        catch{Dispose();throw;}
    }

    static string FindPath()
    {
        foreach(string key in new[]{"DeviceInterfaceGUIDs","DeviceInterfaceGUID"})
        {
            object? value=Registry.GetValue(Params,key,null);
            string[] entries=value switch {string[] a=>a,string s=>[s],_=>[]};
            foreach(string entry in entries)
            {
                if(!Guid.TryParse(entry,out var id)) continue;
                if(CM_Get_Device_Interface_List_SizeW(out uint count,ref id,Id,0)!=0 || count<2) continue;
                char[] buffer=new char[count];
                if(CM_Get_Device_Interface_ListW(ref id,Id,buffer,count,0)!=0) continue;
                foreach(string path in new string(buffer).Split('\0'))
                    if(UsbRules.Matches(path)) return path;
            }
        }
        throw new IOException("No registered WinUSB interface path for this panel. Check the binding or restore USB Serial Device.");
    }
    static void Check(bool ok,string stage)
    {
        if(ok) return;
        int err=Marshal.GetLastWin32Error();
        throw new IOException($"{stage} ({err}): {new Win32Exception(err).Message}");
    }
    void Request(byte code,ushort value,byte[] bytes)
    {
        Setup setup=new(){Type=0x21,Request=code,Value=value,Length=(ushort)bytes.Length};
        Check(WinUsb_ControlTransfer(control,setup,bytes,(uint)bytes.Length,out uint done,IntPtr.Zero),$"CDC request {code:X2}");
        if(done!=bytes.Length) throw new IOException("Incomplete CDC setup.");
    }
    public unsafe void Write(byte[] bytes,int offset,int length)
    {
        if(serial!=null){serial.Write(bytes,offset,length);return;}
        Span<byte> slice=bytes.AsSpan(offset,length);
        fixed(byte* p=slice)
        {
            Check(WinUsb_WritePipe(data,2,(IntPtr)p,(uint)length,out uint sent,IntPtr.Zero),"Bulk OUT 02");
            if(sent!=length) throw new IOException("Short USB write. Reconnect the display before retrying.");
        }
    }
    // Queue only pixel payloads within one frame. Keep buffers and OVERLAPPED alive until drained.
    public (double totalMs,int count,double maxMs) WriteQueued(byte[] bytes,int size,int depth)
    {
        if(!Direct) throw new InvalidOperationException("WinUSB required.");
        double total=0,max=0; int count=0;
        var pin=GCHandle.Alloc(bytes,GCHandleType.Pinned);
        var pending=new System.Collections.Generic.Queue<(IntPtr ov,System.Threading.EventWaitHandle ev,int length,long start)>();
        void Complete()
        {
            var item=pending.Dequeue();
            try
            {
                Check(WinUsb_GetOverlappedResult(data,item.ov,out uint sent,true),"Queued bulk completion");
                if(sent!=item.length) throw new IOException("Short queued USB write. Reconnect panel.");
                double ms=System.Diagnostics.Stopwatch.GetElapsedTime(item.start).TotalMilliseconds;
                total+=ms; max=Math.Max(max,ms); count++;
            }
            finally { Marshal.FreeHGlobal(item.ov); item.ev.Dispose(); }
        }
        try
        {
            for(int offset=0;offset<bytes.Length;offset+=size)
            {
                if(pending.Count>=depth) Complete();
                int length=Math.Min(size,bytes.Length-offset);
                var ev=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset);
                IntPtr ov=Marshal.AllocHGlobal(Marshal.SizeOf<Overlapped>());
                Marshal.StructureToPtr(new Overlapped{Event=ev.SafeWaitHandle.DangerousGetHandle()},ov,false);
                long start=System.Diagnostics.Stopwatch.GetTimestamp();
                bool ok=WinUsb_WritePipeAsync(data,2,IntPtr.Add(pin.AddrOfPinnedObject(),offset),(uint)length,IntPtr.Zero,ov);
                int error=Marshal.GetLastWin32Error();
                if(!ok && error!=997)
                {
                    Marshal.FreeHGlobal(ov); ev.Dispose();
                    throw new IOException($"Queued bulk submission ({error}): {new Win32Exception(error).Message}");
                }
                pending.Enqueue((ov,ev,length,start));
            }
            while(pending.Count>0) Complete();
            return (total,count,max);
        }
        catch
        {
            WinUsb_AbortPipe(data,2);
            while(pending.Count>0) { try { Complete(); } catch { } }
            throw;
        }
        finally { pin.Free(); }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Overlapped { public IntPtr Internal,InternalHigh; public uint Offset,OffsetHigh; public IntPtr Event; }
    [DllImport(W,EntryPoint="WinUsb_WritePipe",SetLastError=true)] static extern bool WinUsb_WritePipeAsync(IntPtr h,byte pipe,IntPtr bytes,uint length,IntPtr done,IntPtr ov);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_GetOverlappedResult(IntPtr h,IntPtr ov,out uint done,bool wait);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_AbortPipe(IntPtr h,byte pipe);
    public void Flush()=>serial?.BaseStream.Flush();
    public void Dispose()
    {
        if(data!=IntPtr.Zero) WinUsb_Free(data);
        if(control!=IntPtr.Zero) WinUsb_Free(control);
        data=control=IntPtr.Zero;
        file?.Dispose();
        serial?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Setup{public byte Type,Request; public ushort Value,Index,Length;}
    [StructLayout(LayoutKind.Sequential)]
    struct Pipe{public int Type; public byte Address; public ushort MaxPacket; public byte Interval;}
    const string C="cfgmgr32.dll",W="winusb.dll";
    [DllImport(C,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Locate_DevNodeW(out uint node,string id,uint flags);
    [DllImport(C,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Get_Device_Interface_List_SizeW(out uint size,ref Guid guid,string id,uint flags);
    [DllImport(C,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint CM_Get_Device_Interface_ListW(ref Guid guid,string id,[Out] char[] buffer,uint size,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true,SetLastError=true)] static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_Initialize(SafeFileHandle file,out IntPtr handle);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_GetAssociatedInterface(IntPtr h,byte index,out IntPtr other);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_QueryInterfaceSettings(IntPtr h,byte alt,[Out] byte[] desc);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_QueryPipe(IntPtr h,byte alt,byte index,out Pipe pipe);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_SetPipePolicy(IntPtr h,byte pipe,uint policy,uint size,ref uint value);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_ControlTransfer(IntPtr h,Setup setup,byte[] buffer,uint length,out uint done,IntPtr ov);
    [DllImport(W,SetLastError=true)] static extern bool WinUsb_WritePipe(IntPtr h,byte pipe,IntPtr bytes,uint length,out uint done,IntPtr ov);
    [DllImport(W)] static extern bool WinUsb_Free(IntPtr h);
}
