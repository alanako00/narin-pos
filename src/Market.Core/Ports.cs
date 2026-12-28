namespace Market.Core;

// Public use cases. A completed command includes all associated postings.
public interface ISales
{
    Receipt Details(string user, string id);
    List<Receipt> History(string user, long? number = null);
    List<InvoiceHeader> Invoices(string user, long? number = null);
    Invoice? GetInvoice(string user, string receipt);
    Invoice IssueInvoice(string user, InvoiceRequest input);
    List<HeldSale> HeldSales(string user);
    string HoldSale(string user, string? id, string label, Item[] items);
    void DiscardHeldSale(string user, string id);
    List<WarrantyRow> Warranties(string user);
    void SaveWarranty(string user, WarrantyInput input);
    List<Promotion> Promotions(string user);
    void SavePromotion(string user, Promotion promotion);
    void RemovePromotion(string user, string product);
    SaleQuote Quote(string user, Item[] items, long discount, int percent, bool offers);
}

public interface IPayments
{
    RefundQuote PreviewRefund(string user, RefundRequest request);
    Receipt Pay(string user, Payment payment);
}

public interface IFinance
{
    List<Shift> Shifts(string user);
    string StartShift(string user, long amount);
    Shift CloseShift(string user, CloseCount count);
    bool Spend(string user, Expense cost);
}

public interface IReporting
{
    List<Summary> Report(string user, string period);
    Overview Overview(string user, string period);
    DashboardData Dashboard(string user);
    ReportTable CustomReport(string user, ReportRequest input);
}

public interface IProducts
{
    List<Product> Catalog(string user);
    ExpirySummary ExpiryCounts(string user);
    string SaveProduct(string user, Product product);
    int SaveProducts(string user, IReadOnlyList<Product> products);
    List<ImportRow> PreviewImport(string user, ImportRequest request);
    List<Product> PreviewPrices(string user, PriceBatch request);
    int RenameGroup(string user, Rename input);
    string SaveVariant(string user, VariantInput input);
    void UnlinkVariant(string user, string product);
    byte[]? ProductImage(string user, string product);
    void SaveProductImage(string user, string product, byte[]? image);
}

public interface IStock
{
    IReadOnlySet<string> SerializedProducts(string user, IReadOnlyList<string> products);
    int CompleteStocktake(string user, IReadOnlyList<StockCount> counts);
    List<StocktakeSummary> Stocktakes(string user);
    List<StocktakeLine> StocktakeDetails(string user, string id);
    List<Movement> Movements(string user, string? product = null, int offset = 0);
    List<SerialUnit> Serials(string user, string product);
    void ChangeSerials(string user, SerialChange change);
}

public interface IPurchases
{
    List<Purchase> Orders(string user, int offset = 0);
    long OrderStock(string user, Order order);
    bool FinishOrder(string user, string id, bool receive, Receiving? input = null);
}

public interface ISuppliers
{
    List<Supplier> Suppliers(string user);
    string SaveSupplier(string user, Supplier supplier);
    List<SupplierBalance> SupplierBalances(string user);
    List<SupplierEntry> SupplierLedger(string user, string supplier);
    void SupplierAdjustment(string user, string supplier, long amount, string reason);
}

public interface ICustomers
{
    List<Customer> Customers(string user);
    string SaveCustomer(string user, Customer customer);
    List<CustomerEntry> CustomerLedger(string user, string customer);
    void RepayCustomer(string user, string customer, Guid reference, long cash, long card);
    List<DebtReminder> DebtReminders(string user);
    void SetReminder(string user, ReminderInput input);
}

public interface ISettings
{
    string? StoreName();
    BusinessSettings GetBusinessSettings();
    void SetBusinessSettings(string user, BusinessSettings settings);
    ReceiptSettings GetReceiptSettings(string user);
    void SetReceiptSettings(string user, ReceiptSettings settings);
}

public interface IEmployees
{
    Staff Me(string user);
    Staff SignIn(Login login);
    void SignOut(string user);
    Staff AddStaff(string user, StaffInput member);
    bool SetActive(string user, string id, bool active);
    List<Staff> Team(string user);
    string RecoveryCode(string user, string current);
    bool Recover(Reset reset);
    bool ChangePassword(string user, string target, Credentials data);
    List<Change> Log(string user, long before = long.MaxValue);
}

public interface IBackups
{
    string AutomaticBackup(string folder);
    string Backup(string user, string? folder = null);
}

public interface ISetup
{
    Staff Initialize(Setup setup);
}

// Compatibility aggregates used by the existing hosts.
public interface IRegister : ISales, IPayments, IFinance, IReporting { }
public interface IInventory : IProducts, IStock, IPurchases, ISuppliers { }
public interface IStore : IConfigurationOperations, IRegister, IInventory, ICustomers, IEmployees, ISettings, ISetup, IBackups { }
