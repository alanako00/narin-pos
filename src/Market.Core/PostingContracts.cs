namespace Market.Core;

// Operations that join an existing transaction. No participant can commit a partial sale.
internal sealed record SaleLine(string Id, string Name, string Barcode, int Quantity, long Price, long Cost, long Net, long Basis, bool TrackStock, string UnitLabel);

internal interface IStockPosting
{
    void Move(StoreSession db, string user, string product, long delta, string reason, string? receipt = null);
    void PostLine(StoreSession db, string user, string receipt, SaleLine line, Item item, Receipt? original);
    long Receive(StoreSession db, string user, string id, long no, OrderLine item, Receiving? input);
}

internal interface IShiftPosting
{
    string EnsureShift(StoreSession db, string user, DateTimeOffset at, long? opening = null);
    List<Shift> PeriodShifts(StoreSession db, string start, string end);
}

internal interface ISupplierPosting
{
    void AddSupplierEntry(StoreSession db, string user, string supplier, long amount, string reason, string? purchase);
}

internal interface ISettingsSetup
{
    void SaveBusiness(StoreSession db, BusinessSettings b);
}

internal interface IEmployeeSetup
{
    Staff CreateUser(StoreSession db, Login login, bool manager);
}

internal interface ICustomerPosting
{
    void RequireCustomer(StoreSession db, string customer);
    long CustomerBalance(StoreSession db, string customer);
    void RecordCredit(StoreSession db, string user, string customer, long amount, string reason, string receipt);
}

internal interface IProductSetup
{
    string InsertProduct(StoreSession db, string user, Product p, string art);
}

internal interface ISalePosting
{
    Receipt Details(StoreSession db, string id);
    void IssueWarranties(StoreSession db, string receipt, string day);
    (List<SaleLine> Lines, SaleQuote Quote) Price(StoreSession db, Item[] items, Receipt? original,
        long discount, int percent, bool offers, string day);
}
