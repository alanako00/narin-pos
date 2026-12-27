namespace Market.Core;

public static class StoreLimits
{
    public const int Stock = 10_000_000;
    public const long UnitPrice = 500_000_000;
    public const int PiecesPerSaleLine = 100_000;
    public const int TransactionLines = 1_000;
    public const long SaleTotal = 5_000_000_000_000_000;
    public const long Tender = 8_000_000_000_000_000;
    public const long OpeningCashOrExpense = 100_000_000_000_000;
}

public static class MoneyMath
{
    public static long LineValue(int quantity, long price, bool weighted) =>
        StoreValues.Round((decimal)quantity * price, weighted ? 1000 : 1);

    // Both factors are nonnegative; the widened product preserves exact
    // half-up allocation even when the intermediate exceeds decimal.
    public static long Prorate(long total,long part,long whole) =>
        (long)(((Int128)total * part + whole / 2) / whole);
}
