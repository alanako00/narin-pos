namespace Market.Core;

// Web handlers use these storage-neutral operations. The SQLite implementation
// owns transactions and SQL, so callers cannot split stock changes from payments.
public interface IRegister
{
    Receipt Pay(string user, Payment payment);
    Receipt Details(string user, string id);
    List<Receipt> History(string user, long? number = null);
    List<Shift> Shifts(string user);
    string StartShift(string user, long amount);
    Shift CloseShift(string user, CloseCount count);
    bool Spend(string user, Expense cost);
    List<Summary> Report(string user, string period);
    DashboardData Dashboard(string user);
    ReportTable CustomReport(string user,ReportRequest input);
    List<InvoiceHeader> Invoices(string user,long? number=null);
    Invoice? GetInvoice(string user,string receipt);
    Invoice IssueInvoice(string user,InvoiceRequest input);
    Overview Overview(string user, string period);
}

public interface IInventory
{
    List<Product> Catalog(string user);
    string SaveProduct(string user, Product product);
    int SaveProducts(string user,IReadOnlyList<Product> products);
    List<ImportRow> PreviewImport(string user,ImportRequest request);
    List<Product> PreviewPrices(string user,PriceBatch request);
    int CompleteStocktake(string user,IReadOnlyList<StockCount> counts);
    List<StocktakeSummary> Stocktakes(string user);
    List<StocktakeLine> StocktakeDetails(string user,string id);
    List<Supplier> Suppliers(string user);
    string SaveSupplier(string user, Supplier supplier);
    int RenameGroup(string user, Rename input);
    List<Movement> Movements(string user, string? product = null, int offset = 0);
    List<Purchase> Orders(string user, int offset = 0);
    long OrderStock(string user, Order order);
    bool FinishOrder(string user, string id, bool receive,Receiving? input=null);
    List<SerialUnit> Serials(string user,string product);
    void ChangeSerials(string user,SerialChange change);
}

public interface IStore : IInventory, IRegister
{
    string SaveVariant(string user,VariantInput input);
    void UnlinkVariant(string user,string product);
    List<WarrantyRow> Warranties(string user);
    void SaveWarranty(string user,WarrantyInput input);
    List<DebtReminder> DebtReminders(string user);
    void SetReminder(string user,ReminderInput input);
    BusinessSettings GetBusinessSettings();
    void SetBusinessSettings(string user,BusinessSettings settings);
    ReceiptSettings GetReceiptSettings(string user);
    void SetReceiptSettings(string user,ReceiptSettings settings);
    List<Customer> Customers(string user);
    string SaveCustomer(string user,Customer customer);
    List<CustomerEntry> CustomerLedger(string user,string customer);
    void RepayCustomer(string user,string customer,Guid reference,long cash,long card);
    List<Promotion> Promotions(string user);
    void SavePromotion(string user,Promotion promotion);
    void RemovePromotion(string user,string product);
    SaleQuote Quote(string user,Item[] items,long discount,int percent,bool offers);
    List<HeldSale> HeldSales(string user);
    string HoldSale(string user,string? id,string label,Item[] items);
    void DiscardHeldSale(string user,string id);
    List<SupplierBalance> SupplierBalances(string user);
    List<SupplierEntry> SupplierLedger(string user,string supplier);
    void SupplierAdjustment(string user,string supplier,long amount,string reason);
    byte[]? ProductImage(string user,string product);
    void SaveProductImage(string user,string product,byte[]? image);
    string AutomaticBackup(string folder);
    string? StoreName();
    Staff Me(string user);
    Staff SignIn(Login login);
    void SignOut(string user);
    Staff Initialize(Setup setup);
    Staff AddStaff(string user, StaffInput member);
    bool SetActive(string user, string id, bool active);
    List<Staff> Team(string user);
    string RecoveryCode(string user, string current);
    bool Recover(Reset reset);
    bool ChangePassword(string user, string target, Credentials data);
    List<Change> Log(string user, long before = long.MaxValue);
    string Backup(string user, string? folder = null);
}

public sealed partial class Shop : IStore { }
