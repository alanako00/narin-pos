using System.Globalization;

namespace Market.Core;

public sealed partial class Shop
{
    public List<Product> PreviewPrices(string user,PriceBatch request)
    {
        if(!Me(user).Manager)throw new UnauthorizedAccessException();
        if(request.Amount<0||request.Amount>StoreLimits.UnitPrice||request.Products.Length==0||
            request.Products.Distinct().Count()!=request.Products.Length)throw new StoreError("Enter a valid price adjustment.");
        if(request.Method is "decreasePercent" or "margin"&&request.Amount>=100)throw new StoreError("Percentage must be below 100.");
        var catalog=Catalog(user).ToDictionary(p=>p.Id!);
        return request.Products.Select(id=>{
            if(!catalog.TryGetValue(id,out var p))throw new StoreError("Product not found.");
            var n=request.Amount;
            decimal value=request.Method switch
            {
                "increasePercent"=>p.Price*(1+n/100),"decreasePercent"=>p.Price*(1-n/100),
                "increaseFixed"=>p.Price+n,"decreaseFixed"=>p.Price-n,"margin"=>(p.Cost??0)/(1-n/100),
                _=>throw new StoreError("Invalid price adjustment.")
            };
            value=Math.Round(value,0,MidpointRounding.AwayFromZero);
            if(value<1||value>StoreLimits.UnitPrice)throw new StoreError("Check price, cost, stock and minimum values.");
            return p with {Price=(long)value};
        }).ToList();
    }
    public int CompleteStocktake(string user,IReadOnlyList<StockCount> counts)=>Write(db=>{
        Authorize(db,user,true);
        if(counts.Count==0||counts.Count>20000||counts.Select(x=>x.Product).Distinct().Count()!=counts.Count||
            counts.Any(x=>x.Quantity<0||x.Quantity>StoreLimits.Stock))throw new StoreError("Check product quantities and duplicates.");
        var id=Key();
        db.Run("INSERT INTO stocktake VALUES(@p0,@p1,@p2)",id,user,Now.ToString("O"));
        foreach(var count in counts)
        {
            var previous=db.Query("SELECT stock,revision,barcode,name,weighted,cost FROM product WHERE id=@p0 AND track_stock=1",
                r=>(Stock:r.GetInt32(0),Revision:r.GetInt32(1),Barcode:r.GetString(2),Name:r.GetString(3),Weighted:r.GetBoolean(4),Cost:r.GetInt64(5)),count.Product);
            if(previous.Count!=1||previous[0].Revision!=count.Revision)throw new StoreError("Stock or product details changed. Refresh before editing.");
            var p=previous[0];
            if(count.Quantity!=p.Stock && db.Value<long>("SELECT serialized FROM product WHERE id=@p0",count.Product)==1)
                throw new StoreError("Use Serial numbers to change tracked stock.");
            db.Run("UPDATE product SET stock=@p0,revision=revision+1 WHERE id=@p1",count.Quantity,count.Product);
            int delta=count.Quantity-p.Stock;
            long value=Round((decimal)delta*p.Cost,p.Weighted?1000:1);
            db.Run("INSERT INTO stocktake_line VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8)",
                id,count.Product,p.Barcode,p.Name,p.Stock,count.Quantity,p.Weighted,p.Cost,value);
            Move(db,user,count.Product,delta,"Stocktaking");
        }
        Audit(db,user,"Stocktaking",$"{counts.Count} counted products");
        return counts.Count;
    });
    public List<StocktakeSummary> Stocktakes(string user)
    {
        using var db=Open();Authorize(db,user,true);
        return db.Query("""
            SELECT s.id,e.name,s.occurred,(SELECT count(*) FROM stocktake_line WHERE stocktake=s.id)
            FROM stocktake s JOIN employee e ON e.id=s.employee ORDER BY s.occurred DESC
            """,r=>new StocktakeSummary(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt32(3)));
    }
    public List<StocktakeLine> StocktakeDetails(string user,string id)
    {
        using var db=Open();Authorize(db,user,true);
        return db.Query("SELECT barcode,name,previous,actual,weighted,cost,value FROM stocktake_line WHERE stocktake=@p0 ORDER BY name",
            r=>new StocktakeLine(r.GetString(0),r.GetString(1),r.GetInt32(2),r.GetInt32(3),r.GetBoolean(4),r.GetInt64(5),r.GetInt64(6)),id);
    }
    public List<ImportRow> PreviewImport(string user,ImportRequest request)
    {
        if(!Me(user).Manager)throw new UnauthorizedAccessException();
        if(request.Workbook.Length>20_000_000)throw new StoreError("Excel file is too large.");
        using var stream=new MemoryStream(request.Workbook);
        var rows=CatalogExcel.Read(stream);
        var catalog=Catalog(user).ToDictionary(p=>p.Barcode,StringComparer.Ordinal);
        bool defaultTrackStock=GetBusinessSettings().DefaultTrackStock;
        var suppliers=Suppliers(user);var seen=new HashSet<string>(StringComparer.Ordinal);
        var results=new List<ImportRow>();
        static long Money(string value)
        {
            if(!long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out long amount)||amount<0||amount>StoreLimits.UnitPrice)
                throw new StoreError("Check price, cost, stock and minimum values.");
            return amount;
        }
        static int Quantity(string value,bool weighted)
        {
            if(!decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)||amount<0)
                throw new StoreError("Check product quantities and duplicates.");
            if(weighted)amount*=1000;
            if(amount>StoreLimits.Stock||amount!=decimal.Truncate(amount))throw new StoreError("Check product quantities and duplicates.");
            return (int)amount;
        }
        for(int i=0;i<rows.Count;i++)
        {
            var row=rows[i];string Get(string key)=>row.GetValueOrDefault(key,"");
            string code=Get("Barcode"),name=Get("Product");
            try
            {
                if(string.IsNullOrWhiteSpace(code)||!seen.Add(code))throw new StoreError("Missing or duplicate barcode.");
                catalog.TryGetValue(code,out var existing);
                if(existing!=null&&!request.UpdateExisting){results.Add(new(i+2,code,name,"Skipped"));continue;}
                string unit=Get("Unit");
                if(unit.Length>0&&unit!="kg"&&unit!="item")throw new StoreError("Use item or kg as unit.");
                bool weighted=unit.Length==0?existing?.Weighted??false:unit=="kg";
                if(existing!=null&&weighted!=existing.Weighted)throw new StoreError("Product unit cannot be changed.");
                var supplier=Get("Supplier");
                string? supplierId=supplier.Length==0?existing?.Supplier:suppliers.FirstOrDefault(x=>x.Name.Equals(supplier,StringComparison.OrdinalIgnoreCase))?.Id
                    ??throw new StoreError("Supplier not found.");
                Required(name,80);Required(code,64);Required(Get("Category"),40);
                if(Get("Brand").Length>0)Required(Get("Brand"),60);
                string track=Get("Track stock");
                if(track.Length>0&&!track.Equals("yes",StringComparison.OrdinalIgnoreCase)&&!track.Equals("no",StringComparison.OrdinalIgnoreCase))
                    throw new StoreError("Track stock must be yes or no.");
                bool tracked=track.Length==0?existing?.TrackStock??defaultTrackStock:track.Equals("yes",StringComparison.OrdinalIgnoreCase);
                if(existing!=null&&tracked!=existing.TrackStock)throw new StoreError("Stock tracking cannot be changed.");
                var p=new Product(existing?.Id,code,name,Get("Category"),Money(Get("Cost (IQD)")),Money(Get("Price (IQD)")),
                    Quantity(Get("Stock"),weighted),Get("Minimum").Length==0?existing?.Minimum??0:Quantity(Get("Minimum"),weighted),
                    supplierId,existing?.Art??"box",existing?.Revision??0,Get("Brand").Length==0?existing?.Brand??"":Get("Brand"),
                    weighted,Get("Expiry").Length==0?existing?.Expiry:CatalogExcel.ExpiryDate(Get("Expiry")),"Excel import",
                    Get("Unit label").Length==0?existing?.UnitLabel??"":Get("Unit label"),tracked,existing?.Serialized??false);
                if(p.Serialized && p.Stock!=existing!.Stock)throw new StoreError("Use Serial numbers to change tracked stock.");
                if(p.UnitLabel.Length>24||(!p.TrackStock&&(p.Stock!=0||p.Minimum!=0||p.Weighted||p.Expiry!=null||p.Supplier!=null)))
                    throw new StoreError("Check service stock and unit.");
                if(p.Price<1)throw new StoreError("Check price, cost, stock and minimum values.");
                results.Add(new(i+2,code,name,existing==null?"New product":"Update product",p));
            }
            catch(StoreError ex){results.Add(new(i+2,code,name,"Error",null,ex.Message));}
        }
        return results;
    }
}
