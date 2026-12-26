using Microsoft.Win32;

namespace Market.Windows;

internal sealed partial class Register
{
    void StocktakeHistory()
    {
        var grid=Table("Date and time","Employee","Counted products");grid.Height=320;
        grid.ItemsSource=store.Stocktakes(Id).Select(x=>Line(x,Stamp(x.Occurred),x.Employee,x.Products)).ToList();
        void View()
        {
            var session=Selected<StocktakeSummary>(grid);
            var detail=Table("Product","Barcode","Recorded stock","Actual count","Difference","Unit cost","Cost difference");detail.Height=360;
            detail.ItemsSource=store.StocktakeDetails(Id,session.Id).Select(x=>Line(x,x.Name,x.Barcode,Qty(x.Previous,x.Weighted),
                Qty(x.Actual,x.Weighted),Qty(x.Actual-x.Previous,x.Weighted),Cash(x.Cost),Cash(x.Value))).ToList();
            Form("Stocktake details",Stack(Text(Stamp(session.Occurred)+" · "+session.Employee),detail),width:950);
        }
        OnOpen(grid,View);Form("Stocktake history",Stack(grid,Btn("View",View,true)),width:700);
    }
    void InvalidateCartProducts(IEnumerable<string?> products)
    {
        var ids=products.ToHashSet();
        if(cart.RemoveAll(x=>ids.Contains(x.Product.Id))>0){pending=null;Say(T("Edited item removed from current sale. Scan it again."));}
    }
    void BulkPrices(List<Product> selected)
    {
        var products=store.Catalog(Id);var suppliers=store.Suppliers(Id);
        var scope=Choice(new[]{"Selected products","All products","Category","Brand","Supplier"}.Select(T),selected.Count>0?0:1);
        var group=Choice([]);
        var methods=new[]{"Increase by percentage","Decrease by percentage","Increase by IQD","Decrease by IQD","Target gross margin (%)"};
        var method=Choice(methods.Select(T));
        var amount=Input("10");
        var grid=Table("Product","Barcode","Old price","New price");grid.Height=350;
        var status=Text("",15,Green,true);
        var changes=new List<Product>();
        List<Product> Scope()=>scope.SelectedIndex switch
        {
            0=>selected,1=>products,2=>products.Where(p=>p.Category==(string?)group.SelectedItem).ToList(),
            3=>products.Where(p=>p.Brand==(string?)group.SelectedItem).ToList(),
            4=>group.SelectedIndex<0?[]:products.Where(p=>p.Supplier==suppliers[group.SelectedIndex].Id).ToList(),_=>[]
        };
        void Groups()
        {
            group.ItemsSource=scope.SelectedIndex switch
            {
                2=>products.Select(x=>x.Category).Distinct().Order().ToList(),
                3=>products.Select(x=>x.Brand).Distinct().Where(x=>x.Length>0).Order().ToList(),
                4=>suppliers.Select(x=>x.Name).ToList(),_=>[]
            };
            group.IsEnabled=scope.SelectedIndex>=2;group.SelectedIndex=0;
        }
        void Invalidate(){changes.Clear();grid.ItemsSource=null;status.Text=T("Preview changes");}
        scope.SelectionChanged+=(_,_)=>{Groups();Invalidate();};
        group.SelectionChanged+=(_,_)=>Invalidate();method.SelectionChanged+=(_,_)=>Invalidate();amount.TextChanged+=(_,_)=>Invalidate();
        Groups();
        void Preview()
        {
            if(!decimal.TryParse(amount.Text,NumberStyles.AllowDecimalPoint,Inv,out var n)||n<0||n>StoreLimits.UnitPrice)
                throw new StoreError("Enter a valid price adjustment.");
            if((method.SelectedIndex==1||method.SelectedIndex==4)&&n>=100)throw new StoreError("Percentage must be below 100.");
            var rows=Scope();
            if(rows.Count==0)throw new StoreError("Select products first.");
            string[] keys=["increasePercent","decreasePercent","increaseFixed","decreaseFixed","margin"];
            var proposed=store.PreviewPrices(Id,new(rows.Select(x=>x.Id!).ToArray(),keys[method.SelectedIndex],n));
            changes=proposed;
            grid.ItemsSource=rows.Zip(proposed,(a,b)=>Line(b,b.Name,b.Barcode,Cash(a.Price),Cash(b.Price))).ToList();
            status.Text=changes.Count+" "+T("Products");
        }
        if(Form("Bulk price updates",Stack(Split(Field("Scope",scope),Field("Group",group)),
            Split(Field("Adjustment",method),Field("Amount",amount)),Row(Btn("Preview changes",Preview,true),status),grid),()=>{
                if(changes.Count==0)throw new StoreError("Preview changes first.");
                if(!Confirm(T("Apply price changes")+"?"))throw new StoreError("Cancelled");
                store.SaveProducts(Id,changes);InvalidateCartProducts(changes.Select(x=>x.Id));
            },"Apply price changes",850))Navigate("Inventory");
    }

    void Stocktaking()
    {
        var products=store.Catalog(Id).Where(p=>p.TrackStock).ToList();
        var lookup=products.ToDictionary(p=>p.Barcode,StringComparer.Ordinal);
        var counts=new Dictionary<string,int>();
        var product=Choice(products.Select(p=>p.Name+" · "+p.Barcode));
        var barcode=Input();var count=Input("0");
        var grid=Table("Product","Barcode","Recorded stock","Actual count","Difference","Cost difference");grid.Height=330;
        var status=Text("",15,Green,true);

        void Refresh()
        {
            var rows=products.Where(p=>counts.ContainsKey(p.Id!)).Select(p=>(Product:p,Count:counts[p.Id!])).ToList();
            grid.ItemsSource=rows.Select(x=>{
                int diff=x.Count-x.Product.Stock;
                long value=RegisterInput.Value(Math.Abs(diff),x.Product.Cost??0,x.Product.Weighted)*Math.Sign(diff);
                return Line(x.Product,x.Product.Name,x.Product.Barcode,Qty(x.Product.Stock,x.Product.Weighted),
                    Qty(x.Count,x.Product.Weighted),Qty(diff,x.Product.Weighted),Cash(value));
            }).ToList();
            status.Text=T("Counted products")+" · "+rows.Count;
        }
        void Set(Product p,int quantity)
        {
            if(quantity<0||quantity>StoreLimits.Stock)throw new StoreError("Check product quantities and duplicates.");
            counts[p.Id!]=quantity;Refresh();
        }
        string Scan(string code)
        {
            if(!lookup.TryGetValue(code.Trim(),out var p))throw new StoreError("Barcode not found.");
            if(p.Weighted)
            {
                var weight=Input(Units(counts.GetValueOrDefault(p.Id!),true));
                if(!Form(p.Name,Field("Actual count (kg)",weight),()=>Set(p,Quantity(weight,true)),"Save",focus:weight))return T("Cancelled");
            }
            else Set(p,counts.GetValueOrDefault(p.Id!)+1);
            return p.Name+" · "+Qty(counts[p.Id!],p.Weighted);
        }
        barcode.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Guard(()=>{Scan(barcode.Text);barcode.Clear();});}};
        product.SelectionChanged+=(_,_)=>{if(product.SelectedIndex>=0){var p=products[product.SelectedIndex];count.Text=Units(counts.GetValueOrDefault(p.Id!),p.Weighted);}};
        grid.SelectionChanged+=(_,_)=>{if(grid.SelectedItem is Entry {Model:Product p})product.SelectedIndex=products.FindIndex(x=>x.Id==p.Id);};
        Refresh();
        if(Form("Stocktaking",Stack(Text(T("Count only products you have physically checked.")),Field("Barcode",barcode),
            Row(Btn("Scan with camera",()=>ScanCamera(Scan,()=>status.Text,true)),Btn("Device scanner",()=>ScanCamera(Scan,()=>status.Text,false))),
            Split(Field("Product",product),Field("Actual count",count)),Row(Btn("Set count",()=>{
                if(product.SelectedIndex<0)throw new StoreError("Select a product.");
                var p=products[product.SelectedIndex];Set(p,Quantity(count,p.Weighted));
            },true),Btn("Remove",()=>{counts.Remove(Selected<Product>(grid).Id!);Refresh();}),status),grid),()=>{
                if(counts.Count==0)throw new StoreError("Enter at least one count.");
                if(!Confirm(T("Complete stocktaking")+"?"))throw new StoreError("Cancelled");
                store.CompleteStocktake(Id,products.Where(p=>counts.ContainsKey(p.Id!)).Select(p=>new StockCount(p.Id!,p.Revision,counts[p.Id!])).ToList());
                InvalidateCartProducts(counts.Keys);
            },"Complete stocktaking",950,barcode))Navigate("Inventory");
    }

    void ImportExcel()
    {
        var path=Input();var update=Tick("Update existing products by barcode");
        var grid=Table("Row","Barcode","Product","Stock","Price (IQD)","Action");grid.Height=380;
        var status=Text("",14,Muted);
        var valid=new List<Product>();bool ready=false;
        void Template()
        {
            var dialog=new SaveFileDialog{Filter="Excel workbook|*.xlsx",FileName="Narin-products.xlsx",AddExtension=true,DefaultExt=".xlsx"};
            if(dialog.ShowDialog(Front)==true)File.WriteAllBytes(dialog.FileName,CatalogExcel.Template());
        }
        void Choose()
        {
            var dialog=new OpenFileDialog{Filter="Excel workbook|*.xlsx",CheckFileExists=true};
            if(dialog.ShowDialog(Front)==true){path.Text=dialog.FileName;Preview();}
        }
        void Invalidate(){ready=false;valid.Clear();grid.ItemsSource=null;status.Text=T("Preview changes first.");}
        path.TextChanged+=(_,_)=>Invalidate();update.Checked+=(_,_)=>Invalidate();update.Unchecked+=(_,_)=>Invalidate();
        void Preview()
        {
            Invalidate();
            if(new FileInfo(path.Text.Trim()).Length>20_000_000)throw new StoreError("Excel file is too large.");
            var rows=store.PreviewImport(Id,new(File.ReadAllBytes(path.Text.Trim()),update.IsChecked==true));
            var entries=rows.Select(x=>Line(x,x.Row,x.Barcode,x.Name,
                x.Product==null?"":Qty(x.Product.Stock,x.Product.Weighted),
                x.Product==null?"":Cash(x.Product.Price),T(x.Error??x.Action))).ToList();
            valid=rows.Where(x=>x.Product!=null).Select(x=>x.Product!).ToList();
            int errors=rows.Count(x=>x.Error!=null),skipped=rows.Count(x=>x.Action=="Skipped");
            grid.ItemsSource=entries;ready=errors==0&&valid.Count>0;
            status.Text=$"{T("Products")} {valid.Count} · {T("Skipped")} {skipped} · {T("Errors")} {errors}";
        }
        if(Form("Import Excel",Stack(Text(T("Download the template. Format barcode cells as text. Stock is an absolute count.")),
            Field("Excel workbook",Area(path,side:Btn("Choose file",Choose),dock:Dock.Right)),update,
            Row(Btn("Download template",Template),Btn("Preview changes",Preview,true),status),grid),()=>{
                if(!ready)throw new StoreError("Preview a valid workbook first.");
                if(!Confirm(T("Import products")+"?"))throw new StoreError("Cancelled");
                store.SaveProducts(Id,valid);InvalidateCartProducts(valid.Select(x=>x.Id));
            },"Import products",950))Navigate("Inventory");
    }
}
