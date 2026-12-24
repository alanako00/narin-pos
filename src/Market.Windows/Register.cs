using System.Text.Json;
using System.Windows.Threading;

namespace Market.Windows;

internal sealed partial class Register : Window
{
    readonly IStore store;
    readonly DesktopSession session;
    readonly string config;
    readonly string[] languages=["English","العربية","کوردی"];
    int language,printer;
    bool automatic;
    string page="Checkout";
    string storeName="";
    bool signedIn;
    Staff User=>session.RequireUser();
    string Id=>User.Id;
    sealed record Settings(int Language,int Printer,bool Automatic);

    public Register(IStore database,string folder)
    {
        store=database;
        session=new(store);
        config=Path.Combine(folder,"windows.json");
        using var reader=new StreamReader(typeof(Register).Assembly.GetManifestResourceStream("strings.txt")!);
        while(reader.ReadLine() is string line)
        {
            var cells=line.Split('|');
            if(cells.Length==3) words[cells[0]]=cells;
        }
        try
        {
            if(File.Exists(config)&&JsonSerializer.Deserialize<Settings>(File.ReadAllText(config)) is { } pref)
            {
                language=Math.Clamp(pref.Language,0,2);
                printer=Math.Clamp(pref.Printer,0,3);
                automatic=pref.Automatic;
            }
        }
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){}
        Title="Narin POS Desktop";
        WindowState=WindowState.Maximized;
        MinWidth=800;MinHeight=540;Width=1200;Height=760;
        FontFamily=new FontFamily("Segoe UI");FontSize=14;Background=Surface;
        Closing+=(_,e)=>{if(cart.Count>0&&!Confirm(T("Clear all items from this sale?")))e.Cancel=true;};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.F11){e.Handled=true;FullScreen();return;}
            if(!signedIn||page!="Checkout")return;
            if(e.Key==Key.F2){e.Handled=true;FocusSearch();}
            if(e.Key==Key.F4){e.Handled=true;if(!e.IsRepeat)Guard(Charge);}
        };
        PreviewTextInput+=(_,e)=>{
            if(!signedIn||page!="Checkout"||search==null||search.IsKeyboardFocusWithin||quantityEditor?.IsKeyboardFocusWithin==true||
                Keyboard.Modifiers.HasFlag(ModifierKeys.Control)||e.Text.Length==0||char.IsControl(e.Text[0]))return;
            FocusSearch();
            search.SelectedText=e.Text;
            search.CaretIndex=search.Text.Length;
            e.Handled=true;
        };
        var timer=new DispatcherTimer(TimeSpan.FromMinutes(1),DispatcherPriority.Background,
            (_,_)=>{if(signedIn)Guard(()=>session.RequireUser());},Dispatcher);
        timer.Start();
        LoginPage();
    }

    void SavePreferences()
    {
        File.WriteAllText(config+".tmp",JsonSerializer.Serialize(new Settings(language,printer,automatic)));
        File.Move(config+".tmp",config,true);
    }
    void FullScreen()
    {
        var enter=WindowStyle!=WindowStyle.None;
        WindowState=WindowState.Normal;
        WindowStyle=enter?WindowStyle.None:WindowStyle.SingleBorderWindow;
        ResizeMode=enter?ResizeMode.NoResize:ResizeMode.CanResize;
        WindowState=WindowState.Maximized;
    }
    ComboBox LanguageMenu()
    {
        var menu=Choice(languages,language,112);
        menu.SelectionChanged+=(_,_)=>Guard(()=>{
            if(menu.SelectedIndex<0)return;
            language=menu.SelectedIndex;
            SavePreferences();
            if(signedIn)Navigate(page);else LoginPage();
        });
        return menu;
    }
    static JsonElement Data(object input)=>JsonSerializer.SerializeToElement(input);
    void LoginPage()
    {
        signedIn=false;
        quantityEditor=null;commitQuantityEditor=null;
        foreach(var window in OwnedWindows.OfType<Window>().ToList())window.Close();
        cart.Clear();catalog.Clear();search=null;pending=null;
        FlowDirection=language==0?FlowDirection.LeftToRight:FlowDirection.RightToLeft;
        storeName=store.StoreName()??"";
        var first=storeName.Length==0;
        var name=Input();var account=Input();var pass=Password();
        var samples=Tick("Include 12 sample products");
        var form=Stack(Text(T(first?"Set up your store":"Welcome back"),25,Ink,true));
        if(first)form.Children.Add(Field("Store name",name));
        Add(form,Field("Username",account),Field("Password",pass));
        if(first)form.Children.Add(samples);
        else form.Children.Add(Btn("Recover owner account",Recover));
        var sign=Btn(first?"Create store":"Sign in",()=>{
            if(first)session.Handle("setup",Data(new Setup(name.Text,account.Text,pass.Password,samples.IsChecked==true)));
            else session.Handle("login",Data(new Login(account.Text,pass.Password)));
            pass.Clear();
            storeName=store.StoreName()!;
            signedIn=true;
            Navigate("Checkout");
        },true);
        sign.IsDefault=true;
        form.Children.Add(sign);
        var card=Box(form,null,30);card.MaxWidth=440;card.VerticalAlignment=VerticalAlignment.Center;
        var logo=new Image{Source=new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/narin.png")),
            Width=68,Height=68,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(5)};
        var intro=Stack(logo,Text("Narin POS",42,Green,true),Text(first?T("Your shop, offline."):storeName,27,Ink,true),
            Text(T("Everything stays on this computer."),16,Muted));
        intro.VerticalAlignment=VerticalAlignment.Center;
        var menu=LanguageMenu();menu.HorizontalAlignment=HorizontalAlignment.Right;
        Content=Split(Box(intro,Pale,46),Area(Scroll(card),menu));
        Dispatcher.InvokeAsync(()=>{(first?name:account).Focus();},DispatcherPriority.Input);
    }

    void Recover()
    {
        var name=Input();var code=Input();var pass=Password();
        if(Form("Recover owner account",Stack(Field("Username",name),Field("Recovery code",code),Field("New password",pass)),
          ()=>session.Handle("recover",Data(new Reset(name.Text,pass.Password,code.Text.Trim())))))
            Say(T("Password updated. Sign in again."));
    }
    void Logout()
    {
        if(cart.Count>0&&!Confirm(T("Discard the current sale and sign out?")))return;
        try{session.Handle("logout");}finally{LoginPage();}
    }
    void Navigate(string target)
    {
        if(commitQuantityEditor?.Invoke()==false)return;
        var user=User;
        FlowDirection=language==0?FlowDirection.LeftToRight:FlowDirection.RightToLeft;
        var pages=new List<string>{"Checkout","Receipts","Shifts"};
        if(user.Manager)pages.AddRange(["Inventory","Orders","Movements","Suppliers","Reports"]);
        if(user.Owner)pages.AddRange(["Team","Audit","Backups"]);
        if(!pages.Contains(target))throw new UnauthorizedAccessException();
        page=target;
        var nav=Stack(Text("Narin POS",23,Green,true),Text(storeName,14,Muted,true));
        foreach(var p in pages)
        {
            var link=Btn(p,()=>Navigate(p),p==page);
            link.HorizontalContentAlignment=HorizontalAlignment.Left;
            nav.Children.Add(link);
        }
        var profile=Stack(Text(user.Name+"  ·  "+T(Role(user)),13,Muted,true),
            Btn("Change password",()=>ChangePassword(user)),Btn("Sign out",Logout));
        var sidebar=Box(Scroll(Stack(nav,profile)),null,10);sidebar.Width=196;
        var heading=Area(Text(T(page),24,Ink,true),side:Row(Text(T("Local mode"),13,Green,true),
            LanguageMenu(),Btn("Full screen",FullScreen)),dock:Dock.Right);
        UIElement content=page switch{
            "Checkout"=>Checkout(),"Receipts"=>History(),"Shifts"=>Shifts(),"Inventory"=>Inventory(),
            "Orders"=>Orders(),"Movements"=>Movements(),"Suppliers"=>Suppliers(),"Reports"=>Reports(),
            "Team"=>Team(),"Audit"=>Audit(),"Backups"=>Backups(),_=>throw new InvalidOperationException()
        };
        Content=Area(Area(content,Box(heading,null,8)),side:sidebar);
    }
    static string Role(Staff user)=>user.Owner?"Owner":user.Manager?"Manager":"Cashier";
}
