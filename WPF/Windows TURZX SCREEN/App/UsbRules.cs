using System;
internal static class UsbRules
{
    public static bool Matches(string path)=>path.StartsWith(@"\\?\usb#vid_1a86&pid_5722#usb35inchipsv2#{",StringComparison.OrdinalIgnoreCase);
    public static bool Accept(int number,int cls,int type,int address,int packet)=>
        number==1 && cls==10 && type==2 && address==2 && packet==64;
}
