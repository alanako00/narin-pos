using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Market.Core.Modules.Products;

internal sealed class ProductsModule(StoreDatabase store, IStockPosting stock, IEmployees employees, ISettings settings, ISuppliers supplierDirectory, IFeaturePolicy features) : IProducts, IProductSetup
{
    public List<Product> Catalog(string user)
    {
        using var db = store.Open();
        var manager = Authorize(db, user).Manager;
        return db.Query("""
            SELECT id,barcode,name,category,cost,price,stock,minimum,supplier,art,revision,brand,weighted,expiry,unit_label,track_stock,serialized,
                v.family,v.choice,COALESCE(w.months,0)
            FROM product p LEFT JOIN business_settings b ON b.singleton=1
            LEFT JOIN variant v ON v.product=p.id AND b.product_variants=1
            LEFT JOIN warranty_rule w ON w.product=p.id AND b.warranty_tracking=1 ORDER BY p.rowid
            """, r => new Product(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                manager ? r.GetInt64(4) : null, r.GetInt64(5), r.GetInt32(6), r.GetInt32(7),
                manager && !r.IsDBNull(8) ? r.GetString(8) : null, r.GetString(9), r.GetInt32(10), r.GetString(11), r.GetBoolean(12), r.IsDBNull(13) ? null : r.GetString(13),
                UnitLabel:r.GetString(14),TrackStock:r.GetBoolean(15),Serialized:r.GetBoolean(16),
                Family:r.IsDBNull(17)?null:r.GetString(17),Choice:r.IsDBNull(18)?null:r.GetString(18),WarrantyMonths:r.GetInt32(19)));
    }

    public string SaveProduct(string user, Product p) => store.Write(db =>
    {
        Authorize(db, user, true);
        return SaveProduct(db,user,p);
    });

    public int SaveProducts(string user,IReadOnlyList<Product> products)=>store.Write(db=>{
        Authorize(db,user,true);
        if(products.Count==0||products.Count>20000||products.Any(p=>p==null||string.IsNullOrWhiteSpace(p.Barcode))||products.Select(p=>p.Barcode.Trim()).Distinct(StringComparer.Ordinal).Count()!=products.Count||
            products.Where(p=>p.Id!=null).Select(p=>p.Id).Distinct().Count()!=products.Count(p=>p.Id!=null))
            throw new StoreError("Check product quantities and duplicates.");
        foreach(var product in products)SaveProduct(db,user,product);
        return products.Count;
    });

    string SaveProduct(SqliteConnection db,string user,Product p)
    {
        if (p.Cost is null or < 0 or > StoreLimits.UnitPrice || p.Price is < 1 or > StoreLimits.UnitPrice ||
            p.Stock is < 0 or > StoreLimits.Stock || p.Minimum is < 0 or > StoreLimits.Stock)
            throw new StoreError("Check price, cost, stock and minimum values.");
        if(!p.TrackStock&&(p.Stock!=0||p.Minimum!=0||p.Weighted||!string.IsNullOrWhiteSpace(p.Expiry)||p.Supplier!=null))
            throw new StoreError("Services do not use stock, expiry, supplier or kilogram units.");
        p = p with { Expiry = Expiry(p.Expiry), Brand = string.IsNullOrWhiteSpace(p.Brand) ? "" : Required(p.Brand, 60),
            UnitLabel=p.Weighted?"":string.IsNullOrWhiteSpace(p.UnitLabel)?"":Required(p.UnitLabel,24) };
        store.Audit(db, user, p.Id == null ? "New product" : "Edit product", $"{p.Barcode} · {p.Name} · {p.Price} IQD");
        if (p.Id == null && p.Serialized) throw new StoreError("Save the product first, then assign serial numbers in Inventory.");
        if (p.Id == null) return InsertProduct(db, user, p, "box");
        var oldStock = db.Value<long>("SELECT stock FROM product WHERE id=@p0", p.Id);
        if (oldStock != p.Stock && db.Value<long>("SELECT serialized FROM product WHERE id=@p0",p.Id)==1)
            throw new StoreError("Use Serial numbers to change tracked stock.");
        if (db.Run("""
            UPDATE product SET name=@p0,barcode=@p1,category=@p2,cost=@p3,price=@p4,stock=@p5,
                minimum=@p6,supplier=@p7,brand=@p10,expiry=@p11,unit_label=@p13,revision=revision+1 WHERE id=@p8 AND revision=@p9 AND weighted=@p12 AND track_stock=@p14
            """, Required(p.Name), Required(p.Barcode, 64), Required(p.Category, 40), p.Cost, p.Price,
            p.Stock, p.Minimum, p.Supplier, p.Id, p.Revision, p.Brand, p.Expiry, p.Weighted,p.UnitLabel,p.TrackStock) != 1)
            throw new StoreError("Stock or product details changed. Refresh before editing.");
        stock.Move(db, user, p.Id, p.Stock - oldStock, string.IsNullOrWhiteSpace(p.Reason) ? "Adjustment" : Required(p.Reason, 120));
        return p.Id;
    }

    public string InsertProduct(SqliteConnection db, string user, Product p, string art)
    {
        var id = Key();
        db.Run("""
            INSERT INTO product(id,barcode,name,category,cost,price,stock,minimum,supplier,art,brand,weighted,expiry,unit_label,track_stock)
            VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7,@p8,@p9,@p10,@p11,@p12,@p13,@p14)
            """, id, Required(p.Barcode, 64), Required(p.Name), Required(p.Category, 40),
            p.Cost, p.Price, p.Stock, p.Minimum, p.Supplier, art, p.Brand, p.Weighted, p.Expiry,p.UnitLabel,p.TrackStock);
        stock.Move(db, user, id, p.Stock, "Opening stock");
        return id;
    }

    public int RenameGroup(string user, Rename input) => store.Write(db =>
    {
        Authorize(db, user, true);
        var field = input.Field switch { "brand" => "brand", "category" => "category", _ => throw new StoreError("Unknown field.") };
        var size = field == "brand" ? 60 : 40;
        var count = db.Run($"UPDATE product SET {field}=@p0,revision=revision+1 WHERE {field}=@p1",
            Required(input.After, size), Required(input.Before, size));
        store.Audit(db, user, "Rename " + field, $"{input.Before} → {input.After} ({count})");
        return count;
    });

    public List<Product> PreviewPrices(string user,PriceBatch request)
    {
        if(!employees.Me(user).Manager)throw new UnauthorizedAccessException();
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

    public List<ImportRow> PreviewImport(string user,ImportRequest request)
    {
        if(!employees.Me(user).Manager)throw new UnauthorizedAccessException();
        if(request.Workbook.Length>20_000_000)throw new StoreError("Excel file is too large.");
        using var stream=new MemoryStream(request.Workbook);
        var rows=CatalogExcel.Read(stream);
        var catalog=Catalog(user).ToDictionary(p=>p.Barcode,StringComparer.Ordinal);
        bool defaultTrackStock=settings.GetBusinessSettings().DefaultTrackStock;
        var suppliers=supplierDirectory.Suppliers(user);var seen=new HashSet<string>(StringComparer.Ordinal);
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

    public byte[]? ProductImage(string user,string product)
    {
        using var db=store.Open();
        Authorize(db,user);
        return db.Value<byte[]>("SELECT image FROM product_image WHERE product=@p0",product);
    }
    public void SaveProductImage(string user,string product,byte[]? image)=>store.Write(db=>{
        Authorize(db,user,true);
        if(db.Value<long>("SELECT count(*) FROM product WHERE id=@p0",product)!=1)
            throw new StoreError("Product not found.");
        if(image==null)db.Run("DELETE FROM product_image WHERE product=@p0",product);
        else
        {
            if(image.Length is <1 or >1048576)throw new StoreError("Image must be smaller than 1 MB.");
            db.Run("INSERT INTO product_image VALUES(@p0,@p1) ON CONFLICT(product) DO UPDATE SET image=excluded.image",product,image);
        }
        return true;
    });

    // Each option is a separate, ordinary catalog product with its own barcode and stock.
    public string SaveVariant(string user,VariantInput input)=>store.Write(db=>{
        features.Require(db,user,Feature.Variants);
        var family=Required(input.Family,60);
        var choice=Required(input.Choice,60);
        if(db.Value<long>("SELECT EXISTS(SELECT 1 FROM variant WHERE family=@p0 AND choice=@p1 AND product IS NOT @p2)",
            family,choice,input.Product)!=0)throw new StoreError("This option already exists in the group.");
        var id=input.Product;
        if(id==null)
        {
            var name=Required(family+" · "+choice);
            id=SaveProduct(db,user,new Product(null,Required(input.Barcode,64),name,Required(input.Category,40),
                input.Cost,input.Price,input.Stock,0,null));
        }
        else if(db.Value<long>("SELECT count(*) FROM product WHERE id=@p0 AND track_stock=1",id)!=1)
            throw new StoreError("Choose a stock-tracked product.");
        // Only rename labels generated by the variant form. Keep custom catalog names.
        var oldName=db.Value<string>("""
            SELECT v.family || ' · ' || v.choice FROM variant v JOIN product p ON p.id=v.product
            WHERE v.product=@p0 AND p.name=v.family || ' · ' || v.choice
            """,id);
        if(oldName!=null)
            db.Run("UPDATE product SET name=@p0 WHERE id=@p1",Required(family+" · "+choice),id);
        db.Run("""
            INSERT INTO variant(product,family,choice) VALUES(@p0,@p1,@p2)
            ON CONFLICT(product) DO UPDATE SET family=excluded.family,choice=excluded.choice
            """,id,family,choice);
        db.Run("UPDATE product SET revision=revision+1 WHERE id=@p0",id);
        store.Audit(db,user,"Product variants",$"{id} · {family} · {choice}");
        return id;
    });

    public void UnlinkVariant(string user,string product)=>store.Write(db=>{
        features.Require(db,user,Feature.Variants);
        if(db.Run("DELETE FROM variant WHERE product=@p0",product)!=1)throw new StoreError("Product not found.");
        db.Run("UPDATE product SET revision=revision+1 WHERE id=@p0",product);
        store.Audit(db,user,"Unlink variant",product);
        return true;
    });
}
