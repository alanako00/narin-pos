using Microsoft.Data.Sqlite;

namespace Market.Core;

// Operations that join an existing transaction. No participant can commit a partial sale.
internal sealed record SaleLine(string Id, string Name, string Barcode, int Quantity, long Price, long Cost, long Net, long Basis,bool TrackStock,string UnitLabel);

internal interface IStockPosting
{
    void Move(SqliteConnection db, string user, string product, long delta, string reason, string? receipt = null);
    void RecordSerials(SqliteConnection db, string receipt, Item item, Receipt? original);
    void ReceiveSerials(SqliteConnection db, OrderLine item, Receiving? input);
}

internal interface IShiftPosting
{
    string EnsureShift(SqliteConnection db, string user, DateTimeOffset at, long? opening = null);
    List<Shift> PeriodShifts(SqliteConnection db, string start, string end);
}

internal interface ISupplierPosting
{
    void AddSupplierEntry(SqliteConnection db,string user,string supplier,long amount,string reason,string? purchase);
}

internal interface ISettingsSetup
{
    void SaveBusiness(SqliteConnection db,BusinessSettings b);
}

internal interface IEmployeeSetup
{
    Staff CreateUser(SqliteConnection db, Login login, bool manager);
}

internal interface ICustomerPosting
{
    void RequireCustomer(SqliteConnection db,string customer);
    long CustomerBalance(SqliteConnection db,string customer);
    void RecordCredit(SqliteConnection db,string user,string customer,long amount,string reason,string receipt);
}

internal interface IProductSetup
{
    string InsertProduct(SqliteConnection db, string user, Product p, string art);
}

internal interface ISalePosting
{
    Receipt Details(SqliteConnection db, string id);
    void IssueWarranties(SqliteConnection db,string receipt,string day);
    (List<SaleLine> Lines, SaleQuote Quote) Price(SqliteConnection db, Item[] items, Receipt? original,
        long discount, int percent, bool offers, string day);
}
