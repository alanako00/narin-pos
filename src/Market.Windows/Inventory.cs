namespace Market.Windows;

internal sealed partial class Register
{
    UIElement Suppliers()
    {
        var grid=Table("Supplier","Phone","Outstanding");
        grid.ItemsSource=store.SupplierBalances(Id).Select(x=>Line(x.Supplier,x.Supplier.Name,x.Supplier.Phone,Cash(x.Balance))).ToList();
        void Edit(Supplier? existing)
        {
            var name=Input(existing?.Name??"");var phone=Input(existing?.Phone??"");
            if(Form(existing==null?"New supplier":"Edit supplier",Stack(Field("Name",name),Field("Phone",phone)),
                ()=>store.SaveSupplier(Id,new(existing?.Id,name.Text,phone.Text)),"Save supplier",focus:name))Navigate(page);
        }
        void Update()=>Edit(Selected<Supplier>(grid));
        OnOpen(grid,Update);
        return Box(Area(grid,Row(Allowed("purchasing","Add supplier",()=>Edit(null),true),Allowed("purchasing","Edit supplier",Update),
            Btn("Supplier payments",()=>SupplierPayments(Selected<Supplier>(grid))))));
    }
    UIElement Inventory()
    {
        var products=store.Catalog(Id);
        var query=Input("",205);
        var filters=new List<string>{"All products","Low stock","Sold out"};
        if(business.ExpiryAlerts)filters.AddRange(["Expired","Expiring soon"]);
        if(business.SerialTracking)filters.Add("Serial numbers");
        var filter=Choice(filters.Select(T),0,155);
        var grid=Table("Product","Barcode","Category","Brand","Price (IQD)","Cost (IQD)","In stock","Status","Expiry");
        grid.SelectionMode=DataGridSelectionMode.Extended;
        var today=Today;var soon=DateTime.Today.AddDays(rights.Rules.ExpiryWarningDays).ToString("yyyy-MM-dd",Inv);
        bool Include(Product p)=>filters[filter.SelectedIndex] switch{
            "Low stock"=>p.TrackStock&&p.Stock>0&&p.Stock<=p.Minimum,"Sold out"=>p.TrackStock&&p.Stock==0,
            "Expired"=>p.Expiry!=null&&string.CompareOrdinal(p.Expiry,today)<0,
            "Expiring soon"=>p.Expiry!=null&&string.CompareOrdinal(p.Expiry,today)>=0&&string.CompareOrdinal(p.Expiry,soon)<=0,"Serial numbers"=>p.Serialized,_=>true};
        void Filter()=>grid.ItemsSource=products.Where(p=>Matches(p,query.Text)&&Include(p))
            .Select(p=>Line(p,p.Name,p.Barcode,p.Category,p.Brand,p.Price,p.Cost,p.TrackStock?Qty(p.Stock,p.Weighted,p.UnitLabel):T("Service"),StockTag(p),p.Expiry)).ToList();
        query.TextChanged+=(_,_)=>Filter();
        filter.SelectionChanged+=(_,_)=>Filter();
        Filter();
        void Edit()=>ProductForm(Selected<Product>(grid));
        void Rename()
        {
            var field=Choice([T("Category"),T("Brand")]);
            var old=Choice([]);
            void Options()
            {
                old.ItemsSource=products.Select(p=>field.SelectedIndex==0?p.Category:p.Brand).Where(x=>x.Length>0).Distinct().Order().ToList();
                old.SelectedIndex=0;
            }
            Options();field.SelectionChanged+=(_,_)=>Options();
            var name=Input();
            if(Form("Categories & brands",Stack(field,old,Field("New name",name)),()=>{
                if(old.SelectedItem is not string before)throw new StoreError("Select a row first.");
                store.RenameGroup(Id,new(field.SelectedIndex==0?"category":"brand",before,name.Text));
            },"Rename all matching products"))Navigate(page);
        }
        OnOpen(grid,Edit);
        var alerts=products.Count(p=>p.TrackStock&&(p.Stock<=p.Minimum||p.Expiry!=null&&string.CompareOrdinal(p.Expiry,soon)<=0));
        var stocktakeButtons=Row(Btn("Stocktaking",Stocktaking),Btn("Stocktake history",StocktakeHistory));
        var serials=Btn("Serial numbers",()=>ManageSerials(Selected<Product>(grid)));
        if(!business.SerialTracking)serials.Visibility=Visibility.Collapsed;
        var labels=Btn("Print barcode labels",()=>PrintLabels(Selected<Product>(grid)));
        var images=Btn("Product image",()=>EditProductImage(Selected<Product>(grid)));
        labels.Visibility=business.BarcodeLabels?Visibility.Visible:Visibility.Collapsed;
        images.Visibility=business.ProductImages?Visibility.Visible:Visibility.Collapsed;
        if(!business.Stocktaking)stocktakeButtons.Visibility=Visibility.Collapsed;
        return Box(Area(grid,Stack(Row(Text(T("Search inventory")),query,filter,Text(T("Status")+"  ·  "+alerts,15,Green,true)),
            Row(Btn("Add product",()=>ProductForm(null),true),Btn("Edit product",Edit),Btn("Categories & brands",Rename),
            Allowed("inventory","Stock history",()=>{var p=Selected<Product>(grid);Form("Stock history",Movements(p.Id),width:920);}),
            labels,images,serials,
            Allowed("bulkPrices","Bulk price updates",()=>BulkPrices(grid.SelectedItems.Cast<Entry>().Select(x=>(Product)x.Model).ToList())),
            Allowed("catalogImport","Import Excel",ImportExcel)),stocktakeButtons),ProductPreview(grid)));
    }

    void ProductForm(Product? p)
    {
        var vendors=Can("purchasing") ? store.Suppliers(Id) : [];
        var supplier=Choice(vendors.Select(v=>v.Name).Prepend(T("None")),vendors.FindIndex(v=>v.Id==p?.Supplier)+1);
        var name=Input(p?.Name??"");var barcode=Input(p?.Barcode??"");
        // Keyboard-mode scanners often send Enter after the code.
        barcode.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;name.Focus();}};
        var category=Input(p?.Category??"");var brand=Input(p?.Brand??"");
        var price=Input(p?.Price.ToString()??"");var cost=Input(p?.Cost?.ToString()??"");
        var unit=Choice([T("item"),T("kg")],p?.Weighted==true?1:0);
        unit.IsEnabled=p==null;
        var unitLabel=Input(p?.UnitLabel??"");
        var track=Tick("Track inventory",p?.TrackStock??business.DefaultTrackStock);track.IsEnabled=p==null;
        var stock=Input(Units(p?.Stock??0,p?.Weighted==true));var min=Input(Units(p?.Minimum??0,p?.Weighted==true));
        var expiry=Input(p?.Expiry??"");var reason=Input();
        void Track()
        {
            bool tracked=track.IsChecked==true;
            if(!tracked){unit.SelectedIndex=0;stock.Text="0";min.Text="0";expiry.Clear();supplier.SelectedIndex=0;}
            stock.IsEnabled=min.IsEnabled=expiry.IsEnabled=supplier.IsEnabled=tracked;
            if(p?.Serialized==true)stock.IsEnabled=false;
            unit.IsEnabled=tracked&&p==null;
            unitLabel.IsEnabled=unit.SelectedIndex==0;
        }
        track.Checked+=(_,_)=>Track();track.Unchecked+=(_,_)=>Track();
        unit.SelectionChanged+=(_,_)=>unitLabel.IsEnabled=unit.SelectedIndex==0;
        Track();
        if(!Can("purchasing"))supplier.Visibility=Visibility.Collapsed;
        var scan=Btn("Scan with camera",()=>{var value=ScanCamera();if(value!=null)barcode.Text=value;barcode.Focus();});
        var form=Stack(Split(Field("Product name",name),Field("Barcode",Area(barcode,side:scan,dock:Dock.Right))),
            Split(Field("Category",category),Field("Brand",brand)),track,Split(Field("Supplier",supplier),Field("Unit",unit)),Field("Custom unit label",unitLabel),
            Split(Field("Unit cost (IQD)",cost),Field("Sale price (IQD)",price)),
            Split(Field("Stock on hand",stock),Field("Low-stock level",min)),
            Field(T("Expiry")+"  ·  YYYY-MM-DD",expiry));
        if(p!=null)form.Children.Add(Field("Stock adjustment reason",reason));
        if(Form(p==null?"New product":"Edit product",form,()=>{
            bool weighted=unit.SelectedIndex==1;
            int count=Quantity(stock,weighted);
            if(p!=null&&p.Stock!=count&&string.IsNullOrWhiteSpace(reason.Text))throw new StoreError("Enter a reason for changing stock.");
            store.SaveProduct(Id,new(p?.Id,barcode.Text,name.Text,category.Text,Money(cost),Money(price),count,
                Quantity(min,weighted),!Can("purchasing")?p?.Supplier:supplier.SelectedIndex>0?vendors[supplier.SelectedIndex-1].Id:null,
                p?.Art??"box",p?.Revision??0,brand.Text,weighted,expiry.Text.Trim(),reason.Text,unitLabel.Text,track.IsChecked==true));
        },"Save product",660,name))Navigate(page);
    }

    UIElement Paged(DataGrid grid,Func<int,List<Entry>> fetch,params UIElement[] buttons)
    {
        int offset=0;
        var count=Text("");
        void Load(int next)
        {
            var rows=fetch(next);
            if(next>0&&rows.Count==0){Say(T("No records to show"));return;}
            grid.ItemsSource=rows;offset=next;
            count.Text=rows.Count==0?T("No records to show"):$"{offset+1} – {offset+rows.Count}";
        }
        Load(0);
        return Area(grid,Row(buttons),Row(Btn("Previous",()=>Load(Math.Max(0,offset-100))),count,Btn("Next",()=>Load(offset+100))));
    }
    UIElement Movements(string? id=null)
    {
        var grid=Table("Date and time","Product","Employee","Quantity","Reason","Receipt");
        if(id!=null)grid.Height=330;
        return Box(Paged(grid,offset=>store.Movements(Id,id,offset).Select(x=>
            Line(x,Stamp(x.Occurred),x.Name,x.Employee,Qty(x.Delta,x.Weighted),T(x.Reason),x.Receipt)).ToList()));
    }

    UIElement Orders()
    {
        var grid=Table("Order","Supplier","Created","Status","Items");
        void Details()
        {
            var order=Selected<Purchase>(grid);
            var products=store.Catalog(Id).ToDictionary(x=>x.Id!);
            var lines=Table("Product","Quantity","Unit cost","Expiry");lines.Height=280;
            lines.ItemsSource=order.Items.Select(x=>Line(x,products[x.Product].Name,Qty(x.Quantity,products[x.Product].Weighted),Cash(x.Cost),x.Expiry)).ToList();
            var body=Stack(Text(order.Supplier+"  ·  "+T(order.State)),lines);
            var serials=order.Items.Where(x=>products[x.Product].Serialized).ToDictionary(x=>x.Product,x=>SerialBox());
            if(order.State=="Pending")
                foreach(var item in order.Items.Where(x=>serials.ContainsKey(x.Product)))
                    body.Children.Add(Field(products[item.Product].Name+" × "+item.Quantity+" · "+T("One serial per line"),serials[item.Product]));
            void Finish(bool receive)
            {
                if(!Confirm(T(receive?"Receive all items into inventory?":"Cancel this order?")))return;
                store.FinishOrder(Id,order.Id,receive,receive?new Receiving(serials.ToDictionary(x=>x.Key,x=>ReadCodes(x.Value))):null);
                Front.Close();
                Navigate(page);
            }
            if(order.State=="Pending")body.Children.Add(Row(Btn("Receive stock",()=>Finish(true),true),Btn("Cancel order",()=>Finish(false))));
            Form(T("Order")+" #"+order.Number,body,width:700);
        }
        OnOpen(grid,Details);
        return Box(Paged(grid,offset=>store.Orders(Id,offset).Select(x=>Line(x,x.Number,x.Supplier,Stamp(x.Created),T(x.State),x.Items.Count)).ToList(),
            Allowed("purchasing","New order",NewOrder,true),Btn("View",Details)));
    }

    void NewOrder()
    {
        var suppliers=store.Suppliers(Id);var products=store.Catalog(Id).Where(p=>p.TrackStock).ToList();
        if(products.Count==0||suppliers.Count==0)throw new StoreError("Add products and a supplier first.");
        var vendor=Choice(suppliers.Select(x=>x.Name));
        var product=Choice(products.Select(x=>x.Name+"  ·  "+x.Barcode));
        var quantity=Input("1");var cost=Input();var expiry=Input();
        void Update()
        {
            var p=products[product.SelectedIndex];
            cost.Text=p.Cost?.ToString()??"";
            expiry.Text=p.Expiry??"";
            quantity.Text="1";
        }
        product.SelectionChanged+=(_,_)=>Update();
        Update();
        var rows=new List<Entry>();var grid=Table("Product","Quantity","Unit cost","Expiry");grid.Height=180;
        void AddLine()
        {
            var p=products[product.SelectedIndex];int q=Quantity(quantity,p.Weighted);
            if(q==0||rows.Any(i=>((OrderLine)i.Model).Product==p.Id))throw new StoreError("Choose distinct products and valid quantities.");
            var line=new OrderLine(p.Id!,q,Money(cost),expiry.Text.Trim());
            rows.Add(Line(line,p.Name,Qty(q,p.Weighted),Cash(line.Cost),line.Expiry));
            grid.ItemsSource=rows.ToList();
        }
        void Remove()
        {
            rows.RemoveAll(x=>Equals(x,grid.SelectedItem));grid.ItemsSource=rows.ToList();
        }
        var panel=Stack(Field("Supplier",vendor),Field("Product",product),
            Split(Split(Field("Quantity",quantity),Field("Unit cost",cost)),Field(T("Expiry")+" · YYYY-MM-DD",expiry),1.5),
            Row(Btn("Add line",AddLine),Btn("Remove",Remove)),grid);
        var key=Guid.NewGuid();
        if(Form("New order",panel,()=>store.OrderStock(Id,new(key,suppliers[vendor.SelectedIndex].Id!,
            rows.Select(x=>(OrderLine)x.Model).ToArray())),"Create order",720))Navigate(page);
    }
}
