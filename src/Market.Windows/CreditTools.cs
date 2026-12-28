using System.Printing;

namespace Market.Windows;

internal sealed partial class Register
{
    void OpenDrawerAfterPayment(long cash)
    {
        if(cash>0&&drawerPrinter!=null&&Can("cashDrawer"))
            Guard(()=>Thermal.OpenDrawer(drawerPrinter));
    }
    UIElement DrawerPage()
    {
        session.RequireOwner();
        using var server=new LocalPrintServer();
        var names=server.GetPrintQueues().Select(q=>q.FullName).Order().ToList();
        var choices=Choice(names.Prepend(T("Disabled")),names.IndexOf(drawerPrinter??"")+1);
        return Box(Stack(Text(T("Cash drawer"),21,Green,true),
            Text(T("Select the ESC/POS receipt printer connected to your cash drawer. Automatic opening occurs after cash payments.")),
            Field("Printer",choices),Row(Btn("Save",()=>{
                drawerPrinter=choices.SelectedIndex>0?names[choices.SelectedIndex-1]:null;
                SavePreferences();Say(T("Saved"));
            },true),Btn("Test cash drawer",()=>{
                if(choices.SelectedIndex<=0)throw new StoreError("Choose a compatible cash drawer printer.");
                if(Confirm(T("Open the cash drawer now?")))Thermal.OpenDrawer(names[choices.SelectedIndex-1]);
            }))));
    }
    bool RecordRepayment(string customer,string name)
    {
        var cash=Input("0");var card=Input("0");var reference=Guid.NewGuid();
        long paid=0;
        var balance=store.Customers(Id).Single(x=>x.Id==customer).Balance;
        if(!Form("Record repayment",Stack(Text(name+" · "+Cash(balance),18,Green,true),Field("Cash",cash),Field("Card",card)),()=>{
            paid=RegisterInput.OptionalMoney(cash.Text);
            store.RepayCustomer(Id,customer,reference,paid,RegisterInput.OptionalMoney(card.Text));
        },"Record repayment",focus:cash))return false;
        OpenDrawerAfterPayment(paid);
        return true;
    }
    UIElement CustomersPage()
    {
        var query=Input();var grid=Table("Customer","Phone","Outstanding");
        void Load()=>grid.ItemsSource=store.Customers(Id).Where(x=>(x.Name+" "+x.Phone).Contains(query.Text,StringComparison.OrdinalIgnoreCase))
            .Select(x=>Line(x,x.Name,x.Phone,Cash(x.Balance))).ToList();
        query.TextChanged+=(_,_)=>Load();Load();
        void Edit(Customer? c)
        {
            var name=Input(c?.Name??"");var phone=Input(c?.Phone??"");
            if(Form(c==null?"New customer":"Edit customer",Stack(Field("Name",name),Field("Phone",phone)),
                ()=>store.SaveCustomer(Id,new(c?.Id,name.Text,phone.Text)),"Save",focus:name))Load();
        }
        void Statement()
        {
            var customer=Selected<Customer>(grid);
            var ledger=Table("Date and time","Reason","Employee","Amount","Cash","Card");ledger.Height=320;
            var balance=Text("",20,Green,true);
            void Refresh()
            {
                balance.Text=T("Outstanding")+"  "+Cash(store.Customers(Id).Single(x=>x.Id==customer.Id).Balance);
                ledger.ItemsSource=store.CustomerLedger(Id,customer.Id!).Select(x=>Line(x,Stamp(x.Occurred),T(x.Reason),x.Employee,Cash(x.Amount),Cash(x.Cash),Cash(x.Card))).ToList();
            }
            void Repay(){if(RecordRepayment(customer.Id!,customer.Name)){if(Can("collect"))Front.Close();else Refresh();}}
            Refresh();
            Form("Customer statement",Stack(Text(customer.Name,22,Ink,true),balance,ledger,Btn("Record repayment",Repay,true)),width:800);
            if(Can("collect"))Navigate("Customers");else Load();
        }
        OnOpen(grid,Statement);
        var buttons=Row(Btn("Customer statement",Statement,true));
        if(Can("customers.edit"))Add(buttons,Btn("New customer",()=>Edit(null)),Btn("Edit customer",()=>Edit(Selected<Customer>(grid))));
        return Box(Area(grid,Stack(Field("Search",query),buttons)));
    }
    UIElement PromotionsPage()
    {
        var products=store.Catalog(Id);
        var grid=Table("Product","Discount (%)","Start date","End date");
        void Load()=>grid.ItemsSource=store.Promotions(Id).Select(x=>Line(x,products.Single(p=>p.Id==x.Product).Name,x.Percent,x.Starts,x.Ends)).ToList();
        Load();
        void Edit(Promotion? promotion)
        {
            var product=Choice(products.Select(p=>p.Name+" · "+p.Barcode),promotion==null?0:products.FindIndex(x=>x.Id==promotion.Product));
            var percent=Input((promotion?.Percent??10).ToString(Inv));
            var start=Input(promotion?.Starts??Today);var end=Input(promotion?.Ends??DateTime.Today.AddDays(7).ToString("yyyy-MM-dd",Inv));
            if(Form("Special offer",Stack(Field("Product",product),Field("Discount (%)",percent),Field("Start date",start),Field("End date",end)),
                ()=>{
                    if(product.SelectedIndex<0)throw new StoreError("Select a product.");
                    store.SavePromotion(Id,new(products[product.SelectedIndex].Id!,Quantity(percent,false),start.Text.Trim(),end.Text.Trim()));
                },"Save"))Load();
        }
        return Box(Area(grid,Row(Btn("New offer",()=>Edit(null),true),Btn("Edit offer",()=>Edit(Selected<Promotion>(grid))),
            Btn("Remove offer",()=>{var p=Selected<Promotion>(grid);if(Confirm(T("Remove offer")+"?")){store.RemovePromotion(Id,p.Product);Load();}}))));
    }
}
