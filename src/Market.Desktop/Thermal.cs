using System.Diagnostics;
using System.Runtime.InteropServices;
using Market.Core;

namespace Market.Desktop;

// Only raster pixels cross the UI boundary. Frame each stripe here, never
// accept free-form printer commands or a user-provided command line.
internal static class Thermal
{
    internal static byte[] Frame(int width,byte[] bitmap)
    {
        int stride=width/8;
        if (width is not (384 or 576) || bitmap.Length==0 || bitmap.Length%stride!=0 || bitmap.Length/stride>24000)
            throw new StoreError("Invalid receipt image.");
        using var output=new MemoryStream();
        output.Write([27,64]);
        for(int at=0;at<bitmap.Length;)
        {
            var rows=Math.Min(128,(bitmap.Length-at)/stride);
            output.Write([29,118,48,0,(byte)stride,0,(byte)rows,0]);
            output.Write(bitmap,at,rows*stride);
            at+=rows*stride;
        }
        output.Write([10,10,10,10]);
        return output.ToArray();
    }

    internal static void Print(int width,byte[] bitmap)
    {
        var data=Frame(width,bitmap);
        try
        {
            if (OperatingSystem.IsWindows()) WindowsQueue(data);
            else
            {
                var options=new ProcessStartInfo("/usr/bin/lp","-o raw -t NarinPOS")
                    { UseShellExecute=false, RedirectStandardInput=true, CreateNoWindow=true };
                using var job=Process.Start(options) ?? throw new IOException();
                using(var input=job.StandardInput.BaseStream) input.Write(data);
                if (!job.WaitForExit(15000)) { job.Kill();throw new IOException(); }
                if (job.ExitCode!=0) throw new IOException();
            }
        }
        catch (Exception) { throw new StoreError("Check the default printer before reprinting."); }
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Document { public string Name; public string? File; public string Format; }

    const string Spool="winspool.drv";
    [DllImport(Spool,CharSet=CharSet.Unicode)]
    static extern bool GetDefaultPrinter(System.Text.StringBuilder name,ref int size);
    [DllImport(Spool,CharSet=CharSet.Unicode)]
    static extern bool OpenPrinter(string name,out IntPtr handle,IntPtr options);
    [DllImport(Spool,CharSet=CharSet.Unicode)]
    static extern int StartDocPrinter(IntPtr handle,int level,ref Document doc);
    [DllImport(Spool)] static extern bool WritePrinter(IntPtr handle,byte[] data,int size,out int written);
    [DllImport(Spool)] static extern bool EndDocPrinter(IntPtr handle);
    [DllImport(Spool)] static extern bool AbortPrinter(IntPtr handle);
    [DllImport(Spool)] static extern bool ClosePrinter(IntPtr handle);

    internal static void OpenDrawer(string printer)
    {
        if(!OperatingSystem.IsWindows()||string.IsNullOrWhiteSpace(printer))throw new StoreError("Choose a compatible cash drawer printer.");
        try{WindowsQueue([27,112,0,25,250],printer,"Narin cash drawer");}
        catch(Exception){throw new StoreError("Cash drawer command failed. Check the selected printer.");}
    }

    static void WindowsQueue(byte[] data,string? printer=null,string jobName="Narin POS receipt")
    {
        var size=1024;
        var name=new System.Text.StringBuilder(size);
        if(printer==null)
        {
            if(!GetDefaultPrinter(name,ref size))throw new IOException();
            printer=name.ToString();
        }
        if (!OpenPrinter(printer,out var handle,IntPtr.Zero))
            throw new IOException();
        try
        {
            var doc=new Document{Name=jobName,Format="RAW"};
            if (StartDocPrinter(handle,1,ref doc)==0) throw new IOException();
            if (!WritePrinter(handle,data,data.Length,out var written) || written!=data.Length)
            {
                AbortPrinter(handle);
                throw new IOException();
            }
            if (!EndDocPrinter(handle)) throw new IOException();
        }
        finally { ClosePrinter(handle); }
    }
}
