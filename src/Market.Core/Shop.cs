using Market.Core.Modules.Customers;
using Market.Core.Modules.Employees;
using Market.Core.Modules.Finance;
using Market.Core.Modules.Payments;
using Market.Core.Modules.Products;
using Market.Core.Modules.Purchases;
using Market.Core.Modules.Reporting;
using Market.Core.Modules.Sales;
using Market.Core.Modules.Settings;
using Market.Core.Modules.Initialization;
using Market.Core.Modules.Stock;
using Market.Core.Modules.Suppliers;

namespace Market.Core;

// The public entry point is intentionally stable for the three existing hosts.
public sealed class Shop : IStore
{
    readonly StockModule stock;
    readonly FinanceModule finance;
    readonly SuppliersModule suppliers;
    readonly SettingsModule settings;
    readonly EmployeesModule employees;
    readonly CustomersModule customers;
    readonly PurchasesModule purchases;
    readonly ProductsModule products;
    readonly SetupModule setup;
    readonly ReportingModule reporting;
    readonly SalesModule sales;
    readonly PaymentsModule payments;
    readonly IBackups backups;
    readonly IConfigurationOperations configuration;

    public StoreConfiguration Configuration(string user) => configuration.Configuration(user);
    public void ImportConfiguration(string user, string document) => configuration.ImportConfiguration(user, document);
    public void SaveRole(string user, EmployeeRole role) => configuration.SaveRole(user, role);
    public void AssignRole(string user, RoleAssignment assignment) => configuration.AssignRole(user, assignment);
    public AccessView AccessFor(string user) => configuration.AccessFor(user);

    public Shop(string directory, TimeProvider? time = null) : this(new StoreDatabase(directory, time)) { }

    internal Shop(StoreDatabase store, IFeaturePolicy? policy = null)
    {
        var features = policy ?? new StoreFeaturePolicy();
        configuration = new ConfigurationService(store);
        backups = store.Backups;
        stock = new(store);
        finance = new(store);
        suppliers = new(store);
        settings = new(store);
        employees = new(store);
        customers = new(store, finance, features);
        purchases = new(store, stock, suppliers);
        products = new(store, stock, employees, settings, suppliers, features);
        setup = new(store, products, employees, settings);
        reporting = new(store, finance);
        sales = new(store, features);
        payments = new(store, sales, stock, customers, finance);
    }

    public static Shop Restore(string source, string target) => new(StoreDatabase.Restore(source, target));
    public static string[] ReportColumns => ReportingModule.ReportColumns;

    public Receipt Details(string user, string id) => sales.Details(user, id);
    public List<Receipt> History(string user, long? number = null) => sales.History(user, number);
    public List<InvoiceHeader> Invoices(string user, long? number = null) => sales.Invoices(user, number);
    public Invoice? GetInvoice(string user, string receipt) => sales.GetInvoice(user, receipt);
    public Invoice IssueInvoice(string user, InvoiceRequest input) => sales.IssueInvoice(user, input);
    public List<HeldSale> HeldSales(string user) => sales.HeldSales(user);
    public string HoldSale(string user, string? id, string label, Item[] items) => sales.HoldSale(user, id, label, items);
    public void DiscardHeldSale(string user, string id) => sales.DiscardHeldSale(user, id);
    public List<WarrantyRow> Warranties(string user) => sales.Warranties(user);
    public void SaveWarranty(string user, WarrantyInput input) => sales.SaveWarranty(user, input);
    public List<Promotion> Promotions(string user) => sales.Promotions(user);
    public void SavePromotion(string user, Promotion promotion) => sales.SavePromotion(user, promotion);
    public void RemovePromotion(string user, string product) => sales.RemovePromotion(user, product);
    public SaleQuote Quote(string user, Item[] items, long discount, int percent, bool offers) => sales.Quote(user, items, discount, percent, offers);

    public RefundQuote PreviewRefund(string user, RefundRequest request) => payments.PreviewRefund(user, request);
    public Receipt Pay(string user, Payment payment) => payments.Pay(user, payment);

    public List<Shift> Shifts(string user) => finance.Shifts(user);
    public string StartShift(string user, long amount) => finance.StartShift(user, amount);
    public Shift CloseShift(string user, CloseCount count) => finance.CloseShift(user, count);
    public bool Spend(string user, Expense cost) => finance.Spend(user, cost);

    public List<Summary> Report(string user, string period) => reporting.Report(user, period);
    public Overview Overview(string user, string period) => reporting.Overview(user, period);
    public DashboardData Dashboard(string user) => reporting.Dashboard(user);
    public ReportTable CustomReport(string user, ReportRequest input) => reporting.CustomReport(user, input);

    public ExpirySummary ExpiryCounts(string user) => products.ExpiryCounts(user);
    public List<Product> Catalog(string user) => products.Catalog(user);
    public string SaveProduct(string user, Product product) => products.SaveProduct(user, product);
    public int SaveProducts(string user, IReadOnlyList<Product> products) => this.products.SaveProducts(user, products);
    public List<ImportRow> PreviewImport(string user, ImportRequest request) => products.PreviewImport(user, request);
    public List<Product> PreviewPrices(string user, PriceBatch request) => products.PreviewPrices(user, request);
    public int RenameGroup(string user, Rename input) => products.RenameGroup(user, input);
    public string SaveVariant(string user, VariantInput input) => products.SaveVariant(user, input);
    public void UnlinkVariant(string user, string product) => products.UnlinkVariant(user, product);
    public byte[]? ProductImage(string user, string product) => products.ProductImage(user, product);
    public void SaveProductImage(string user, string product, byte[]? image) => products.SaveProductImage(user, product, image);

    public int CompleteStocktake(string user, IReadOnlyList<StockCount> counts) => stock.CompleteStocktake(user, counts);
    public List<StocktakeSummary> Stocktakes(string user) => stock.Stocktakes(user);
    public List<StocktakeLine> StocktakeDetails(string user, string id) => stock.StocktakeDetails(user, id);
    public List<Movement> Movements(string user, string? product = null, int offset = 0) => stock.Movements(user, product, offset);
    public IReadOnlySet<string> SerializedProducts(string user, IReadOnlyList<string> products) => stock.SerializedProducts(user, products);
    public List<SerialUnit> Serials(string user, string product) => stock.Serials(user, product);
    public void ChangeSerials(string user, SerialChange change) => stock.ChangeSerials(user, change);

    public List<Purchase> Orders(string user, int offset = 0) => purchases.Orders(user, offset);
    public long OrderStock(string user, Order order) => purchases.OrderStock(user, order);
    public bool FinishOrder(string user, string id, bool receive, Receiving? input = null) => purchases.FinishOrder(user, id, receive, input);

    public List<Supplier> Suppliers(string user) => suppliers.Suppliers(user);
    public string SaveSupplier(string user, Supplier supplier) => suppliers.SaveSupplier(user, supplier);
    public List<SupplierBalance> SupplierBalances(string user) => suppliers.SupplierBalances(user);
    public List<SupplierEntry> SupplierLedger(string user, string supplier) => suppliers.SupplierLedger(user, supplier);
    public void SupplierAdjustment(string user, string supplier, long amount, string reason) => suppliers.SupplierAdjustment(user, supplier, amount, reason);

    public List<Customer> Customers(string user) => customers.Customers(user);
    public string SaveCustomer(string user, Customer customer) => customers.SaveCustomer(user, customer);
    public List<CustomerEntry> CustomerLedger(string user, string customer) => customers.CustomerLedger(user, customer);
    public void RepayCustomer(string user, string customer, Guid reference, long cash, long card) => customers.RepayCustomer(user, customer, reference, cash, card);
    public List<DebtReminder> DebtReminders(string user) => customers.DebtReminders(user);
    public void SetReminder(string user, ReminderInput input) => customers.SetReminder(user, input);

    public string? StoreName() => settings.StoreName();
    public BusinessSettings GetBusinessSettings() => settings.GetBusinessSettings();
    public void SetBusinessSettings(string user, BusinessSettings settings) => this.settings.SetBusinessSettings(user, settings);
    public ReceiptSettings GetReceiptSettings(string user) => settings.GetReceiptSettings(user);
    public void SetReceiptSettings(string user, ReceiptSettings settings) => this.settings.SetReceiptSettings(user, settings);

    public Staff Me(string user) => employees.Me(user);
    public Staff SignIn(Login login) => employees.SignIn(login);
    public void SignOut(string user) => employees.SignOut(user);
    public Staff AddStaff(string user, StaffInput member) => employees.AddStaff(user, member);
    public bool SetActive(string user, string id, bool active) => employees.SetActive(user, id, active);
    public List<Staff> Team(string user) => employees.Team(user);
    public string RecoveryCode(string user, string current) => employees.RecoveryCode(user, current);
    public bool Recover(Reset reset) => employees.Recover(reset);
    public bool ChangePassword(string user, string target, Credentials data) => employees.ChangePassword(user, target, data);
    public List<Change> Log(string user, long before = long.MaxValue) => employees.Log(user, before);

    public string AutomaticBackup(string folder) => backups.AutomaticBackup(folder);
    public string Backup(string user, string? folder = null) => backups.Backup(user, folder);

    public Staff Initialize(Setup setup) => this.setup.Initialize(setup);

    public Staff AddCashier(string user, Login login) => employees.AddStaff(user, new(login.Name, login.Password));
}
