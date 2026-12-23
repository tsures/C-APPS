using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

sealed class Settings
{
    public int Theme {get;set;}
    public int Accent {get;set;}
    public int Seconds {get;set;}=12;
    public bool Flip {get;set;}=true;
    public bool Rotate {get;set;}=true;
    public bool ByMemory {get;set;}
    public int[] Slots {get;set;}=[0,1,2,3];
    public int[] Order {get;set;}=[0,1,2,3,4];
    public bool[] Enabled {get;set;}=[true,true,true,true,true];
    public bool Valid()=>Theme is >=0 and <3 && Accent is >=0 and <5 && Seconds is >=5 and <=120
        && Slots?.Length==4 && Slots.All(i=>i>=0&&i<6) && Order?.Length==5 &&
        Order.Order().SequenceEqual(Enumerable.Range(0,5)) && Enabled?.Length==5 && Enabled.Any(x=>x);
}
static class Dashboard
{
    public static string[] Pages=["Overview","Processor","Memory","Network","Processes"];
    public static byte[] Draw(Metrics m,Settings s,int page)
    {
        using var bmp=new Bitmap(480,320,PixelFormat.Format32bppRgb);
        using var g=Graphics.FromImage(bmp);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        bool hud=s.Theme==0;
        Color C(string hex)=>ColorTranslator.FromHtml("#"+hex);
        var bg=C(new[]{"06101D","131517","160F26"}[s.Theme]);
        var panel=C(new[]{"0C1D30","202326","251A3D"}[s.Theme]);
        var grid=C(new[]{"1C3A50","33373B","403059"}[s.Theme]);
        var a=C(new[]{new[]{"35E8FF","A4DBC8","C198FF"}[s.Theme],"35E8FF","59F2AE","FFB653","FF87C8"}[s.Accent]);
        var b=C(new[]{"A995FF","C6CCD3","56E4D5"}[s.Theme]);
        var white=C("F4F9FF");var muted=C("A2B6CD");
        g.Clear(bg);
        void Box(int x,int y,int w,int h,Color color){
            using var brush=new SolidBrush(color);g.FillRectangle(brush,x,y,w,h);
        }
        void Text(string text,int x,int y,int size,Color color,int width,bool right=false,bool bold=false){
            using var f=new Font(hud&&!bold?"Consolas":"Segoe UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush=new SolidBrush(color);
            using var fmt=new StringFormat{Alignment=right?StringAlignment.Far:StringAlignment.Near,FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter};
            g.DrawString(text,f,brush,new RectangleF(x,y,width,size*1.65f),fmt);
        }
        void Chart(int id,int x,int y,int w,int h,Color color){
            var data=m.History[id];
            double max=id switch{0 or 1=>100,5=>m.Capacity,_=>Math.Max(.001,data.Max()*1.12)};
            if(hud){
                for(int i=1;i<=3;i++)Box(x,y+h*i/4,w,1,grid);
                for(int i=1;i<8;i++)Box(x+w*i/8,y,1,h,grid);
            }
            PointF[] pts=data.Select((v,i)=>new PointF(x+w*i/59f,y+h-(float)(h*Math.Clamp(v/max,0,1)))).ToArray();
            using var fill=new LinearGradientBrush(new Rectangle(x,y,w,h+1),Color.FromArgb(100,color),Color.FromArgb(5,color),90f);
            g.FillPolygon(fill,pts.Append(new PointF(x+w,y+h)).Append(new PointF(x,y+h)).ToArray());
            using var pen=new Pen(color,2){LineJoin=LineJoin.Round};
            g.DrawLines(pen,pts);Box(x+w-2,(int)pts[^1].Y-2,5,5,color);
        }
        Box(16,18,5,20,a);
        Text(Pages[page].ToUpperInvariant(),29,12,21,white,280,false,true);
        Text(DateTime.Now.ToString("HH:mm:ss"),330,15,18,a,134,true);
        if(hud) for(int i=0;i<9;i++) Box(265+i*7,22,3,10,grid);
        if(page==0){
            for(int j=0;j<4;j++){
                int id=s.Slots[j],x=16+228*(j%2),y=54+120*(j/2);
                var color=j is 0 or 3?a:b;
                Box(x,y,220,112,panel);
                if(hud)Box(x,y,24,2,color);
                Text(Metrics.Names[id].ToUpperInvariant(),x+10,y+7,14,muted,198);
                Text(m.Read(id),x+8,y+23,26,white,205,false,true);
                Chart(id,x+12,y+66,194,35,color);
            }
        } else if(page is 1 or 2){
            int id=page-1;
            Box(16,54,448,232,panel);
            using var track=new Pen(grid,9);using var arc=new Pen(a,9);
            g.DrawArc(track,39,75,124,124,135,270);
            g.DrawArc(arc,39,75,124,124,135,(float)(2.7*m.Values[id]));
            Text(m.Read(id),42,114,31,white,118,true,true);
            Text(id==0?"SYSTEM LOAD":"IN USE",49,162,13,a,110);
            Chart(id,194,86,249,105,a);
            Text("60 S",191,201,13,muted,80);Text("NOW",360,201,13,muted,86,true);
            Box(32,230,416,1,grid);
            Text(id==0?$"{Environment.ProcessorCount} LOGICAL CPUs":$"{m.Read(5)} / {m.Capacity:F1} GiB",30,246,16,white,240);
            Text($"PEAK  {m.History[id].Max():F0}%",280,246,16,a,166,true);
        } else if(page==3){
            for(int j=0;j<2;j++){
                int y=54+j*120,id=j+2;
                Box(16,y,448,112,panel);
                Text(j==0?"DOWNLOAD":"UPLOAD",28,y+11,15,muted,160);
                Text(m.Read(id),26,y+34,22,white,172,false,true);
                Text("Peak "+m.Format(id,m.History[id].Max()),28,y+77,13,muted,160);
                Chart(id,201,y+16,242,79,j==0?a:b);
            }
        } else {
            Text("PROCESS",19,55,14,muted,225);
            Text("CPU %",244,55,14,s.ByMemory?muted:a,88,true);
            Text("RAM MiB",337,55,14,s.ByMemory?a:muted,120,true);
            int j=0;
            foreach(var row in m.Rows.OrderByDescending(r=>s.ByMemory?r.Mb:r.Cpu).ThenByDescending(r=>r.Mb).Take(6)){
                int y=78+j++*35;
                Box(16,y,448,32,panel);
                Box(16,y+30,(int)(448*(s.ByMemory?row.Mb/(1024*m.Capacity):row.Cpu/100)),2,a);
                Text(row.Name,21,y+4,16,white,219);
                Text($"{row.Cpu:F1}",244,y+5,16,s.ByMemory?white:a,88,true);
                Text($"{row.Mb:F0}",337,y+5,16,s.ByMemory?a:white,120,true);
            }
        }
        Text("PULSE   /   "+(page==4?m.Read(4)+" PROCESSES":"LIVE SYSTEM"),15,296,13,muted,300);
        int k=0;foreach(int id in s.Order.Where(i=>s.Enabled[i])) Box(464-22*s.Enabled.Count(x=>x)+22*k++,302,17,4,page==id?a:grid);
        g.Flush();
        var dataBits=bmp.LockBits(new Rectangle(0,0,480,320),ImageLockMode.ReadOnly,bmp.PixelFormat);
        var pixels=new byte[480*320*4];
        try{Marshal.Copy(dataBits.Scan0,pixels,0,pixels.Length);}finally{bmp.UnlockBits(dataBits);}
        return pixels;
    }
}
