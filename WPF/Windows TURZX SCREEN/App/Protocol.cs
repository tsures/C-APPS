using System;
internal static class Protocol
{
    internal static byte[] Command(int opcode,int x=0,int y=0,int right=0,int bottom=0)
    {
        ulong bits=((ulong)(uint)x<<30)|((ulong)(uint)y<<20)|((ulong)(uint)right<<10)|(uint)bottom;
        return [(byte)(bits>>32),(byte)(bits>>24),(byte)(bits>>16),(byte)(bits>>8),(byte)bits,(byte)opcode];
    }
    internal static byte[] Orientation(int mode,int width,int height)
    {
        byte[] bytes=new byte[16];
        bytes[5]=121;
        bytes[6]=(byte)(100+mode);
        bytes[7]=(byte)(width>>8);
        bytes[8]=(byte)width;
        bytes[9]=(byte)(height>>8);
        bytes[10]=(byte)height;
        return bytes;
    }
    internal static void Pack(byte[] bgra,byte[] result)
    {
        for(int i=0,j=0;i<bgra.Length;i+=4)
        {
            int value=((bgra[i+2]&248)<<8)|((bgra[i+1]&252)<<3)|(bgra[i]>>3);
            result[j++]=(byte)value;
            result[j++]=(byte)(value>>8);
        }
    }
    // A single rectangle avoids sending a command for every changed scanline.
    internal static (int left,int top,int right,int bottom) Changes(byte[] previous,byte[] current,int width,int height)
    {
        int l=width,t=height,r=-1,b=-1;
        for(int y=0;y<height;y++)
        {
            int start=y*width*2;
            if(previous.AsSpan(start,width*2).SequenceEqual(current.AsSpan(start,width*2))) continue;
            t=Math.Min(t,y);
            b=y;
            for(int x=0;x<width;x++)
            {
                int i=start+2*x;
                if(previous[i]==current[i] && previous[i+1]==current[i+1]) continue;
                l=Math.Min(l,x);
                r=Math.Max(r,x);
            }
        }
        return (l,t,r,b);
    }
}
