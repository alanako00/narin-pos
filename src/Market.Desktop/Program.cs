using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Market.Core;
using Photino.NET;

namespace Market.Desktop;

internal static class Program
{
    static string StoreFolder() => Path.GetFullPath(Environment.GetEnvironmentVariable("NARIN_DATA") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NarinPOS"));

    [STAThread]
    static int Main(string[] args)
    {
        if (args.FirstOrDefault()=="--restore")
        {
            if (args.Length!=3) return 2;
            try
            {
                Shop.Restore(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]));
                Console.WriteLine("Backup verified and restored.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message);return 1; }
        }
        if (!OperatingSystem.IsLinux() || !Environment.Is64BitProcess) return 1;
        var window = new PhotinoWindow().SetTitle("Narin POS").SetLogVerbosity(0)
            .SetUseOsDefaultSize(false).SetSize(1200,760).SetMinSize(780,540).SetResizable(true)
            .SetContextMenuEnabled(false).SetDevToolsEnabled(false).SetGrantBrowserPermissions(false)
            .SetNotificationsEnabled(false).SetWebSecurityEnabled(true).SetFileSystemAccessEnabled(false);
        window.SetIconFile(Path.Combine(AppContext.BaseDirectory,"narin.png"));
        var folder = StoreFolder();
        FileStream? lease = null;
        try
        {
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            lease = File.Open(Path.Combine(folder,"register.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            window.SetTemporaryFilesPath(Path.Combine(folder,"webview"));
            var host = new DesktopHost(window,new DesktopSession(new Shop(folder)),folder);
            host.Run();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            var reason = lease == null ? "The register may already be open. Check folder access and close other copies."
                : "Unable to open the store. Check the database and your backups.";
            window.LoadRawString("<h2>Narin POS</h2><p>"+reason+"</p><p>"+WebUtility.HtmlEncode(ex.Message)+"</p>").WaitForClose();
            return 1;
        }
        finally { lease?.Dispose(); }
    }
}

internal sealed class DesktopHost(PhotinoWindow window, DesktopSession session, string folder)
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    readonly string settings = Path.Combine(folder,"desktop.json");
    record Preferences(string Language="en", string Print="no", string Printer="dialog");
    record Request(string Key,int Seq,string Path,JsonElement Data);
    bool fullscreen;
    bool cart;
    Preferences ReadPreferences()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(settings),Json) ?? new(); }
        catch (Exception e) when (e is JsonException or IOException) { return new(); }
    }

    public void Run()
    {
        using var stream=typeof(DesktopHost).Assembly.GetManifestResourceStream("desktop.html")!;
        using var reader=new StreamReader(stream);
        var html=reader.ReadToEnd().Replace("@@NONCE@@",Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)))
            .Replace("@@CONFIG@@",JsonSerializer.Serialize(new { key, prefs=ReadPreferences() },Json));
        window.RegisterWebMessageReceivedHandler((_,message)=>Receive(message))
              .RegisterWindowClosingHandler((_,_)=>cart &&
                  window.ShowMessage("Narin POS","Discard the current unpaid sale and close?",
                      PhotinoDialogButtons.YesNo,PhotinoDialogIcon.Question)!=PhotinoDialogResult.Yes)
              .LoadRawString(html).WaitForClose();
    }

    void Receive(string message)
    {
        Request? req;
        try { req=JsonSerializer.Deserialize<Request>(message,Json); }
        catch (JsonException) { return; }
        if (req?.Key!=key) return;
        object? result=null;
        string? error=null;
        bool expired=false;
        try { result=Dispatch(req.Path,req.Data); }
        catch (SessionExpiredException) { expired=true;error="Sign in"; }
        catch (StoreError ex) { error=ex.Message; }
        catch (UnauthorizedAccessException) { error="Access denied."; }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name);
            error="Check the entered values and try again.";
        }
        var payload=JsonSerializer.SerializeToUtf8Bytes(new {req.Seq,result,error,expired},Json);
        window.SendWebMessage(Convert.ToBase64String(payload));
    }

    object? Dispatch(string path, JsonElement data)
    {
        switch (path)
        {
            case "desktop/fullscreen":
                window.SetFullScreen(fullscreen=!fullscreen);
                return fullscreen;
            case "desktop/cart":
                return cart=data.GetBoolean();
            case "desktop/preferences":
                var pref=data.Deserialize<Preferences>(Json)!;
                if (pref.Language is not ("en" or "ar" or "ckb") || pref.Print is not ("yes" or "no")
                    || pref.Printer is not ("dialog" or "384" or "576")) throw new StoreError("Invalid settings.");
                File.WriteAllText(settings+".tmp",JsonSerializer.Serialize(pref,Json));
                File.Move(settings+".tmp",settings,true);
                return true;
            case "desktop/folder":
                session.RequireOwner();
                return window.ShowOpenFolder("Narin POS").FirstOrDefault();
            case "desktop/print":
                session.RequireUser();
                Thermal.Print(data.GetProperty("width").GetInt32(),data.GetProperty("bitmap").GetBytesFromBase64());
                return true;
            case "desktop/custom-excel":
                var input=data.Deserialize<ReportRequest>(Json)??throw new StoreError("Invalid input.");
                return Save(session.CustomExcel(input),input.From,"xlsx");
            case "desktop/excel":
                var period=data.GetString()!;
                return Save(session.Excel(period),period,"xlsx");
            case "desktop/catalog-template":
                if(!session.RequireUser().Manager)throw new UnauthorizedAccessException();
                return Save(CatalogExcel.Template(),"products","xlsx");
            case "desktop/pdf":
                if (!session.RequireUser().Manager) throw new UnauthorizedAccessException();
                var bytes=data.GetProperty("content").GetBytesFromBase64();
                if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw new StoreError("Invalid PDF.");
                return Save(bytes,data.GetProperty("period").GetString()!,"pdf");
            default:
                return session.Handle(path,data);
        }
    }

    bool Save(byte[] bytes,string period,string extension)
    {
        if (period!="products"&&(period.Length>10 || period.Any(c=>!char.IsAsciiDigit(c)&&c!='-'))) throw new StoreError("Invalid period.");
        var name=$"Narin-{period}.{extension}";
        var path=window.ShowSaveFile("Narin POS",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),name),
            [(extension.ToUpperInvariant(),["*."+extension])]);
        if (string.IsNullOrEmpty(path)) return false;
        if (!path.EndsWith("."+extension,StringComparison.OrdinalIgnoreCase)) path+="."+extension;
        if (File.Exists(path) && window.ShowMessage("Narin POS","Replace "+Path.GetFileName(path)+"?",
            PhotinoDialogButtons.YesNo,PhotinoDialogIcon.Question)!=PhotinoDialogResult.Yes) return false;
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temp,bytes);File.Move(temp,path,true); }
        finally { File.Delete(temp); }
        return true;
    }
}
