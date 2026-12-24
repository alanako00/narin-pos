using System.Windows;
using Market.Core;

namespace Market.Windows;

public partial class NativeApp : Application
{
    FileStream? lease;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var restore = e.Args.FirstOrDefault()=="--restore";
        try
        {
            if (restore)
            {
                if (e.Args.Length!=3) { Shutdown(2);return; }
                Shop.Restore(Path.GetFullPath(e.Args[1]),Path.GetFullPath(e.Args[2]));
                Shutdown(0);
                return;
            }
            string folder=Path.GetFullPath(Environment.GetEnvironmentVariable("NARIN_DATA") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NarinPOS"));
            Directory.CreateDirectory(folder);
            lease=File.Open(Path.Combine(folder,"register.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            MainWindow=new Register(new Shop(folder),folder);
            MainWindow.Show();
        }
        catch (Exception ex)
        {
            if (!restore)
                MessageBox.Show((lease==null?"Close other registers and check folder access.":"Check the store and backups.")+
                    "\n"+ex.Message,"Narin POS",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        lease?.Dispose();
        base.OnExit(e);
    }
}
