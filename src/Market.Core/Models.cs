namespace Market.Core;

public sealed class StoreError(string message) : Exception(message);
public record Staff(string Id, string Name, bool Manager, bool Active);
public record Login(string Name, string Password);
public record Setup(string Store, string Name, string Password, bool Samples);
public record Supplier(string? Id, string Name, string Phone);
public record Product(string? Id, string Barcode, string Name, string Category, long? Cost,
    long Price, int Stock, int Minimum, string? Supplier, string Art = "box", int Revision = 0);
public record Item(string Id, int Quantity, long Price);
public record Payment(Guid Id, Item[] Items, long Cash, string? Original = null);
public record SoldItem(string Id, string Name, string Barcode, int Quantity, long Price, int Returned);
public record Receipt(long Number, string Id, string Employee, string Occurred, long Total, long Cash,
    long? Original, List<SoldItem>? Items = null);
public record Summary(string Day, int Sales, long Revenue, long Refunds, long Cost)
{
    public long Net => Revenue - Refunds;
    public long Profit => Net - Cost;
}
