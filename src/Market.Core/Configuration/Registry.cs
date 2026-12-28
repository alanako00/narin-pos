namespace Market.Core;

public sealed record FeatureDefinition(string Id, bool Required = false, string[]? Requires = null, string[]? Conflicts = null);
public sealed record BusinessPackage(string Id, string Name, string[] Features, string Scope);
public sealed record Installation(string Customer, string Store, string InstallationId);
public sealed record BusinessRules(
    int CashierDiscountPercent = 100, bool OwnerRefundApproval = false, int? ReturnDays = null,
    int ExpiryWarningDays = 7, long? CreditLimit = null, int DefaultWarrantyMonths = 0,
    bool? PrintAfterPayment = null, bool OpenCashDrawer = true, string Currency = "IQD",
    bool BlockNegativeStock = true, bool BlockExpiredSales = true);
public sealed record CustomerPlan(int Schema, Installation Identity, long Revision, string Package,
    string[] Features, BusinessRules Rules, long? RollbackOf = null);
public sealed record RevisionInfo(long Revision, string Package, string Applied, string Employee, long? RollbackOf);
public sealed record EmployeeRole(string Name, string[] Permissions);
public sealed record RoleAssignment(string Employee, string? Role);
public sealed record StoreConfiguration(Installation Identity, long Revision, string Package,
    string[] Authorized, BusinessRules Rules, List<RevisionInfo> History, string[] Permissions,
    List<EmployeeRole> Roles, List<RoleAssignment> Assignments);
public sealed record ConfigurationImport(string Document);

public interface IConfigurationOperations
{
    StoreConfiguration Configuration(string user);
    void ImportConfiguration(string user, string document);
    void SaveRole(string user, EmployeeRole role);
    void AssignRole(string user, RoleAssignment assignment);
    AccessView AccessFor(string user);
}

public static class FeatureRegistry
{
    public const int Schema = 1;
    static readonly FeatureDefinition[] Definitions = [
        new("checkout", true), new("products", true), new("inventory", true, ["products"]),
        new("payments", true, ["checkout"]), new("returns", true, ["payments"]),
        new("shifts", true), new("employees", true), new("settings", true), new("backups", true),
        new("dashboard"), new("reports"), new("customReports", Requires:["reports"]), new("expenses"),
        new("customers"), new("debtReminders", Requires:["customers"]), new("purchasing", Requires:["inventory"]),
        new("heldSales", Requires:["checkout"]), new("promotions"), new("invoices", Conflicts:["receiptsOnly"]),
        new("receiptsOnly", Conflicts:["invoices"]), new("stocktaking", Requires:["inventory"]),
        new("expiryAlerts"), new("productVariants"), new("serialTracking", Requires:["inventory"]),
        new("warrantyTracking"), new("barcodeLabels"), new("productImages"), new("catalogImport"),
        new("bulkPrices"), new("cashDrawer")
    ];
    public static string[] Core => Definitions.Where(x => x.Required).Select(x => x.Id).ToArray();
    public static string[] All => Definitions.Select(x => x.Id).ToArray();
    internal static readonly string[] Legacy = All.Except(["receiptsOnly"]).ToArray();

    // The issuer can edit a preset. The signed list is authoritative for each store.
    static BusinessPackage Preset(string id, string name, string scope, params string[] extra) =>
        new(id, name, [..Core, "dashboard","reports","expenses","purchasing","stocktaking","heldSales",
            "barcodeLabels","catalogImport","bulkPrices","cashDrawer", ..extra], scope);

    public static BusinessPackage[] Packages => [
        Preset("supermarket","Supermarket","Retail checkout, weight and one expiry per product.",
            "customers","debtReminders","promotions","expiryAlerts","customReports","invoices","productImages"),
        Preset("grocery","Mini market / grocery","Retail and expiry alerts. No batch inventory.",
            "promotions","expiryAlerts","receiptsOnly"),
        Preset("mobile","Mobile phones","Device serials and warranties. No carrier activation.",
            "customers","debtReminders","serialTracking","warrantyTracking","invoices","productImages"),
        Preset("electronics","Computer / electronics","Serials and warranties. No repair workflow.",
            "customers","serialTracking","warrantyTracking","productVariants","invoices","customReports","productImages"),
        Preset("clothing","Clothing / shoes","Product variants, images and promotions.",
            "productVariants","productImages","promotions","invoices"),
        Preset("jewelry","Jewelry","Basic retail only. No metal rates, purity or making charges.",
            "customers","serialTracking","invoices","productImages"),
        Preset("furniture","Furniture","Retail orders and balances. No delivery scheduling.",
            "customers","debtReminders","invoices","productVariants","productImages","warrantyTracking"),
        Preset("retail","General retail","Standard retail with optional customer accounts.",
            "customers","invoices","promotions","productImages","customReports"),
        new("custom","Custom business",Core,"Start with core features and select supported options.")
    ];

    public static void Validate(CustomerPlan plan)
    {
        if (plan.Schema != Schema || plan.Identity is not { } id ||
            !Guid.TryParseExact(id.Customer, "N", out _) || !Guid.TryParseExact(id.InstallationId,"N",out _) ||
            string.IsNullOrWhiteSpace(id.Store) || id.Store.Length > 80 ||
            plan.Revision is < 1 or > 9007199254740991 || plan.RollbackOf is <= 0 || plan.RollbackOf >= plan.Revision ||
            !Packages.Any(x => x.Id == plan.Package))
            throw new StoreError("Invalid schema, package, identity or revision.");
        if (plan.Features == null || plan.Features.Except(All).Any() || plan.Features.Distinct().Count() != plan.Features.Length)
            throw new StoreError("Unknown or duplicate feature.");
        var features = plan.Features.ToHashSet(StringComparer.Ordinal);
        foreach (var f in Definitions)
        {
            if (f.Required && !features.Contains(f.Id)) throw new StoreError($"Missing core feature {f.Id}.");
            if (!features.Contains(f.Id)) continue;
            if (f.Requires?.Except(features).Any() == true || f.Conflicts?.Any(features.Contains) == true)
                throw new StoreError($"Check dependencies or conflicts for {f.Id}.");
        }
        var r = plan.Rules;
        if (r == null || !r.BlockNegativeStock || !r.BlockExpiredSales || r.Currency != "IQD" ||
            r.CashierDiscountPercent is < 0 or > 100 || r.ReturnDays is < 0 or > 3650 ||
            r.ExpiryWarningDays is < 0 or > 365 || r.CreditLimit is < 0 or > StoreLimits.Tender ||
            r.DefaultWarrantyMonths is < 0 or > 120 ||
            (r.DefaultWarrantyMonths > 0 && !features.Contains("warrantyTracking")) ||
            (r.CreditLimit != null && !features.Contains("customers")))
            throw new StoreError("Invalid or unsupported business rules.");
    }
}
