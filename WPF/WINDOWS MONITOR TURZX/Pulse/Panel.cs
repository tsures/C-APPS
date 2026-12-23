using System;
using System.Drawing;

// Single writer. A bitmap command owns the wire until all its pixels have been sent.
internal sealed class Panel(int width,int height,Action<byte[],int,int> write)
{
    private readonly byte[] background=new byte[width*height*2];
    private readonly byte[] packet=new byte[width*height*2];
    private readonly Rectangle bounds=new(0,0,width,height);
    private Point? pointer;
    private bool initial=true;
    public long Bytes {get;private set;}
    public int Moves {get;private set;}
    private Rectangle Arrow(Point p)=>Rectangle.Intersect(bounds,new Rectangle(p.X,p.Y,13,18));

    private void Send(Rectangle area,bool overlay)
    {
        if(area.IsEmpty) return;
        int stride=area.Width*2;
        for(int y=0;y<area.Height;y++)
            Buffer.BlockCopy(background,2*((area.Y+y)*width+area.X),packet,y*stride,stride);
        if(overlay && pointer is Point p)
        {
            Rectangle clip=Rectangle.Intersect(area,Arrow(p));
            for(int y=clip.Top;y<clip.Bottom;y++)
            for(int x=clip.Left;x<clip.Right;x++)
            {
                int i=x-p.X,j=y-p.Y;
                bool Inside(int a,int b)=>a>=0 && b>=0 &&
                    ((b<=13 && a<=b && (a<=12-b/2 || a<=12 && b<=10)) ||
                     (b>=9 && b<=17 && a>=b/2-1 && a<=b/2+2));
                if(!Inside(i,j)) continue;
                bool edge=!Inside(i-1,j)||!Inside(i+1,j)||!Inside(i,j-1)||!Inside(i,j+1);
                int offset=(y-area.Y)*stride+2*(x-area.X);
                packet[offset]=packet[offset+1]=edge?(byte)0:(byte)255;
            }
        }
        byte[] header=Protocol.Command(197,area.Left,area.Top,area.Right-1,area.Bottom-1);
        write(header,0,header.Length);
        write(packet,0,stride*area.Height);
        Bytes+=stride*area.Height;
    }

    public void Move(Point? next)
    {
        if(next==pointer) return;
        if(pointer is Point old) Send(Arrow(old),false);
        pointer=next;
        if(next is Point p) Send(Arrow(p),true);
        Moves++;
    }

    public bool Sweep(byte[] frame,int rows,Func<Point?> locate,Func<bool> cancelled)
    {
        bool changed=false;
        for(int top=0;top<height;top+=rows)
        {
            if(cancelled()) return false;
            Move(locate());
            int end=Math.Min(height,top+rows);
            int l=width,r=-1,t=end,b=-1;
            for(int y=top;y<end;y++)
            {
                int offset=2*y*width;
                if(!initial && background.AsSpan(offset,width*2).SequenceEqual(frame.AsSpan(offset,width*2))) continue;
                t=Math.Min(t,y);
                b=y;
                for(int x=0;x<width;x++)
                {
                    int idx=offset+2*x;
                    if(!initial && background[idx]==frame[idx] && background[idx+1]==frame[idx+1]) continue;
                    l=Math.Min(l,x);
                    r=Math.Max(r,x);
                }
                Buffer.BlockCopy(frame,offset,background,offset,2*width);
            }
            if(r<l) continue;
            Send(Rectangle.FromLTRB(l,t,r+1,b+1),true);
            changed=true;
        }
        initial=false;
        Move(locate());
        return changed;
    }
}
