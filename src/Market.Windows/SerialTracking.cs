namespace Market.Windows;

internal sealed partial class Register
{
    static TextBox SerialBox()=>new(){
        AcceptsReturn=true,Height=86,Margin=new Thickness(4),Padding=new Thickness(6),
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FlowDirection=FlowDirection.LeftToRight
    };
    static string[] ReadCodes(TextBox field)=>field.Text.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);

    void ManageSerials(Product product)
    {
        if(!product.TrackStock||product.Weighted)throw new StoreError("Select a current, non-weighted stock item.");
        var serials=store.Serials(Id,product.Id!);
        var search=Input();
        var grid=Table("Serial number","Status","Receipt");
        grid.Height=200;
        void Filter()=>grid.ItemsSource=serials.Where(x=>x.Code.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))
            .Select(x=>Line(x,x.Code,T(x.Sale==null?"In stock":"Sold"),x.Sale)).ToList();
        search.TextChanged+=(_,_)=>Filter();
        Filter();
        var codes=SerialBox();
        var actions=product.Serialized?new[]{"Add units","Remove units","Disable tracking"}:new[]{"Enable tracking"};
        var action=Choice(actions.Select(T));
        action.SelectionChanged+=(_,_)=>codes.IsEnabled=action.SelectedIndex!=2;
        var body=Stack(Text(product.Name+" · "+T("In stock")+" "+product.Stock,18,Green,true));
        if(serials.Count>0)Add(body,Field("Find serial",search),grid);
        body.Children.Add(action);
        if(!product.Serialized)body.Children.Add(Text(T("Assign one serial to each unit already in stock.")));
        body.Children.Add(Field("One serial per line",codes));
        if(Form("Serial numbers",body,()=>{
            var mode=product.Serialized?new[]{"add","remove","disable"}[action.SelectedIndex]:"enable";
            if(mode=="disable"&&!Confirm(T("Remove current serial assignments and keep stock quantities?")))throw new StoreError("Cancelled");
            store.ChangeSerials(Id,new(product.Id!,product.Revision,mode,mode=="disable"?[]:ReadCodes(codes)));
        },"Save",620,codes))Navigate(page);
    }
}
