using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace Market.Windows;

internal sealed partial class Register
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool GetVolumeInformation(string root,IntPtr volumeName,uint nameSize,out uint serial,
        out uint maxComponent,out uint flags,IntPtr filesystem,uint filesystemSize);
    static uint RemovableSerial(string folder)
    {
        var root=Path.GetPathRoot(Path.GetFullPath(folder))!;
        var drive=new DriveInfo(root);
        if(drive.DriveType!=DriveType.Removable||!drive.IsReady||!Directory.Exists(folder)||
            !GetVolumeInformation(root,IntPtr.Zero,0,out uint serial,out _,out _,IntPtr.Zero,0))
            throw new StoreError("Connect the configured USB drive.");
        return serial;
    }
    TextBlock? usbStatusLabel;
    string? completedUsbHour;
    async Task RunUsbBackup()
    {
        if(usbBusy||usbFolder==null)return;
        usbBusy=true;
        var folder=usbFolder;uint serial=usbSerial;
        try
        {
            var result=await Task.Run(()=>{
                if(RemovableSerial(folder)!=serial)throw new StoreError("Connect the configured USB drive.");
                var hour=DateTime.Now.ToString("yyyy-MM-dd-HH",Inv);
                var key=folder+"|"+serial+"|"+hour;
                if(completedUsbHour==key)return (Path:(string?)null,Key:key);
                return (Path:(string?)store.AutomaticBackup(folder),Key:key);
            });
            completedUsbHour=result.Key;
            if(result.Path!=null)usbStatus=T("Verified backup saved to")+"\n"+result.Path;
        }
        catch(Exception e){usbStatus=T("Automatic USB backup waiting")+": "+T(e.Message);}
        finally{usbBusy=false;if(usbStatusLabel!=null)usbStatusLabel.Text=usbStatus;}
    }
    UIElement UsbBackupPanel()
    {
        var destination=Text(usbFolder??T("Disabled"),14,Muted);
        usbStatusLabel=Text(usbStatus,14,Green);
        void Configure()
        {
            session.RequireOwner();
            var dialog=new OpenFolderDialog{Title=T("Choose USB backup folder")};
            if(dialog.ShowDialog(this)!=true)return;
            var folder=dialog.FolderName;
            uint serial=RemovableSerial(folder);
            usbFolder=folder;usbSerial=serial;SavePreferences();
            completedUsbHour=null;
            destination.Text=folder;_ = RunUsbBackup();
        }
        void Disable()
        {
            session.RequireOwner();
            usbFolder=null;usbSerial=0;SavePreferences();destination.Text=T("Disabled");
        }
        return Stack(Text(T("Automatic USB backup"),18,Ink,true),destination,
            Text(T("Hourly verified backups while the configured USB drive is connected."),13,Muted),
            Row(Btn("Choose USB backup folder",Configure,true),Btn("Disable",Disable)),usbStatusLabel);
    }
}
