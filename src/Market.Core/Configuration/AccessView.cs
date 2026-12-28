namespace Market.Core;

public sealed record AccessView(string Role, string[] Actions, BusinessRules Rules, string Package, long Revision)
{
    public BusinessSettings Project(BusinessSettings b) => b with
    {
        Customers = Can("customers"), Purchasing = Can("purchasing"), DebtReminders = Can("debtReminders"),
        ProductVariants = Can("productVariants"), WarrantyTracking = Can("warrantyTracking"),
        HeldSales = Can("heldSales"), Stocktaking = Can("stocktaking"), SerialTracking = Can("serialTracking"),
        BarcodeLabels = Can("barcodeLabels"), ProductImages = Can("productImages")
    };
    public bool Can(string action) => Actions.Contains(action, StringComparer.Ordinal);
}

internal static class RoleRules
{
    internal static readonly string[] Cashier = ["checkout","customers","heldSales"];
    internal static readonly string[] All = [..Cashier, "returns","products","inventory","purchasing",
        "customers.edit","expenses","shifts.manage","reports","customReports","dashboard",
        "stocktaking","invoices","serialTracking","productVariants","promotions","debtReminders",
        "warrantyTracking","catalogImport","bulkPrices","barcodeLabels","productImages"];

    internal static void Validate(string[] permissions)
    {
        if (permissions == null || permissions.Except(All).Any() ||
            permissions.Distinct().Count() != permissions.Length)
            throw new StoreError("Unknown or duplicate role permission.");
        foreach (var action in permissions)
        {
            var required = action switch
            {
                "heldSales" => "checkout",
                "customers.edit" or "debtReminders" => "customers",
                "customReports" => "reports",
                "stocktaking" or "serialTracking" or "productVariants" or "barcodeLabels" or
                    "catalogImport" or "bulkPrices" or "productImages" => "products",
                _ => null
            };
            if (required != null && !permissions.Contains(required))
                throw new StoreError($"{action} requires {required}.");
        }
    }
}

internal static class Switches
{
    internal static BusinessSettings Set(BusinessSettings b, string[] grants) => b with
    {
        ExpiryAlerts = grants.Contains("expiryAlerts"), Purchasing = grants.Contains("purchasing"),
        Customers = grants.Contains("customers"), Promotions = grants.Contains("promotions"),
        Stocktaking = grants.Contains("stocktaking"), HeldSales = grants.Contains("heldSales"),
        BarcodeLabels = grants.Contains("barcodeLabels"), ProductImages = grants.Contains("productImages"),
        SerialTracking = grants.Contains("serialTracking"), WarrantyTracking = grants.Contains("warrantyTracking"),
        ProductVariants = grants.Contains("productVariants"), DebtReminders = grants.Contains("debtReminders")
    };

    internal static bool Enabled(BusinessSettings b, string feature) => feature switch
    {
        "expiryAlerts" => b.ExpiryAlerts, "purchasing" => b.Purchasing, "customers" => b.Customers,
        "promotions" => b.Promotions, "stocktaking" => b.Stocktaking, "heldSales" => b.HeldSales,
        "barcodeLabels" => b.BarcodeLabels, "productImages" => b.ProductImages,
        "serialTracking" => b.SerialTracking, "warrantyTracking" => b.WarrantyTracking,
        "productVariants" => b.ProductVariants, "debtReminders" => b.DebtReminders,
        _ => true
    };

    internal static void Check(BusinessSettings b, CustomerPlan plan)
    {
        foreach (var feature in FeatureRegistry.Legacy.Except(plan.Features))
            if (Enabled(b, feature) && !Enabled(Set(b, []), feature))
                throw new UnauthorizedAccessException();
    }
}
