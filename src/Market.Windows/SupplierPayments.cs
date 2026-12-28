namespace Market.Windows;

internal sealed partial class Register
{
    void SupplierPayments(Supplier supplier)
    {
        var balance=Text("",20,Green,true);
        var grid=Table("Date and time","Reason","Employee","Amount");grid.Height=320;
        void Load()
        {
            var total=store.SupplierBalances(Id).Single(x=>x.Supplier.Id==supplier.Id).Balance;
            balance.Text=T("Outstanding")+"  "+Cash(total);
            grid.ItemsSource=store.SupplierLedger(Id,supplier.Id!).Select(x=>Line(x,Stamp(x.Occurred),x.Reason,x.Employee,Cash(x.Amount))).ToList();
        }
        void Record(bool payment)
        {
            var amount=Input();var reason=Input(payment?"Payment":"Opening balance");
            if(Form(payment?"Record supplier payment":"Add supplier balance",Stack(Field("Amount",amount),Field("Reason",reason)),
                ()=>store.SupplierAdjustment(Id,supplier.Id!,payment?-Money(amount):Money(amount),reason.Text),"Save",focus:amount))
            {
                if(Can("settleOrders"))Front.Close();else Load();
            }
        }
        Load();
        Form("Supplier payments",Stack(Text(supplier.Name,22,Ink,true),balance,grid,
            Row(Btn("Record supplier payment",()=>Record(true),true),Allowed("purchasing","Add supplier balance",()=>Record(false)))),width:740);
        Navigate("Suppliers");
    }
}
