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
    Overview Overview(string user, string period);
}

public interface IInventory
{
    List<Product> Catalog(string user);
    string SaveProduct(string user, Product product);
    List<Supplier> Suppliers(string user);
    string SaveSupplier(string user, Supplier supplier);
    int RenameGroup(string user, Rename input);
    List<Movement> Movements(string user, string? product = null, int offset = 0);
    List<Purchase> Orders(string user, int offset = 0);
    long OrderStock(string user, Order order);
    bool FinishOrder(string user, string id, bool receive);
}

public interface IStore : IInventory, IRegister
{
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
