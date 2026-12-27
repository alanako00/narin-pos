namespace Market.Windows;

internal sealed partial class Register
{
    UIElement VariantsPage()
    {
        var products=store.Catalog(Id).Where(p=>p.TrackStock).ToList();
        var variants=products.Where(p=>p.Family!=null).OrderBy(p=>p.Family).ThenBy(p=>p.Choice).ToList();
        var families=variants.Select(x=>x.Family!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var family=Choice(families.Prepend(T("All groups")),0,180);
        var query=Input("",200);
        var grid=Table("Product group","Option","Product","Barcode","In stock","Price (IQD)");
        void Filter()=>grid.ItemsSource=variants.Where(p=>Matches(p,query.Text)&&
                (family.SelectedIndex<=0||string.Equals(p.Family,families[family.SelectedIndex-1],StringComparison.OrdinalIgnoreCase)))
            .Select(p=>Line(p,p.Family,p.Choice,p.Name,p.Barcode,Qty(p.Stock,p.Weighted,p.UnitLabel),Cash(p.Price))).ToList();
        family.SelectionChanged+=(_,_)=>Filter();
        query.TextChanged+=(_,_)=>Filter();
        Filter();
        void Edit(bool create,Product? existing=null)
        {
            var candidates=products.Where(p=>existing==null?p.Family==null:p.Id==existing.Id).ToList();
            if(!create&&candidates.Count==0)throw new StoreError("Choose a stock-tracked product.");
            var product=Choice(candidates.Select(p=>p.Name+" · "+p.Barcode));
            product.IsEnabled=existing==null;
            var group=Choice(families,-1);
            group.IsEditable=true;
            group.Text=existing?.Family??(family.SelectedIndex>0?families[family.SelectedIndex-1]:"");
            var option=Input(existing?.Choice??"");
            var barcode=Input();var category=Input();var price=Input();var cost=Input("0");var stock=Input("0");
            var body=Stack(Field("Product group",group),Field("Option",option),Text(T("For example, Blue / Medium"),13,Muted));
            if(create)
            {
                barcode.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;category.Focus();}};
                Add(body,Split(Field("Barcode",barcode),Field("Category",category)),
                    Split(Field("Unit cost (IQD)",cost),Field("Sale price (IQD)",price)),Field("Stock on hand",stock));
            }
            else body.Children.Add(Field("Product",product));
            if(Form(create?"New variant":existing==null?"Link product":"Edit variant",body,()=>{
                var input=create?new VariantInput(group.Text,option.Text,null,barcode.Text,category.Text,Money(cost),Money(price),Quantity(stock,false)):
                    new VariantInput(group.Text,option.Text,candidates[product.SelectedIndex].Id);
                store.SaveVariant(Id,input);
            },"Save",580))Navigate(page);
        }
        void Unlink()
        {
            var p=Selected<Product>(grid);
            if(!Confirm(T("Remove from group and keep this product in inventory?")))return;
            store.UnlinkVariant(Id,p.Id!);
            Navigate(page);
        }
        void Open()=>ProductForm(Selected<Product>(grid));
        OnOpen(grid,Open);
        return Box(Area(grid,Stack(Row(Text(T("Search")),query,family),
            Row(Btn("New variant",()=>Edit(true),true),Btn("Link product",()=>Edit(false)),
                Btn("Edit variant",()=>Edit(false,Selected<Product>(grid))),Btn("Edit product",Open),Btn("Unlink",Unlink)))));
    }

    bool AddWarranty(Receipt sale)
    {
        var eligible=sale.Items!.Where(i=>i.Quantity>i.Returned&&i.WarrantyUntil==null).ToList();
        var line=Choice(eligible.Select(x=>x.Name+" · "+x.Barcode));
        var months=Input("12");
        return Form("Add warranty",Stack(Text(T("Receipt")+" #"+sale.Number+" · "+Stamp(sale.Occurred)),
            Field("Product",line),Field("Warranty months",months),Text(T("Coverage starts on the sale date."),13,Muted)),
            ()=>store.SaveWarranty(Id,new(eligible[line.SelectedIndex].Id,Quantity(months,false),sale.Id)),"Save");
    }

    UIElement WarrantiesPage()
    {
        var data=store.Warranties(Id);
        var products=store.Catalog(Id).OrderBy(p=>p.DisplayName).ToList();
        var query=Input("",230);
        string[] states=["All","Active","Expiring soon","Expired","Returned"];
        var status=Choice(states.Select(T),0,155);
        var grid=Table("Status","Warranty until","Receipt","Day","Product","Serial number","Qty","Customer");
        void Filter()=>grid.ItemsSource=data.Where(x=>(status.SelectedIndex<=0||states[status.SelectedIndex]==x.Status)&&
            string.Join(" ",x.Name,x.Barcode,x.Serial,x.Customer,"#"+x.Number).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase))
            .Select(x=>Line(x,T(x.Status),x.Expires,"#"+x.Number,x.Day,x.Name,x.Serial,Qty(x.Quantity,x.Weighted),x.Customer)).ToList();
        Filter();query.TextChanged+=(_,_)=>Filter();status.SelectionChanged+=(_,_)=>Filter();
        void Open()=>ShowReceipt(store.Details(Id,Selected<WarrantyRow>(grid).Receipt),false);
        OnOpen(grid,Open);
        void Terms()
        {
            if(products.Count==0)throw new StoreError("Select a product.");
            var product=Choice(products.Select(p=>p.DisplayName+" · "+p.Barcode+" · "+p.WarrantyMonths));
            var months=Input();
            void Fill()=>months.Text=products[product.SelectedIndex].WarrantyMonths.ToString(Inv);
            Fill();product.SelectionChanged+=(_,_)=>Fill();
            if(Form("Product warranties",Stack(Field("Product",product),Field("Warranty months",months),
                Text(T("Use 0 to stop coverage for future sales. Existing warranties stay valid."),13,Muted)),
                ()=>store.SaveWarranty(Id,new(products[product.SelectedIndex].Id!,Quantity(months,false))),"Save",560))Navigate(page);
        }
        return Box(Area(grid,Stack(Row(Text(T("Search")),query,status,Btn("View",Open)),
            Row(Btn("Product warranties",Terms,true),Btn("Receipts",()=>Navigate("Receipts")),Btn("Refresh",()=>Navigate(page))),
            Text(T("Set warranty months for future sales or add a warranty from a receipt."),13,Muted))));
    }

    UIElement RemindersPage()
    {
        var data=store.DebtReminders(Id);
        var query=Input("",205);
        string[] states=["All","Overdue","Due today","Upcoming"];
        var status=Choice(states.Select(T),0,145);
        var grid=Table("Status","Reminder date","Customer","Phone","Outstanding","Receipt","Day","Source");
        void Filter()=>grid.ItemsSource=data.Where(x=>(status.SelectedIndex<=0||states[status.SelectedIndex]==x.Status)&&
            (x.Name+" "+x.Phone+" #"+x.Number).Contains(query.Text.Trim(),StringComparison.OrdinalIgnoreCase))
            .Select(x=>Line(x,T(x.Status),x.Due,x.Name,x.Phone,Cash(x.Outstanding),"#"+x.Number,x.Day,T(x.Source))).ToList();
        Filter();query.TextChanged+=(_,_)=>Filter();status.SelectionChanged+=(_,_)=>Filter();
        void Open()=>ShowReceipt(store.Details(Id,Selected<DebtReminder>(grid).Receipt),false);
        OnOpen(grid,Open);
        void Edit()
        {
            var row=Selected<DebtReminder>(grid);
            var date=new DatePicker{SelectedDate=DateTime.ParseExact(row.Due,"yyyy-MM-dd",Inv),
                DisplayDateStart=DateTime.ParseExact(row.Day,"yyyy-MM-dd",Inv)};
            var reset=Tick("Use invoice due date or 30 days after sale");
            reset.Checked+=(_,_)=>date.IsEnabled=false;
            reset.Unchecked+=(_,_)=>date.IsEnabled=true;
            if(Form("Reminder date",Stack(Text(row.Name+" · #"+row.Number),date,reset),()=>{
                var due=reset.IsChecked==true?null:date.SelectedDate?.ToString("yyyy-MM-dd",Inv)??throw new StoreError("Choose a valid date range.");
                store.SetReminder(Id,new(row.Receipt,due));
            }))Navigate(page);
        }
        void Pay()
        {
            var row=Selected<DebtReminder>(grid);
            if(RecordRepayment(row.Customer,row.Name))Navigate(page);
        }
        return Box(Area(grid,Stack(Row(Text(T("Search")),query,status,Btn("Refresh",()=>Navigate(page))),
            Row(Btn("Record repayment",Pay,true),Btn("Reminder date",Edit),Btn("View",Open)),
            Text(T("Reminders are local. Account repayments apply to the oldest credit sales first."),13,Muted))));
    }
}
