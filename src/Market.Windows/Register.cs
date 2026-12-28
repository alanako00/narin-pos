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
    BusinessSettings business=new();
    bool signedIn;
    AccessView rights = new("", [], new(), "", 0);
    bool Can(string action) => rights.Can(action);
    Button Allowed(string action,string label,Action click,bool primary=false)
    {
        var button = Btn(label,click,primary);
        if (!Can(action)) button.Visibility = Visibility.Collapsed;
        return button;
    }
    TextBlock? expiryNotice;
    Staff User=>session.RequireUser();
    string Id=>User.Id;
    string? usbFolder;
    uint usbSerial;
    string usbStatus="";
    bool usbBusy;
    string? drawerPrinter;
    sealed record Settings(int Language,int Printer,bool Automatic,string? UsbFolder=null,uint UsbSerial=0,string? DrawerPrinter=null);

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
                usbFolder=pref.UsbFolder;usbSerial=pref.UsbSerial;
                drawerPrinter=pref.DrawerPrinter;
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
            (_,_)=>{if(signedIn)Guard(()=>{session.RequireUser();UpdateExpiryNotice();});},Dispatcher);
        timer.Start();
        var usbTimer=new DispatcherTimer{Interval=TimeSpan.FromMinutes(1)};
        usbTimer.Tick+=async (_,_)=>await RunUsbBackup();
        usbTimer.Start();
        Closed+=(_,_)=>{timer.Stop();usbTimer.Stop();};
        Loaded+=async (_,_)=>await RunUsbBackup();
        LoginPage();
    }

    void SavePreferences()
    {
        File.WriteAllText(config+".tmp",JsonSerializer.Serialize(new Settings(language,printer,automatic,usbFolder,usbSerial,drawerPrinter)));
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
        cart.Clear();search=null;pending=null;activeHeld=null;heldLabel="";
        FlowDirection=language==0?FlowDirection.LeftToRight:FlowDirection.RightToLeft;
        storeName=store.StoreName()??"";
        business=store.GetBusinessSettings();
        var first=storeName.Length==0;
        var name=Input();var account=Input();var pass=Password();
        var businessDescription=Input();
        var samples=Tick("Include 12 sample products");
        var form=Stack(Text(T(first?"Set up your store":"Welcome back"),25,Ink,true));
        if(first)Add(form,Field("Business name",name),Field("Business description (optional)",businessDescription));
        Add(form,Field("Username",account),Field("Password",pass));
        if(first)form.Children.Add(samples);
        else form.Children.Add(Btn("Recover owner account",Recover));
        var sign=Btn(first?"Create store":"Sign in",()=>{
            if(first)session.Handle("setup",Data(new Setup(name.Text,account.Text,pass.Password,samples.IsChecked==true,businessDescription.Text)));
            else session.Handle("login",Data(new Login(account.Text,pass.Password)));
            pass.Clear();
            storeName=store.StoreName()!;
            signedIn=true;
            Navigate("Checkout");
        },true);
        sign.IsDefault=true;
        form.Children.Add(sign);
        var card=Box(form,null,30);card.MaxWidth=440;card.VerticalAlignment=VerticalAlignment.Center;
        var logo=new Image{Source=DecodePhoto(business.Logo)??new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/narin.png")),
            Width=68,Height=68,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(5)};
        var intro=Stack(logo,Text("Narin POS",42,Green,true),Text(first?T("Your business, offline."):storeName,27,Ink,true),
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
        rights=store.AccessFor(user.Id);
        business=rights.Project(store.GetBusinessSettings());
        storeName=business.Name;
        FlowDirection=language==0?FlowDirection.LeftToRight:FlowDirection.RightToLeft;
        var pages = new List<string>();
        if(Can("checkout")) pages.Add("Checkout");
        if(Can("dashboard")) pages.Add("Dashboard");
        pages.AddRange(["Receipts","Shifts"]);
        if(Can("customers") || Can("collect")) pages.Add("Customers");
        if(Can("debtReminders")) pages.Add("Debt reminders");
        if(Can("invoices")) pages.Add("Invoices");
        if(Can("products")) pages.Add("Inventory");
        if(Can("productVariants")) pages.Add("Product variants");
        if(Can("warrantyTracking")) pages.Add("Warranty tracking");
        if(Can("products") && business.ExpiryAlerts) pages.Add("Expiry alerts");
        if(Can("inventory")) pages.Add("Movements");
        if(Can("purchasing") || Can("settleOrders")) pages.AddRange(["Orders","Suppliers"]);
        if(Can("promotions")) pages.Add("Promotions");
        if(Can("reports")) pages.Add("Reports");
        if(Can("customReports")) pages.Add("Custom reports");
        if(user.Owner)
        {
            pages.AddRange(["Business settings","Configuration","Team","Audit","Backups","Receipt customization"]);
            if(Can("cashDrawer")) pages.Add("Cash drawer");
        }
        if(!pages.Contains(target)) target=pages[0];
        page=target;
        var navLogo=new Image{Source=DecodePhoto(business.Logo)??new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/narin.png")),
            Width=44,Height=44,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(4)};
        var nav=Stack(navLogo,Text(storeName,19,Green,true));
        if(!string.IsNullOrWhiteSpace(business.Type))nav.Children.Add(Text(business.Type,12,Muted,true));
        var expiry = business.ExpiryAlerts ? store.ExpiryCounts(Id) : null;
        foreach(var p in pages)
        {
            var link=Btn(p,()=>Navigate(p),p==page);
            if(p=="Debt reminders")
            {
                var count=store.DebtReminders(Id).Count(x=>x.Status!="Upcoming");
                if(count>0){link.Content=T(p)+" ("+count+")";link.Foreground=p==page?Brushes.White:Brushes.DarkRed;}
            }
            if(p=="Expiry alerts")
            {
                var count = expiry == null ? 0 : expiry.Expired + expiry.Expiring;
                if(count>0){link.Content=T(p)+" ("+count+")";link.Foreground=p==page?Brushes.White:Brushes.DarkRed;}
            }
            link.HorizontalContentAlignment=HorizontalAlignment.Left;
            nav.Children.Add(link);
        }
        var profile=Stack(Text(user.Name+"  ·  "+T(rights.Role),13,Muted,true),
            Btn("Change password",()=>ChangePassword(user)),Btn("Sign out",Logout));
        var sidebar=Box(Scroll(Stack(nav,profile)),null,10);sidebar.Width=196;
        expiryNotice=Text("",14,Brushes.DarkRed,true);
        var heading=Area(Stack(Text(T(page),24,Ink,true),expiryNotice),side:Row(Text(T("Local mode"),13,Green,true),
            LanguageMenu(),Btn("Full screen",FullScreen)),dock:Dock.Right);
        UIElement content=page switch{
            "Debt reminders"=>RemindersPage(),"Warranty tracking"=>WarrantiesPage(),"Product variants"=>VariantsPage(),
            "Dashboard"=>DashboardPage(),"Invoices"=>InvoicePage(),"Custom reports"=>CustomReports(),
            "Checkout"=>Checkout(),"Receipts"=>History(),"Shifts"=>Shifts(),"Inventory"=>Inventory(),"Expiry alerts"=>ExpiryAlerts(),
            "Orders"=>Orders(),"Movements"=>Movements(),"Suppliers"=>Suppliers(),"Reports"=>Reports(),
            "Customers"=>CustomersPage(),"Promotions"=>PromotionsPage(),"Cash drawer"=>DrawerPage(),"Receipt customization"=>ReceiptCustomization(),"Business settings"=>BusinessSettingsPage(),"Configuration"=>ConfigurationPage(),
            "Team"=>Team(),"Audit"=>Audit(),"Backups"=>Backups(),_=>throw new InvalidOperationException()
        };
        Content=Area(Area(content,Box(heading,null,8)),side:sidebar);
        UpdateExpiryNotice(expiry);
    }
    void UpdateExpiryNotice(ExpirySummary? counts = null)
    {
        if(expiryNotice==null||!signedIn)return;
        if(!business.ExpiryAlerts){expiryNotice.Visibility=Visibility.Collapsed;return;}
        var (expired, expiring) = counts ?? store.ExpiryCounts(Id);
        expiryNotice.Text=expired==0&&expiring==0?"":T("Expired")+" "+expired+" · "+T("Expiring soon")+" "+expiring;
        expiryNotice.Visibility=expiryNotice.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
    }
    static string Role(Staff user)=>user.Owner?"Owner":user.Manager?"Manager":"Cashier";
}
