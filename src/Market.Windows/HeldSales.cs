namespace Market.Windows;

internal sealed partial class Register
{
    void HoldCurrentSale()
    {
        if(commitQuantityEditor?.Invoke()==false||cart.Count==0)return;
        var label=Input(heldLabel.Length==0?DateTime.Now.ToString("HH:mm",Inv):heldLabel);
        if(!Form("Hold sale",Field("Sale reference",label),()=>store.HoldSale(Id,activeHeld,label.Text,cart.Select(x=>x.Item).ToArray()),
            "Hold sale",focus:label))return;
        cart.Clear();pending=null;activeHeld=null;heldLabel="";
        Navigate("Checkout");
    }

    void ResumeSale()
    {
        if(commitQuantityEditor?.Invoke()==false)return;
        if(cart.Count>0)throw new StoreError("Hold or complete the current sale first.");
        var grid=Table("Sale reference","Date and time","Items");
        grid.Height=300;
        void Load()=>grid.ItemsSource=store.HeldSales(Id).Select(x=>Line(x,x.Label,Stamp(x.Updated),x.Items.Length)).ToList();
        Load();
        void Resume()
        {
            var held=Selected<HeldSale>(grid);
            var products=store.Catalog(Id).ToDictionary(x=>x.Id!);
            var lines=held.Items.Select(x=>{
                if(!products.TryGetValue(x.Id,out var p))throw new StoreError("Product not found.");
                if(p.TrackStock&&x.Quantity>p.Stock||p.Expiry!=null&&string.CompareOrdinal(p.Expiry,Today)<0)
                    throw new StoreError("Held sale contains unavailable stock.");
                return new BasketLine(p,x.Quantity);
            }).ToList();
            if(lines.Sum(x=>x.Value)>StoreLimits.SaleTotal)throw new StoreError("Sale total exceeds the limit.");
            if(held.Items.Any(x=>products[x.Id].Price!=x.Price)&&!Confirm(T("Prices changed. Resume with current prices?")))return;
            cart.AddRange(lines);
            activeHeld=held.Id;heldLabel=held.Label;pending=null;
            Front.Close();Navigate("Checkout");
        }
        void Discard()
        {
            var held=Selected<HeldSale>(grid);
            if(Confirm(T("Discard held sale")+"?")){store.DiscardHeldSale(Id,held.Id);Load();}
        }
        Form("Resume sale",Stack(grid,Row(Btn("Resume sale",Resume,true),Btn("Discard held sale",Discard))),width:620);
    }
}
