using System.Windows.Threading;

namespace Market.Windows;

internal sealed partial class Register
{
    sealed record BasketLine(Product Product,int Count)
    {
        public long Value=>RegisterInput.Value(Count,Product.Price,Product.Weighted);
        public Item Item=>new(Product.Id!,Count,Product.Price);
    }
    readonly List<BasketLine> cart=[];
    List<Product> catalog=[];
    TextBox? search;
    Payment? pending;
    void FocusSearch(){search?.Focus();search?.SelectAll();}
    static bool Matches(Product p,string term)=>string.Join(" ",p.Name,p.Brand,p.Barcode,p.Category)
        .Contains(term.Trim(),StringComparison.OrdinalIgnoreCase);
    string StockTag(Product p)
    {
        if(string.CompareOrdinal(p.Expiry??"9999",Today)<0)return T("Expired");
        if(p.Stock==0)return T("Sold out");
        if(p.Stock<=p.Minimum)return T("Low stock");
        return string.CompareOrdinal(p.Expiry??"9999",DateTime.Today.AddDays(7).ToString("yyyy-MM-dd",Inv))<=0?T("Expiring soon"):"";
    }
    UIElement Checkout()
    {
        catalog=store.Catalog(Id);
        var categories=catalog.Select(p=>p.Category).Distinct().ToList();
        var category=Choice(categories.Prepend(T("All products")),0,155);
        var input=search=Input();
        var shelf=Table("Product","Price (IQD)","In stock","Status");
        var basket=Table("Product","Quantity","Total");
        var total=Text("",24,Green,true);
        void Filter()
        {
            var term=input.Text;
            shelf.ItemsSource=catalog.Where(p=>Matches(p,term)&&(category.SelectedIndex<=0||p.Category==categories[category.SelectedIndex-1]))
                .Select(p=>Line(p,p.Name,Cash(p.Price),Qty(p.Stock,p.Weighted),StockTag(p))).ToList();
        }
        void RefreshCart()
        {
            basket.ItemsSource=cart.Select(x=>Line(x,x.Product.Name,Qty(x.Count,x.Product.Weighted),Cash(x.Value))).ToList();
            total.Text=T("Total")+"    "+Cash(cart.Sum(x=>x.Value));
            if(cart.Count>0)basket.SelectedIndex=cart.Count-1;
            FocusSearch();
        }
        void Adjust(Product p,int delta)
        {
            int index=cart.FindIndex(x=>x.Product.Id==p.Id);
            int count=index<0?0:cart[index].Count;
            if(delta>0&&p.Weighted)
            {
                var kg=Input(count==0?"":Units(count,true));
                if(!Form(p.Name,Field("Weight (kg)",kg),()=>{
                    count=Quantity(kg,true);
                    if(count<1||count>p.Stock)throw new StoreError("No more units available.");
                },"Set weight",focus:kg))return;
            }
            else count=p.Weighted?0:count+delta;
            if(count<=0){if(index>=0)cart.RemoveAt(index);}
            else
            {
                if(count>p.Stock||(!p.Weighted&&count>10000))throw new StoreError("No more units available.");
                if(p.Expiry!=null&&string.CompareOrdinal(p.Expiry,Today)<0)throw new StoreError("Cannot sell expired stock.");
                if(index>=0)cart[index]=new(p,count);else cart.Add(new(p,count));
            }
            pending=null;
            RefreshCart();
            if(index>=0&&count>0)basket.SelectedIndex=index;
        }
        void AddSelected()=>Adjust(Selected<Product>(shelf),1);
        input.TextChanged+=(_,_)=>Filter();
        category.SelectionChanged+=(_,_)=>Filter();
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Enter)return;
            e.Handled=true;
            Guard(()=>{
                var product=catalog.FirstOrDefault(p=>p.Barcode==input.Text.Trim());
                if(product==null){input.SelectAll();throw new StoreError("Barcode not found.");}
                input.Clear();category.SelectedIndex=0;Adjust(product,1);
            });
        };
        OnOpen(shelf,AddSelected);
        Filter();RefreshCart();
        int warnings=catalog.Count(p=>StockTag(p)!="");
        var hint=Text(warnings==0?T("All products"):T("Low stock")+" / "+T("Sold out")+" / "+T("Expiry")+"   ·   "+warnings,13,Muted,true);
        var left=Area(shelf,Stack(Text("F2   "+T("Search products or scan a barcode"),15,Muted,true),
            Area(input,side:category,dock:Dock.Right)),Row(Btn("Add one",AddSelected,true),hint));
        var right=Area(basket,Text(T("Current sale"),19,Ink,true),
            Stack(Row(Btn("+",()=>Adjust(Selected<BasketLine>(basket).Product,1)),
                Btn("−",()=>Adjust(Selected<BasketLine>(basket).Product,-1)),
                Btn("Clear sale",()=>{if(Confirm(T("Clear all items from this sale?"))){cart.Clear();pending=null;RefreshCart();}})),
                Box(total,Pale),Btn("F4    "+T("Take payment"),Charge,true)));
        Dispatcher.InvokeAsync(FocusSearch,DispatcherPriority.Input);
        return Split(Box(left),Box(right),1.42);
    }

    void Charge()
    {
        if(cart.Count==0){FocusSearch();return;}
        var sum=cart.Sum(x=>x.Value);
        var discount=Input("0");var card=Input("0");var cash=Input(sum.ToString(Inv));
        var due=Text("",21,Green,true);var change=Text("",17,Ink,true);
        var mode=Choice([T("Print dialog"),T("Default printer"),"ESC/POS · 384 dots","ESC/POS · 576 dots"],printer);
        var auto=Tick("Print after payment",automatic);
        void Update(bool exact)
        {
            try
            {
                long net=sum-Money(discount),remaining=net-Money(card);
                due.Text=T("Total due")+"   "+Cash(net);
                if(exact)cash.Text=Math.Max(0,remaining).ToString(Inv);
                long over=Money(cash)-remaining;
                change.Text=remaining<0||net<=0?T("Check cash and card amounts."):
                    over<0?T("Insufficient cash"):T("Change")+"   "+Cash(over);
            }
            catch(StoreError){change.Text=T("Check cash and card amounts.");}
        }
        discount.TextChanged+=(_,_)=>Update(true);
        card.TextChanged+=(_,_)=>Update(true);
        cash.TextChanged+=(_,_)=>Update(false);
        Update(false);
        Receipt? receipt=null;
        var body=Stack(Box(due,Pale),Split(Field("Discount (IQD)",discount),Field("Card (IQD)",card)),
            Field("Cash received (IQD)",cash),change,Field("Printer",mode),auto);
        var operatorId=Id;
        if(!store.Shifts(operatorId).Any(x=>x.Employee==operatorId&&x.Closed==null))
            body.Children.Add(Text(T("This payment opens a shift with zero starting cash."),13,Muted));
        if(!Form("Payment",body,()=>{
            var items=cart.Select(x=>x.Item).ToArray();
            var request=new Payment(Guid.NewGuid(),items,Money(cash),null,Money(discount),Money(card));
            if(pending==null||!pending.Items.SequenceEqual(items)||pending.Cash!=request.Cash||
                pending.Card!=request.Card||pending.Discount!=request.Discount) pending=request;
            receipt=store.Pay(Id,pending);
            pending=null;
            cart.Clear();
        },"Complete sale",focus:cash))return;
        automatic=auto.IsChecked==true;printer=mode.SelectedIndex;
        Guard(SavePreferences);
        Guard(()=>Navigate("Checkout"));
        ShowReceipt(receipt!,automatic);
    }

    UIElement History()
    {
        var number=Input("",150);
        var grid=Table("Receipt","Date and time","Cashier","Type","Total");
        void Search()
        {
            var rows=store.History(Id,string.IsNullOrWhiteSpace(number.Text)?null:Money(number));
            grid.ItemsSource=rows.Select(x=>Line(x,"#"+x.Number,Stamp(x.Occurred),x.Employee,x.Original==null?T("Sale"):T("Refund")+" #"+x.Original,
                Cash(x.Original==null?x.Total:-x.Total))).ToList();
        }
        void View()=>ShowReceipt(store.Details(Id,Selected<Receipt>(grid).Id),false);
        OnOpen(grid,View);
        number.KeyDown+=(_,e)=>{if(e.Key==Key.Enter)Guard(Search);};
        Search();
        return Box(Area(grid,Row(Text(T("Receipt number")),number,Btn("Find",Search),Btn("View",View,true))));
    }

    IEnumerable<string> ReceiptLines(Receipt r)
    {
        yield return storeName;
        yield return T(r.Original==null?"Sale":"Refund")+"  #"+r.Number.ToString("D5")+
            (r.Original==null?"":"  "+T("for")+" #"+r.Original);
        yield return Stamp(r.Occurred)+"   "+r.Employee;
        foreach(var x in r.Items!)
        {
            yield return x.Name;
            yield return Qty(x.Quantity,x.Weighted)+" × "+x.Price+"   =   "+Cash(x.Net);
        }
        if(r.Discount>0)yield return T("Discount included")+"   "+Cash(r.Discount);
        yield return T("Total")+"    "+Cash(r.Total);
        yield return T(r.Original==null?"Cash received":"Cash refunded")+"   "+Cash(r.Cash);
        if(r.Card>0)yield return T("Card")+"   "+Cash(r.Card);
        if(r.Original==null)yield return T("Change")+"   "+Cash(r.Change);
    }
    void ShowReceipt(Receipt receipt,bool print)
    {
        var lines=ReceiptLines(receipt).ToArray();
        void Print()=>PrintReceipt(lines);
        if(print)Guard(Print);
        var panel=Stack(Text(string.Join("\n",lines),16),Btn("Print receipt",Print,true));
        if(receipt.Original==null&&User.Manager&&receipt.Items!.Any(i=>i.Quantity>i.Returned))
            panel.Children.Add(Btn("Return items",()=>{Front.Close();Refund(receipt);}));
        Form("Receipt",panel);
    }
    void Refund(Receipt r)
    {
        var body=Stack(Text(T("Returned items go back into stock.")));
        var rows=r.Items!.Where(x=>x.Quantity>x.Returned).Select(x=>(sold:x,field:Input("0"))).ToList();
        foreach(var (sold,field) in rows)body.Children.Add(Field(sold.Name+"  ·  "+Qty(sold.Quantity-sold.Returned,sold.Weighted)+" "+T("available"),field));
        Receipt? refund=null;
        var reference=Guid.NewGuid();
        if(!Form("Return items",body,()=>{
            var items=new List<Item>();long net=0;
            foreach(var (x,field) in rows)
            {
                int q=Quantity(field,x.Weighted);
                if(q==0)continue;
                if(q>x.Quantity-x.Returned)throw new StoreError("Refund exceeds the remaining quantity on the receipt.");
                items.Add(new(x.Id,q,x.Price));
                net+=(long)((decimal)x.Net*(x.Returned+q)/x.Quantity)-x.Refunded;
            }
            if(items.Count==0)throw new StoreError("Select at least one item.");
            var card=(long)decimal.Round((decimal)r.Card*(r.Refunded+net)/r.Total,0,MidpointRounding.AwayFromZero)-r.CardRefunded;
            if(!Confirm(T("Confirm refund")+"\n"+T("Cash")+"   "+Cash(net-card)+"\n"+T("Card")+"   "+Cash(card)))
                throw new StoreError("Cancelled");
            refund=store.Pay(Id,new Payment(reference,items.ToArray(),0,r.Id));
        },"Confirm refund"))return;
        Navigate(page);
        ShowReceipt(refund!,false);
    }
}
