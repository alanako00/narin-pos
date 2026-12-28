using System.Windows.Threading;
using System.Windows.Data;
using System.Collections.ObjectModel;

namespace Market.Windows;

internal sealed partial class Register
{
    sealed record BasketLine(Product Product,int Count)
    {
        public long Value=>RegisterInput.Value(Count,Product.Price,Product.Weighted);
        public Item Item=>new(Product.Id!,Count,Product.Price);
    }
    readonly List<BasketLine> cart=[];
    TextBox? search;
    TextBox? quantityEditor;
    Func<bool>? commitQuantityEditor;
    Payment? pending;
    string? activeHeld;
    string heldLabel="";
    void FocusSearch(){search?.Focus();search?.SelectAll();}
    static bool Matches(Product p,string term)=>string.Join(" ",p.DisplayName,p.Family,p.Brand,p.Barcode,p.Category)
        .Contains(term.Trim(),StringComparison.OrdinalIgnoreCase);
    string StockTag(Product p)
    {
        if(!p.TrackStock)return T("Service");
        if(string.CompareOrdinal(p.Expiry??"9999",Today)<0)return T("Expired");
        if(p.Stock==0)return T("Sold out");
        if(p.Stock<=p.Minimum)return T("Low stock");
        return business.ExpiryAlerts&&string.CompareOrdinal(p.Expiry??"9999",DateTime.Today.AddDays(rights.Rules.ExpiryWarningDays).ToString("yyyy-MM-dd",Inv))<=0?T("Expiring soon"):"";
    }
    UIElement Checkout()
    {
        var catalog = store.Catalog(Id);
        var byBarcode = catalog.ToDictionary(p => p.Barcode, StringComparer.Ordinal);
        var categories=catalog.Select(p=>p.Category).Distinct().ToList();
        var category=Choice(categories.Prepend(T("All products")),0,155);
        var input=search=Input();
        var shelf=Table("Product","Price (IQD)","In stock","Status");
        var basket=Table("Product","Quantity","Total");
        var basketRows=new ObservableCollection<Entry>();
        basket.ItemsSource=basketRows;
        var total=Text("",24,Green,true);
        bool scanning=false;
        string[] Render(Product p) => [p.DisplayName, Cash(p.Price),
            p.TrackStock ? Qty(p.Stock, p.Weighted, p.UnitLabel) : T("Service"), StockTag(p)];
        Func<Product, string[]> render = Render;
        var rows = catalog.Select(p => new Entry(p, render)).ToList();
        void Filter()
        {
            string term = input.Text.Trim();
            string? selected = category.SelectedIndex <= 0 ? null : categories[category.SelectedIndex - 1];
            shelf.ItemsSource = selected == null && term.Length == 0 ? rows : rows.Where(row =>
            {
                var p = (Product)row.Model;
                return (selected == null || p.Category == selected) && (term.Length == 0 || Matches(p, term));
            }).ToList();
        }
        Entry BasketRow(BasketLine line)=>Line(line,line.Product.DisplayName,Units(line.Count,line.Product.Weighted),
            Cash(line.Value),line.Product.Weighted?T("kg"):line.Product.UnitLabel);
        void RefreshTotal()=>total.Text=T("Total")+"    "+Cash(cart.Sum(x=>x.Value));
        void RefreshCart()
        {
            basketRows.Clear();
            foreach(var line in cart)basketRows.Add(BasketRow(line));
            RefreshTotal();
            if(cart.Count>0)basket.SelectedIndex=cart.Count-1;
            if(!scanning)FocusSearch();
        }
        void SetCount(Product p,int count)
        {
            int index=cart.FindIndex(x=>x.Product.Id==p.Id);
            if(count<=0){if(index>=0)cart.RemoveAt(index);}
            else
            {
                if((p.TrackStock&&count>p.Stock)||(!p.Weighted&&count>StoreLimits.PiecesPerSaleLine))throw new StoreError("No more units available.");
                if(p.Expiry!=null&&string.CompareOrdinal(p.Expiry,Today)<0)throw new StoreError("Cannot sell expired stock.");
                if(index<0&&cart.Count>=StoreLimits.TransactionLines)throw new StoreError("Check product quantities and duplicates.");
                if(cart.Sum(x=>x.Value)-(index<0?0:cart[index].Value)+RegisterInput.Value(count,p.Price,p.Weighted)>StoreLimits.SaleTotal)
                    throw new StoreError("Sale total exceeds the limit.");
                if(index>=0)cart[index]=new(p,count);else cart.Add(new(p,count));
            }
            pending=null;
        }
        bool Adjust(Product p,int delta)
        {
            int index=cart.FindIndex(x=>x.Product.Id==p.Id);
            int count=index<0?0:cart[index].Count;
            if(delta>0&&p.Weighted)
            {
                var kg=Input(count==0?"":Units(count,true));
                if(!Form(p.DisplayName,Field("Weight (kg)",kg),()=>{
                    count=Quantity(kg,true);
                    if(count<1||count>p.Stock)throw new StoreError("No more units available.");
                },"Set weight",focus:kg))return false;
            }
            else count=p.Weighted?0:count+delta;
            SetCount(p,count);
            RefreshCart();
            if(index>=0&&count>0)basket.SelectedIndex=index;
            return true;
        }
        bool CommitQuantity(TextBox editor)
        {
            if(quantityEditor!=editor)return true;
            quantityEditor=null;
            commitQuantityEditor=null;
            if(editor.DataContext is not Entry {Model:BasketLine original})return true;
            int index=cart.FindIndex(x=>x.Product.Id==original.Product.Id);
            if(index<0)return true;
            var line=cart[index];
            try
            {
                _=User;
                int count=Quantity(editor,line.Product.Weighted);
                if(count==line.Count)
                {
                    editor.SetCurrentValue(TextBox.TextProperty,Units(line.Count,line.Product.Weighted));
                    return true;
                }
                bool selected=basket.SelectedItem==editor.DataContext;
                SetCount(line.Product,count);
                if(count==0)basketRows.RemoveAt(index);
                else basketRows[index]=BasketRow(cart[index]);
                if(selected&&basketRows.Count>0)basket.SelectedIndex=Math.Min(index,basketRows.Count-1);
                RefreshTotal();
                return true;
            }
            catch(SessionExpiredException){LoginPage();return false;}
            catch(StoreError ex)
            {
                editor.SetCurrentValue(TextBox.TextProperty,Units(line.Count,line.Product.Weighted));
                Say(T(ex.Message));
                return false;
            }
        }
        var quantityPanel=new FrameworkElementFactory(typeof(DockPanel));
        var unitLabel=new FrameworkElementFactory(typeof(TextBlock));
        unitLabel.SetValue(DockPanel.DockProperty,Dock.Right);
        unitLabel.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        unitLabel.SetValue(FrameworkElement.MarginProperty,new Thickness(0,0,4,0));
        unitLabel.SetBinding(TextBlock.TextProperty,new Binding("Cells[3]"));
        quantityPanel.AppendChild(unitLabel);
        var quantityBox=new FrameworkElementFactory(typeof(TextBox));
        quantityBox.SetBinding(TextBox.TextProperty,new Binding("Cells[1]"){Mode=BindingMode.OneWay});
        quantityBox.SetValue(FrameworkElement.MarginProperty,new Thickness(4));
        quantityBox.SetValue(Control.PaddingProperty,new Thickness(5,2,5,2));
        quantityBox.SetValue(Control.HorizontalContentAlignmentProperty,HorizontalAlignment.Center);
        quantityBox.SetValue(Control.VerticalContentAlignmentProperty,VerticalAlignment.Center);
        quantityBox.SetValue(Control.BorderBrushProperty,Green);
        quantityBox.SetValue(Control.BorderThicknessProperty,new Thickness(1));
        quantityBox.SetValue(FrameworkElement.FlowDirectionProperty,FlowDirection.LeftToRight);
        quantityBox.SetValue(FrameworkElement.ToolTipProperty,T("Type quantity and press Enter"));
        quantityBox.AddHandler(Keyboard.GotKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((sender,_)=>{
            var editor=(TextBox)sender;
            quantityEditor=editor;
            commitQuantityEditor=()=>CommitQuantity(editor);
            basket.SelectedItem=editor.DataContext;
            editor.SelectAll();
        }));
        quantityBox.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler((sender,e)=>{
            var editor=(TextBox)sender;
            if(editor.IsKeyboardFocusWithin)return;
            e.Handled=true;
            editor.Focus();
            editor.SelectAll();
        }));
        quantityBox.AddHandler(Keyboard.LostKeyboardFocusEvent,new KeyboardFocusChangedEventHandler((sender,_)=>CommitQuantity((TextBox)sender)));
        quantityBox.AddHandler(Keyboard.PreviewKeyDownEvent,new KeyEventHandler((sender,e)=>{
            if(e.Key!=Key.Enter&&e.Key!=Key.Escape)return;
            e.Handled=true;
            var editor=(TextBox)sender;
            if(e.Key==Key.Escape&&editor.DataContext is Entry {Model:BasketLine line})
                editor.SetCurrentValue(TextBox.TextProperty,Units(line.Count,line.Product.Weighted));
            CommitQuantity(editor);
            FocusSearch();
        }));
        quantityPanel.AppendChild(quantityBox);
        basket.Columns[1]=new DataGridTemplateColumn
        {
            Header=T("Quantity"),Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=100,
            CellTemplate=new DataTemplate{VisualTree=quantityPanel},IsReadOnly=true
        };
        void AddSelected()=>Adjust(Selected<Product>(shelf),1);
        string AddBarcode(string barcode)
        {
            _=User;
            if(!byBarcode.TryGetValue(barcode.Trim(), out var product)){input.SelectAll();throw new StoreError("Barcode not found.");}
            input.Clear();category.SelectedIndex=0;
            if(!Adjust(product,1))return T("Cancelled");
            var line=cart.Single(x=>x.Product.Id==product.Id);
            return T("Added")+" · "+product.DisplayName+" · "+Qty(line.Count,product.Weighted);
        }
        input.TextChanged+=(_,_)=>Filter();
        category.SelectionChanged+=(_,_)=>Filter();
        input.PreviewKeyDown+=(_,e)=>{
            if(e.Key!=Key.Enter&&(e.Key!=Key.Tab||!byBarcode.ContainsKey(input.Text.Trim())))return;
            e.Handled=true;
            Guard(()=>AddBarcode(input.Text));
        };
        OnOpen(shelf,AddSelected);
        Filter();RefreshCart();
        var soon = DateTime.Today.AddDays(rights.Rules.ExpiryWarningDays).ToString("yyyy-MM-dd", Inv);
        int warnings = catalog.Count(p => p.TrackStock && (p.Stock <= p.Minimum ||
            business.ExpiryAlerts && p.Expiry != null && string.CompareOrdinal(p.Expiry, soon) <= 0));
        var hint=Text(warnings==0?T("All products"):T("Low stock")+" / "+T("Sold out")+(business.ExpiryAlerts?" / "+T("Expiry"):"")+"   ·   "+warnings,13,Muted,true);
        void OpenScanner(bool camera)
        {
            scanning=true;
            try
            {
                ScanCamera(AddBarcode,()=>T("Current sale")+"  ·  "+cart.Count+" "+T("Products")+"  ·  "+
                    Cash(cart.Sum(x=>x.Value)),camera);
            }
            finally{scanning=false;FocusSearch();}
        }
        var camera=Btn("Scan with camera",()=>OpenScanner(true));
        var device=Btn("Device scanner",()=>OpenScanner(false));
        var photo=ProductPreview(shelf);
        var left=Area(shelf,Stack(Text("F2   "+T("Search products or scan a barcode"),15,Muted,true),
            Area(input,side:category,dock:Dock.Right),Row(camera,device)),
            Stack(photo,Row(Btn("Add one",AddSelected,true),hint)));
        var right=Area(basket,Text(T("Current sale"),19,Ink,true),
            Stack(Row(Btn("+",()=>Adjust(Selected<BasketLine>(basket).Product,1)),
                Btn("−",()=>Adjust(Selected<BasketLine>(basket).Product,-1)),
                Btn("Clear sale",()=>{if(Confirm(T("Clear all items from this sale?"))){cart.Clear();pending=null;activeHeld=null;heldLabel="";RefreshCart();}})),
                new Border{Visibility=Can("heldSales")||Can("resume")?Visibility.Visible:Visibility.Collapsed,Child=Row(Allowed("heldSales","Hold sale",HoldCurrentSale),Btn("Resume sale",ResumeSale))},
                Box(total,Pale),Btn("F4    "+T("Take payment"),Charge,true)));
        Dispatcher.InvokeAsync(FocusSearch,DispatcherPriority.Input);
        return Split(Box(left),Box(right),1.42);
    }

    void Charge()
    {
        if(commitQuantityEditor?.Invoke()==false)return;
        if(cart.Count==0){FocusSearch();return;}
        var sum=cart.Sum(x=>x.Value);
        var discount=Input("0");var card=Input("0");var cash=Input(sum.ToString(Inv));
        var percent=Input("0");var credit=Input("0");
        var customers=Can("customers") ? store.Customers(Id) : [];
        var customer=Choice(customers.Select(x=>x.Name+" · "+x.Phone).Prepend(T("None")));
        var offer=Tick("Apply special offers",business.Promotions);
        if(!business.Promotions)offer.Visibility=Visibility.Collapsed;
        var savings=Text("",14,Green,true);
        var saleItems=cart.Select(x=>x.Item).ToArray();
        SaleQuote? displayed=null;
        SaleQuote Calculate()=>store.Quote(Id,saleItems,RegisterInput.OptionalMoney(discount.Text),
            string.IsNullOrWhiteSpace(percent.Text)?0:Quantity(percent,false),offer.IsChecked==true);
        var due=Text("",21,Green,true);var change=Text("",17,Ink,true);
        var mode=Choice([T("Print dialog"),T("Default printer"),"ESC/POS · 384 dots","ESC/POS · 576 dots"],printer);
        var auto=Tick("Print after payment",rights.Rules.PrintAfterPayment ?? automatic);
        auto.IsEnabled=rights.Rules.PrintAfterPayment==null;
        void Update(bool exact)
        {
            try
            {
                var quote=Calculate();
                displayed=quote;
                long cardAmount=RegisterInput.OptionalMoney(card.Text),creditAmount=RegisterInput.OptionalMoney(credit.Text);
                long net=quote.Total,remaining=net-cardAmount-creditAmount;
                due.Text=T("Total due")+"   "+Cash(net);
                savings.Text=T("Discount included")+"  "+Cash(quote.OfferDiscount+quote.Discount);
                if(exact)cash.Text=Math.Max(0,remaining).ToString(Inv);
                long cashAmount=Money(cash),over=cashAmount-remaining;
                change.Text=remaining<0||net<=0||cashAmount>StoreLimits.Tender-cardAmount-creditAmount||
                    (creditAmount>0&&(customer.SelectedIndex<=0||over!=0))?T("Check cash and card amounts."):
                    over<0?T("Insufficient cash"):T("Change")+"   "+Cash(over);
            }
            catch(StoreError){change.Text=T("Check cash and card amounts.");}
        }
        discount.TextChanged+=(_,_)=>Update(true);
        card.TextChanged+=(_,_)=>Update(true);
        percent.TextChanged+=(_,_)=>Update(true);
        credit.TextChanged+=(_,_)=>Update(true);
        customer.SelectionChanged+=(_,_)=>Update(true);
        offer.Checked+=(_,_)=>Update(true);offer.Unchecked+=(_,_)=>Update(true);
        discount.LostKeyboardFocus+=(_,_)=>{if(string.IsNullOrWhiteSpace(discount.Text))discount.Text="0";};
        card.LostKeyboardFocus+=(_,_)=>{if(string.IsNullOrWhiteSpace(card.Text))card.Text="0";};
        cash.TextChanged+=(_,_)=>Update(false);
        Update(false);
        Receipt? receipt=null;
        var customerFields=Stack(Field("Customer",customer),Field("Credit sale (IQD)",credit));
        if(!business.Customers)customerFields.Visibility=Visibility.Collapsed;
        var body=Stack(Box(Stack(due,savings),Pale),offer,Split(Field("Discount (IQD)",discount),Field("Discount (%)",percent)),
            customerFields,Field("Card (IQD)",card),
            Field("Cash received (IQD)",cash),change,Field("Printer",mode),auto);
        var tracking = store.SerializedProducts(Id, saleItems.Select(item => item.Id).ToArray());
        var serials = tracking.ToDictionary(id => id, _ => SerialBox());
        foreach(var line in cart.Where(x=>serials.ContainsKey(x.Product.Id!)))
            body.Children.Add(Field(line.Product.DisplayName+" × "+line.Count+" · "+T("One serial per line"),serials[line.Product.Id!]));
        var operatorId=Id;
        if(!store.Shifts(operatorId).Any(x=>x.Employee==operatorId&&x.Closed==null))
            body.Children.Add(Text(T("This payment opens a shift with zero starting cash."),13,Muted));
        if(!Form("Payment",body,()=>{
            var items=saleItems.Select(x=>serials.TryGetValue(x.Id,out var field)?x with {Serials=ReadCodes(field)}:x).ToArray();
            var request=new Payment(Guid.NewGuid(),items,Money(cash),null,
                RegisterInput.OptionalMoney(discount.Text),RegisterInput.OptionalMoney(card.Text),activeHeld,
                customer.SelectedIndex>0?customers[customer.SelectedIndex-1].Id:null,RegisterInput.OptionalMoney(credit.Text),
                string.IsNullOrWhiteSpace(percent.Text)?0:Quantity(percent,false),offer.IsChecked==true,displayed?.Total);
            if(pending==null||!pending.Items.Zip(items).All(pair=>(pair.First.Serials??[]).SequenceEqual(pair.Second.Serials??[]))||
                !pending.Items.Select(i=>i with {Serials=null}).SequenceEqual(saleItems)||
                pending with {Id=request.Id,Items=request.Items}!=request) pending=request;
            receipt=store.Pay(Id,pending);
            pending=null;
            cart.Clear();
            activeHeld=null;heldLabel="";
        },"Complete sale",focus:cash))return;
        automatic=auto.IsChecked==true;printer=mode.SelectedIndex;
        Guard(SavePreferences);
        OpenDrawerAfterPayment(receipt!.Total-receipt.Card-receipt.Credit);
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

    void ShowReceipt(Receipt receipt,bool print)
    {
        void Print()=>PrintReceipt(receipt);
        if(print)Guard(Print);
        var preview=new StackPanel{Width=300,Background=Brushes.White,HorizontalAlignment=HorizontalAlignment.Center};
        foreach(var section in ReceiptSections(receipt,300))preview.Children.Add(section);
        var panel=Stack(preview,Btn("Print receipt",Print,true));
        if(receipt.Original==null&&Can("invoices"))
            panel.Children.Add(Btn("Invoice",()=>OpenInvoice(receipt)));
        if(business.WarrantyTracking&&receipt.Original==null&&Can("warrantyTracking")&&receipt.Items!.Any(i=>i.Quantity>i.Returned&&i.WarrantyUntil==null))
            panel.Children.Add(Btn("Add warranty",()=>{
                var previewWindow=Front;
                if(AddWarranty(receipt)){previewWindow.Close();ShowReceipt(store.Details(Id,receipt.Id),false);}
            }));
        if(receipt.Original==null&&Can("returns")&&receipt.Items!.Any(i=>i.Quantity>i.Returned))
            panel.Children.Add(Btn("Return items",()=>{Front.Close();Refund(receipt);}));
        Form("Receipt",panel);
    }
    void Refund(Receipt r)
    {
        var body=Stack(Text(T("Returned items go back into stock.")));
        var rows=r.Items!.Where(x=>x.Quantity>x.Returned).Select(x=>(sold:x,field:Input("0"))).ToList();
        var tracking = store.SerializedProducts(Id, rows.Select(row => row.sold.Id).ToArray());
        var serials=new Dictionary<string,TextBox>();
        foreach(var (sold,field) in rows)
        {
            body.Children.Add(Field(sold.Name+"  ·  "+Qty(sold.Quantity-sold.Returned,sold.Weighted)+" "+T("available"),field));
            if(sold.Serials==null&&!tracking.Contains(sold.Id))continue;
            if(sold.ReturnableSerials is {Length:>0})body.Children.Add(Text(string.Join(", ",sold.ReturnableSerials),13,Green));
            serials[sold.Id]=SerialBox();
            body.Children.Add(Field("One serial per line",serials[sold.Id]));
        }
        Receipt? refund=null;
        var reference=Guid.NewGuid();
        if(!Form("Return items",body,()=>{
            var items=new List<Item>();
            foreach(var (x,field) in rows)
            {
                int q=Quantity(field,x.Weighted);
                if(q==0)continue;
                if(q>x.Quantity-x.Returned)throw new StoreError("Refund exceeds the remaining quantity on the receipt.");
                items.Add(new(x.Id,q,x.Price,serials.TryGetValue(x.Id,out var codes)?ReadCodes(codes):null));
            }
            if(items.Count==0)throw new StoreError("Select at least one item.");
            var (cash, card, credit) = store.PreviewRefund(Id, new(r.Id, items.ToArray()));
            if(!Confirm(T("Confirm refund")+"\n"+T("Cash")+"   "+Cash(cash)+"\n"+T("Card")+"   "+Cash(card)+"\n"+T("Credit reduction")+"   "+Cash(credit)))
                throw new StoreError("Cancelled");
            refund=store.Pay(Id,new Payment(reference,items.ToArray(),0,r.Id));
        },"Confirm refund"))return;
        Navigate(page);
        ShowReceipt(refund!,false);
    }
}
