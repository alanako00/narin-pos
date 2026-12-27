global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Input;
global using System.Windows.Media;
global using System.Globalization;
global using Market.Core;
global using Market.Desktop;
using System.Windows.Data;

namespace Market.Windows;

internal sealed partial class Register : Window
{
    static readonly Brush Green=BrushOf("#007C60"), Ink=BrushOf("#19322D"),
        Pale=BrushOf("#E0F4EC"), Surface=BrushOf("#F3F6F5"), Muted=BrushOf("#516A64");
    static Brush BrushOf(string s)=>(Brush)new BrushConverter().ConvertFromString(s)!;
    static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    readonly Dictionary<string,string[]> words=new(StringComparer.Ordinal);
    string T(string s)=>words.TryGetValue(s,out var row)?row[language]:s;
    string Cash(long n)=>n.ToString("N0",Inv)+" "+T("IQD");
    static string Stamp(string iso)=>DateTimeOffset.Parse(iso,Inv).ToLocalTime().ToString("yyyy-MM-dd HH:mm",Inv);
    static string Units(long n,bool weight)=>weight?(n/1000m).ToString("0.###",Inv):n.ToString(Inv);
    string Qty(long n,bool weight,string? label=null)=>Units(n,weight)+(weight?" "+T("kg"):string.IsNullOrWhiteSpace(label)?"":" "+label);
    static string Today=>DateTime.Today.ToString("yyyy-MM-dd",Inv);
    static long Money(TextBox field)=>RegisterInput.Money(field.Text);
    static int Quantity(TextBox field,bool weight)=>RegisterInput.Quantity(field.Text,weight);

    Window Front=>Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.IsActive)??this;
    void Say(string text)=>MessageBox.Show(Front,text,"Narin POS",MessageBoxButton.OK,MessageBoxImage.Information);
    bool Confirm(string text)=>MessageBox.Show(Front,text,"Narin POS",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
    void Guard(Action fn)
    {
        try { fn(); }
        catch (SessionExpiredException) { LoginPage(); }
        catch (StoreError ex) { Say(T(ex.Message)); }
        catch (UnauthorizedAccessException) { Say(T("Access denied.")); }
        catch (Exception ex) { Say(ex.Message); }
    }

    static TextBlock Text(string s,double size=14,Brush? color=null,bool strong=false)=>new(){
        Text=s,FontSize=size,Foreground=color??Ink,TextWrapping=TextWrapping.Wrap,
        FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(4,5,4,5),
        VerticalAlignment=VerticalAlignment.Center };
    static TextBox Input(string value="",double width=double.NaN)=>new(){
        Text=value,Width=width,MinHeight=35,Margin=new Thickness(4),VerticalContentAlignment=VerticalAlignment.Center };
    static PasswordBox Password()=>new(){MaxLength=128,MinHeight=35,Margin=new Thickness(4)};
    CheckBox Tick(string label,bool value=false)=>new(){Content=T(label),IsChecked=value,Margin=new Thickness(5,10,5,10)};
    static ComboBox Choice(IEnumerable<string> options,int selected=0,double width=double.NaN)
    {
        var list=new ComboBox { MinHeight=35,Width=width,Margin=new Thickness(4),ItemsSource=options.ToList(),
            HorizontalContentAlignment=HorizontalAlignment.Stretch,MaxDropDownHeight=320 };
        list.SelectedIndex=selected;
        return list;
    }
    Button Btn(string label,Action action,bool primary=false)
    {
        var b=new Button{Content=T(label),Margin=new Thickness(4),MinHeight=36,Padding=new Thickness(14,6,14,6),
            Background=primary?Green:Brushes.White,Foreground=primary?Brushes.White:Ink,
            FontWeight=FontWeights.SemiBold,Cursor=Cursors.Hand};
        b.Click+=(_,_)=>Guard(action);
        return b;
    }
    static TPanel Add<TPanel>(TPanel panel,params UIElement[] nodes) where TPanel:Panel
    {
        foreach(var child in nodes)panel.Children.Add(child);
        return panel;
    }
    static StackPanel Stack(params UIElement[] nodes)=>Add(new StackPanel(),nodes);
    static WrapPanel Row(params UIElement[] nodes)=>Add(new WrapPanel(),nodes);
    static ScrollViewer Scroll(UIElement node)=>new(){Content=node,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    StackPanel Field(string key,UIElement input)=>Stack(Text(T(key),13,Muted,true),input);
    static Border Box(UIElement node,Brush? bg=null,int padding=14)=>new(){Background=bg??Brushes.White,
        CornerRadius=new CornerRadius(12),Padding=new Thickness(padding),Margin=new Thickness(4),Child=node};
    static DockPanel Area(UIElement center,UIElement? top=null,UIElement? bottom=null,UIElement? side=null,Dock dock=Dock.Left)
    {
        var panel=new DockPanel();
        void Put(UIElement? element,Dock d)
        {
            if(element==null)return;
            DockPanel.SetDock(element,d);
            panel.Children.Add(element);
        }
        Put(top,Dock.Top);Put(bottom,Dock.Bottom);Put(side,dock);
        panel.Children.Add(center);
        return panel;
    }
    static Grid Split(UIElement left,UIElement right,double ratio=1)
    {
        var g=new Grid();
        g.ColumnDefinitions.Add(new(){Width=new GridLength(ratio,GridUnitType.Star)});
        g.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        Grid.SetColumn(right,1);
        return Add(g,left,right);
    }

    // The checkout grid is virtualized. Format its cells only when WPF requests a visible row.
    sealed class Entry
    {
        readonly Func<Product, string[]>? render;
        string[]? cells;
        public object Model { get; }
        public string[] Cells => cells ??= render!((Product)Model);
        public Entry(object model, string[] cells) { Model = model; this.cells = cells; }
        public Entry(Product product, Func<Product, string[]> render) { Model = product; this.render = render; }
    }
    static Entry Line(object model,params object?[] cells)=>new(model,cells.Select(x=>x?.ToString()??"").ToArray());
    DataGrid Table(params string[] columns)
    {
        var grid=new DataGrid { AutoGenerateColumns=false,IsReadOnly=true,CanUserAddRows=false,
            HeadersVisibility=DataGridHeadersVisibility.Column,SelectionMode=DataGridSelectionMode.Single,
            GridLinesVisibility=DataGridGridLinesVisibility.Horizontal,HorizontalGridLinesBrush=Surface,
            AlternatingRowBackground=BrushOf("#F8FBFA"),Background=Brushes.White,Foreground=Ink,
            RowHeight=42,ColumnHeaderHeight=42,Margin=new Thickness(4,10,4,4),BorderThickness=new Thickness(0),
            EnableRowVirtualization=true,CanUserReorderColumns=false,CanUserSortColumns=false };
        for(int i=0;i<columns.Length;i++)
            grid.Columns.Add(new DataGridTextColumn{Header=T(columns[i]),Binding=new Binding($"Cells[{i}]"),
                Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=columns[i] is "Product" or "Date and time" or "Reason" or "Details"?155:100});
        return grid;
    }
    static T Selected<T>(DataGrid table)=>table.SelectedItem is Entry { Model:T m }?m:throw new StoreError("Select a row first.");
    void OnOpen(DataGrid grid,Action action)
    {
        grid.LoadingRow+=(_,e)=> {
            e.Row.MouseDoubleClick-=Open;
            e.Row.MouseDoubleClick+=Open;
        };
        void Open(object sender,MouseButtonEventArgs e)=>Guard(action);
        grid.PreviewKeyDown+=(_,e)=>{ if(e.Key==Key.Enter){e.Handled=true;Guard(action);} };
    }

    bool Form(string title,UIElement body,Action? save=null,string submit="Save",int width=480,Control? focus=null)
    {
        var owner=Front;
        var win=new Window{ Owner=owner,Title=T(title),FlowDirection=FlowDirection,Background=Surface,
            FontFamily=FontFamily,FontSize=14,Width=Math.Min(width,SystemParameters.WorkArea.Width-24),
            MaxHeight=Math.Max(300,SystemParameters.WorkArea.Height-48),SizeToContent=SizeToContent.Height,
            ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner };
        var close=Btn("Close",()=>win.Close());
        close.IsCancel=true;
        var row=Row(close);
        if(save!=null)
        {
            var ok=Btn(submit,()=>{save();if(win.IsVisible)win.DialogResult=true;},true);
            ok.IsDefault=true;
            row.Children.Add(ok);
        }
        row.HorizontalAlignment=HorizontalAlignment.Right;
        win.Content=new Border{Padding=new Thickness(16),Child=Area(Scroll(Box(body)),Text(T(title),22,Ink,true),row)};
        if(focus!=null)win.ContentRendered+=(_,_)=>{focus.Focus();if(focus is TextBox text)text.SelectAll();};
        return win.ShowDialog()==true;
    }
}
