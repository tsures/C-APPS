using System;
static void Check(bool ok){if(!ok)throw new Exception("Protocol mismatch");}
var rand=new Random(42);
for(int i=0;i<10000;i++){
    int x=rand.Next(480),y=rand.Next(320),r=rand.Next(x,480),b=rand.Next(y,320);
    byte[] cmd=Protocol.Command(197,x,y,r,b);
    Check(cmd.AsSpan().SequenceEqual(new byte[]{(byte)(x>>2),(byte)((x&3)*64+(y>>4)),(byte)((y&15)*16+(r>>6)),(byte)((r&63)*4+(b>>8)),(byte)b,197}));
}
Check(Convert.ToHexString(Protocol.Orientation(2,480,320))=="0000000000796601E001400000000000");
byte[] frame=new byte[6];
Protocol.Pack([0,0,255,0,0,255,0,0,255,0,0,0],frame);
Check(Convert.ToHexString(frame)=="00F8E0071F00");
byte[] old=new byte[307200],now=new byte[307200];
Check(Protocol.Changes(old,now,480,320).right<0);
now[^1]=1;
Check(Protocol.Changes(old,now,480,320)==(479,319,479,319));
now[0]=2;
Check(Protocol.Changes(old,now,480,320)==(0,0,479,319));
Console.WriteLine("PASS - 10,000 command vectors, orientation, RGB565, unchanged, single pixel and full bounds");
foreach(var (width,height) in new[]{(480,320),(320,480)})
foreach(int rows in new[]{8,16,32,64})
{
    byte[] screen=new byte[width*height*2],data=new byte[screen.Length];
    int left=0,top=0,right=0,bottom=0;
    bool pending=false;
    void Write(byte[] a,int start,int size)
    {
        if(!pending){
            Check(size==6 && a[5]==197);
            left=a[0]*4+(a[1]>>6); top=(a[1]&63)*16+(a[2]>>4);
            right=(a[2]&15)*64+(a[3]>>2); bottom=(a[3]&3)*256+a[4];
            Check(right<width && bottom<height);
        } else {
            int stride=(right-left+1)*2;
            Check(size==stride*(bottom-top+1));
            for(int y=top;y<=bottom;y++)
                Buffer.BlockCopy(a,start+(y-top)*stride,screen,2*(y*width+left),stride);
        }
        pending=!pending;
    }
    var panel=new Panel(width,height,Write);
    rand.NextBytes(data);
    Check(panel.Sweep(data,rows,()=>null,()=>false));
    Check(screen.AsSpan().SequenceEqual(data) && panel.Bytes==307200);
    Check(!panel.Sweep(data,rows,()=>null,()=>false));
    panel.Move(new(1,1));
    Check(!screen.AsSpan().SequenceEqual(data));
    for(int n=0;n<20;n++){
        for(int j=0;j<40;j++)data[rand.Next(data.Length)]^=255;
        panel.Sweep(data,rows,()=>new(rand.Next(width),rand.Next(height)),()=>false);
        panel.Move(new(width-1,height-1));
        panel.Move(null);
        Check(!pending && screen.AsSpan().SequenceEqual(data));
    }
    int calls=0;
    rand.NextBytes(data);
    panel.Sweep(data,rows,()=>null,()=>++calls>2);
    Check(!pending && calls==3);
}
Console.WriteLine("PASS - simulated panel, both orientations, four strip sizes, cursor restoration, sparse changes and cancellation");
string path=@"\\?\USB#VID_1A86&PID_5722#USB35INCHIPSV2#{12345678-1234-1234-1234-123456789abc}";
Check(UsbRules.Matches(path));
foreach(var bad in new[]{"1A86","5722","USB35INCHIPSV2"}) Check(!UsbRules.Matches(path.Replace(bad,"OTHER")));
Check(UsbRules.Accept(1,10,2,2,64));
Check(!UsbRules.Accept(0,10,2,2,64));
Check(!UsbRules.Accept(1,2,2,2,64));
Check(!UsbRules.Accept(1,10,3,2,64));
Check(!UsbRules.Accept(1,10,2,0x82,64));
Check(!UsbRules.Accept(1,10,2,2,512));
Console.WriteLine("PASS - USB interface path and endpoint allowlist");
