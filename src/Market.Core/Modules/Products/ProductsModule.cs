using System.Globalization;

namespace Market.Core.Modules.Products;

internal sealed class ProductsModule(IStoreTransactions store, IStockPosting stock, ISettings settings, ISuppliers supplierDirectory, IFeaturePolicy features) : IProducts, IProductSetup
{
    public List<Product> Catalog(string user)
    {
        using var db = store.Open(snapshot: true);
        var manager = Permitted(db, Authorize(db, user), "products");
        return ProductsData.Catalog(db, manager);
    }

    public ExpirySummary ExpiryCounts(string user)
    {
        using var db = store.Open();
        Authorize(db, user);
        RequireFeature(db, "expiryAlerts");
        var today = store.Now;
        return ProductsData.ExpiryCounts(db, Day(today), Day(today.AddDays(db.Plan.Rules.ExpiryWarningDays)));
    }

    public string SaveProduct(string user, Product p) => store.Write(db =>
    {
        Demand(db, user, "products");
        return SaveProduct(db, user, p);
    });

    public int SaveProducts(string user, IReadOnlyList<Product> products) => store.Write(db =>
    {
        Demand(db, user, "products");
        if (products.Count == 0 || products.Count > 20000 || products.Any(p => p == null || string.IsNullOrWhiteSpace(p.Barcode)) || products.Select(p => p.Barcode.Trim()).Distinct(StringComparer.Ordinal).Count() != products.Count ||
            products.Where(p => p.Id != null).Select(p => p.Id).Distinct().Count() != products.Count(p => p.Id != null))
            throw new StoreError("Check product quantities and duplicates.");
        var staff = Authorize(db,user);
        if (!db.Enabled("catalogImport") || !Permitted(db,staff,"catalogImport"))
        {
            Demand(db,user,"bulkPrices");
            var existing = ProductsData.Catalog(db,true).ToDictionary(p=>p.Id!);
            foreach (var p in products)
                if (p.Id == null || !existing.TryGetValue(p.Id,out var original) || p != original with { Price=p.Price })
                    throw new UnauthorizedAccessException();
        }
        foreach (var product in products) SaveProduct(db, user, product);
        return products.Count;
    });

    string SaveProduct(StoreSession db, string user, Product p)
    {
        if (p.Cost is null or < 0 or > StoreLimits.UnitPrice || p.Price is < 1 or > StoreLimits.UnitPrice ||
            p.Stock is < 0 or > StoreLimits.Stock || p.Minimum is < 0 or > StoreLimits.Stock)
            throw new StoreError("Check price, cost, stock and minimum values.");
        if (!p.TrackStock && (p.Stock != 0 || p.Minimum != 0 || p.Weighted || !string.IsNullOrWhiteSpace(p.Expiry) || p.Supplier != null))
            throw new StoreError("Services do not use stock, expiry, supplier or kilogram units.");
        p = p with
        {
            Barcode = Required(p.Barcode, 64),
            Name = Required(p.Name),
            Category = Required(p.Category, 40),
            Expiry = Expiry(p.Expiry),
            Brand = string.IsNullOrWhiteSpace(p.Brand) ? "" : Required(p.Brand, 60),
            UnitLabel = p.Weighted ? "" : string.IsNullOrWhiteSpace(p.UnitLabel) ? "" : Required(p.UnitLabel, 24)
        };
        if ((p.Id != null || p.Supplier != null) &&
            (!db.Enabled("purchasing") || !Permitted(db, Authorize(db, user), "purchasing")))
        {
            var saved = p.Id == null ? null : ProductsData.Supplier(db, p.Id);
            if (p.Supplier != null && p.Supplier != saved) throw new UnauthorizedAccessException();
            p = p with { Supplier = saved };
        }
        store.Audit(db, user, p.Id == null ? "New product" : "Edit product", $"{p.Barcode} · {p.Name} · {p.Price} IQD");
        if (p.Id == null && p.Serialized) throw new StoreError("Save the product first, then assign serial numbers in Inventory.");
        if (p.Id == null) return InsertProduct(db, user, p, "box");
        var oldStock = ProductsData.Stock(db, p);
        if (oldStock != p.Stock && ProductsData.Serialized(db, p) == 1)
            throw new StoreError("Use Serial numbers to change tracked stock.");
        if (ProductsData.UpdateProduct(db, p) != 1)
            throw new StoreError("Stock or product details changed. Refresh before editing.");
        stock.Move(db, user, p.Id, p.Stock - oldStock, string.IsNullOrWhiteSpace(p.Reason) ? "Adjustment" : Required(p.Reason, 120));
        return p.Id;
    }

    public string InsertProduct(StoreSession db, string user, Product p, string art)
    {
        var id = Key();
        ProductsData.InsertProduct(db, id, p, art);
        stock.Move(db, user, id, p.Stock, "Opening stock");
        return id;
    }

    public int RenameGroup(string user, Rename input) => store.Write(db =>
    {
        Demand(db, user, "products");
        var field = input.Field switch { "brand" => "brand", "category" => "category", _ => throw new StoreError("Unknown field.") };
        var size = field == "brand" ? 60 : 40;
        var count = ProductsData.RenameGroup(db, field, Required(input.After, size), Required(input.Before, size));
        store.Audit(db, user, "Rename " + field, $"{input.Before} → {input.After} ({count})");
        return count;
    });

    public List<Product> PreviewPrices(string user, PriceBatch request)
    {
        using var db = store.Open();
        Demand(db,user,"bulkPrices");
        if (request.Amount < 0 || request.Amount > StoreLimits.UnitPrice || request.Products.Length == 0 ||
            request.Products.Distinct().Count() != request.Products.Length) throw new StoreError("Enter a valid price adjustment.");
        if (request.Method is "decreasePercent" or "margin" && request.Amount >= 100) throw new StoreError("Percentage must be below 100.");
        var catalog = Catalog(user).ToDictionary(p => p.Id!);
        return request.Products.Select(id =>
        {
            if (!catalog.TryGetValue(id, out var p)) throw new StoreError("Product not found.");
            var n = request.Amount;
            decimal value = request.Method switch
            {
                "increasePercent" => p.Price * (1 + n / 100),
                "decreasePercent" => p.Price * (1 - n / 100),
                "increaseFixed" => p.Price + n,
                "decreaseFixed" => p.Price - n,
                "margin" => (p.Cost ?? 0) / (1 - n / 100),
                _ => throw new StoreError("Invalid price adjustment.")
            };
            value = Math.Round(value, 0, MidpointRounding.AwayFromZero);
            if (value < 1 || value > StoreLimits.UnitPrice) throw new StoreError("Check price, cost, stock and minimum values.");
            return p with { Price = (long)value };
        }).ToList();
    }

    public List<ImportRow> PreviewImport(string user, ImportRequest request)
    {
        using var db = store.Open();
        Demand(db,user,"catalogImport");
        if (request.Workbook.Length > 20_000_000) throw new StoreError("Excel file is too large.");
        using var stream = new MemoryStream(request.Workbook);
        var rows = CatalogExcel.Read(stream);
        var catalog = Catalog(user).ToDictionary(p => p.Barcode, StringComparer.Ordinal);
        bool defaultTrackStock = settings.GetBusinessSettings().DefaultTrackStock;
        var suppliers = db.Enabled("purchasing") && Permitted(db, Authorize(db,user), "purchasing") ? supplierDirectory.Suppliers(user) : []; var seen = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<ImportRow>();
        static long Money(string value)
        {
            if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long amount) || amount < 0 || amount > StoreLimits.UnitPrice)
                throw new StoreError("Check price, cost, stock and minimum values.");
            return amount;
        }
        static int Quantity(string value, bool weighted)
        {
            if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount < 0)
                throw new StoreError("Check product quantities and duplicates.");
            if (weighted) amount *= 1000;
            if (amount > StoreLimits.Stock || amount != decimal.Truncate(amount)) throw new StoreError("Check product quantities and duplicates.");
            return (int)amount;
        }
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i]; string Get(string key) => row.GetValueOrDefault(key, "");
            string code = Get("Barcode"), name = Get("Product");
            try
            {
                if (string.IsNullOrWhiteSpace(code) || !seen.Add(code)) throw new StoreError("Missing or duplicate barcode.");
                catalog.TryGetValue(code, out var existing);
                if (existing != null && !request.UpdateExisting) { results.Add(new(i + 2, code, name, "Skipped")); continue; }
                string unit = Get("Unit");
                if (unit.Length > 0 && unit != "kg" && unit != "item") throw new StoreError("Use item or kg as unit.");
                bool weighted = unit.Length == 0 ? existing?.Weighted ?? false : unit == "kg";
                if (existing != null && weighted != existing.Weighted) throw new StoreError("Product unit cannot be changed.");
                var supplier = Get("Supplier");
                string? supplierId = supplier.Length == 0 ? existing?.Supplier : suppliers.FirstOrDefault(x => x.Name.Equals(supplier, StringComparison.OrdinalIgnoreCase))?.Id
                    ?? throw new StoreError("Supplier not found.");
                Required(name, 80); Required(code, 64); Required(Get("Category"), 40);
                if (Get("Brand").Length > 0) Required(Get("Brand"), 60);
                string track = Get("Track stock");
                if (track.Length > 0 && !track.Equals("yes", StringComparison.OrdinalIgnoreCase) && !track.Equals("no", StringComparison.OrdinalIgnoreCase))
                    throw new StoreError("Track stock must be yes or no.");
                bool tracked = track.Length == 0 ? existing?.TrackStock ?? defaultTrackStock : track.Equals("yes", StringComparison.OrdinalIgnoreCase);
                if (existing != null && tracked != existing.TrackStock) throw new StoreError("Stock tracking cannot be changed.");
                var p = new Product(existing?.Id, code, name, Get("Category"), Money(Get("Cost (IQD)")), Money(Get("Price (IQD)")),
                    Quantity(Get("Stock"), weighted), Get("Minimum").Length == 0 ? existing?.Minimum ?? 0 : Quantity(Get("Minimum"), weighted),
                    supplierId, existing?.Art ?? "box", existing?.Revision ?? 0, Get("Brand").Length == 0 ? existing?.Brand ?? "" : Get("Brand"),
                    weighted, Get("Expiry").Length == 0 ? existing?.Expiry : CatalogExcel.ExpiryDate(Get("Expiry")), "Excel import",
                    Get("Unit label").Length == 0 ? existing?.UnitLabel ?? "" : Get("Unit label"), tracked, existing?.Serialized ?? false);
                if (p.Serialized && p.Stock != existing!.Stock) throw new StoreError("Use Serial numbers to change tracked stock.");
                if (p.UnitLabel.Length > 24 || (!p.TrackStock && (p.Stock != 0 || p.Minimum != 0 || p.Weighted || p.Expiry != null || p.Supplier != null)))
                    throw new StoreError("Check service stock and unit.");
                if (p.Price < 1) throw new StoreError("Check price, cost, stock and minimum values.");
                results.Add(new(i + 2, code, name, existing == null ? "New product" : "Update product", p));
            }
            catch (StoreError ex) { results.Add(new(i + 2, code, name, "Error", null, ex.Message)); }
        }
        return results;
    }

    public byte[]? ProductImage(string user, string product)
    {
        using var db = store.Open();
        Authorize(db, user);
        RequireFeature(db, "productImages");
        return ProductsData.Image(db, product);
    }
    public void SaveProductImage(string user, string product, byte[]? image) => store.Write(db =>
    {
        Demand(db, user, "productImages");
        if (ProductsData.ProductCount(db, product) != 1)
            throw new StoreError("Product not found.");
        if (image == null) ProductsData.RemoveImage(db, product);
        else
        {
            if (image.Length is < 1 or > 1048576) throw new StoreError("Image must be smaller than 1 MB.");
            ProductsData.StoreImage(db, product, image);
        }
        return true;
    });

    // Each option is a separate, ordinary catalog product with its own barcode and stock.
    public string SaveVariant(string user, VariantInput input) => store.Write(db =>
    {
        features.Require(db, user, Feature.Variants);
        var family = Required(input.Family, 60);
        var choice = Required(input.Choice, 60);
        if (ProductsData.VariantExists(db, family, choice, input) != 0) throw new StoreError("This option already exists in the group.");
        var id = input.Product;
        if (id == null)
        {
            var name = Required(family + " · " + choice);
            id = SaveProduct(db, user, new Product(null, Required(input.Barcode, 64), name, Required(input.Category, 40),
                input.Cost, input.Price, input.Stock, 0, null));
        }
        else if (ProductsData.TrackedCount(db, id) != 1)
            throw new StoreError("Choose a stock-tracked product.");
        // Only rename labels generated by the variant form. Keep custom catalog names.
        var oldName = ProductsData.OldVariantName(db, id);
        if (oldName != null)
            ProductsData.RenameProduct(db, Required(family + " · " + choice), id);
        ProductsData.SaveVariant(db, id, family, choice);
        ProductsData.TouchRevision(db, id);
        store.Audit(db, user, "Product variants", $"{id} · {family} · {choice}");
        return id;
    });

    public void UnlinkVariant(string user, string product) => store.Write(db =>
    {
        features.Require(db, user, Feature.Variants);
        if (ProductsData.UnlinkVariant(db, product) != 1) throw new StoreError("Product not found.");
        ProductsData.TouchRevision(db, product);
        store.Audit(db, user, "Unlink variant", product);
        return true;
    });
}
