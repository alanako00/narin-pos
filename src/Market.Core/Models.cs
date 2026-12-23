namespace Market.Core;

public sealed class StoreError(string message) : Exception(message);
public record Staff(string Id, string Name, bool Manager, bool Active, bool Owner = false, int Epoch = 0, bool HasRecovery = false);
public record Login(string Name, string Password);
public record Setup(string Store, string Name, string Password, bool Samples);
public record Supplier(string? Id, string Name, string Phone);
public record Product(string? Id, string Barcode, string Name, string Category, long? Cost,
    long Price, int Stock, int Minimum, string? Supplier, string Art = "box", int Revision = 0,
    string Brand = "", bool Weighted = false, string? Expiry = null, string? Reason = null);
public record Item(string Id, int Quantity, long Price);
public record Payment(Guid Id, Item[] Items, long Cash, string? Original = null, long Discount = 0, long Card = 0);
public record SoldItem(string Id, string Name, string Barcode, int Quantity, long Price, int Returned,
    long Net, bool Weighted, long Refunded);
public record Receipt(long Number, string Id, string Employee, string Occurred, long Total, long Cash,
    long? Original, List<SoldItem>? Items = null, long Discount = 0, long Card = 0, long Refunded = 0, long CardRefunded = 0)
{
    public long Change => Cash + Card - Total;
}
public record Summary(string Day, int Sales, long Revenue, long Refunds, long Cost,
    long Expenses = 0, long Discounts = 0, long Card = 0)
{
    public long Net => Revenue - Refunds;
    public long Profit => Net - Cost;
    public long AfterExpenses => Profit - Expenses;
    public long Cash => Net - Card;
}
public record Shift(string Id, string Employee, string Name, string Day, string Opened, long Opening, string? Closed,
    long? Counted, long Sales, long Refunds, long Expenses, long Card)
{
    public long Expected => Opening + Sales - Refunds - Expenses;
    public long? Difference => Counted - Expected;
}
public record Expense(Guid Id, string Reason, long Amount, bool Drawer);
public record ExpenseRow(string Day, string Employee, string Reason, long Amount, bool Drawer);
public record Change(long Number, string Occurred, string Employee, string Action, string Detail);
public record Movement(string Occurred, string Name, string Employee, int Delta, bool Weighted, string Reason, long? Receipt);
public record OrderLine(string Product, int Quantity, long Cost, string? Expiry = null);
public record Order(Guid Id, string Supplier, OrderLine[] Items);
public record Purchase(long Number, string Id, string Supplier, string Created, string State, List<OrderLine> Items);
public record Leader(string Name, string Barcode, long Quantity, bool Weighted, long Sales);
public record StockValue(string Name, string Barcode, long Quantity, bool Weighted, long Cost, long Value);
public record Overview(List<Summary> Days, List<Leader> Best, List<StockValue> Stock, List<ExpenseRow> Expenses, List<Shift> Shifts)
{
    public long Valuation => Stock.Sum(x => x.Value);
}
public record Reset(string Name, string Password, string Code);
public record Credentials(string Current, string Password);
public record StaffInput(string Name, string Password, bool Manager = false);
public record Count(long Amount);
public record CloseCount(string Id, long Amount);
public record Destination(string? Folder = null);
public record Rename(string Field, string Before, string After);
