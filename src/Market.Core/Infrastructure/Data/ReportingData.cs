namespace Market.Core.Infrastructure;

internal static class ReportingData
{
    internal static List<Summary> Daily(StoreSession db, string start, string end) =>
        db.Connection.Query("""
        WITH transactions AS (
          SELECT r.id,r.day,r.original,r.total,r.card,r.discount,r.credit,SUM(l.basis) cost
          FROM receipt r JOIN line l ON l.receipt=r.id WHERE r.day BETWEEN @p0 AND @p1 GROUP BY r.id
        ), activity AS (
          SELECT day,original IS NULL sales,CASE WHEN original IS NULL THEN total ELSE 0 END revenue,
            CASE WHEN original IS NOT NULL THEN total ELSE 0 END refunds,
            CASE WHEN original IS NULL THEN cost ELSE -cost END basis,0 expenses,discount,
            CASE WHEN original IS NULL THEN card ELSE -card END tender,
            CASE WHEN original IS NULL THEN credit ELSE -credit END credit,0 cash_repayments,0 card_repayments
          FROM transactions UNION ALL
          SELECT day,0,0,0,0,amount,0,0,0,0,0 FROM expense WHERE day BETWEEN @p0 AND @p1
          UNION ALL SELECT day,0,0,0,0,0,0,0,0,cash,card FROM customer_ledger WHERE shift_id IS NOT NULL AND day BETWEEN @p0 AND @p1
        )
        SELECT day,SUM(sales),SUM(revenue),SUM(refunds),SUM(basis),SUM(expenses),SUM(discount),SUM(tender),
            SUM(credit),SUM(cash_repayments),SUM(card_repayments)
        FROM activity GROUP BY day ORDER BY day DESC
        """, r => new Summary(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4),
            r.GetInt64(5), r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10)), start, end);

    internal static List<Leader> BestSellers(StoreSession db, string start, string end) =>
        db.Connection.Query("""
            SELECT p.name,p.barcode,SUM(CASE WHEN r.original IS NULL THEN l.quantity ELSE -l.quantity END),
              p.weighted,SUM(CASE WHEN r.original IS NULL THEN l.net ELSE -l.net END) sales,p.unit_label
            FROM receipt r JOIN line l ON l.receipt=r.id JOIN product p ON p.id=l.product
            WHERE r.day BETWEEN @p0 AND @p1 GROUP BY p.id ORDER BY sales DESC,p.name
            """, r => new Leader(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetBoolean(3), r.GetInt64(4), r.GetString(5)), start, end);

    internal static List<StockValue> Valuation(StoreSession db) =>
        db.Connection.Query("SELECT name,barcode,stock,weighted,cost,unit_label FROM product WHERE track_stock=1 ORDER BY name",
            r => new StockValue(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetBoolean(3), r.GetInt64(4),
                MoneyMath.LineValue(r.GetInt32(2), r.GetInt64(4), r.GetBoolean(3)), r.GetString(5)));

    internal static List<ExpenseRow> Expenses(StoreSession db, string start, string end) =>
        db.Connection.Query("""
            SELECT x.day,e.name,x.reason,x.amount,x.shift_id IS NOT NULL FROM expense x JOIN employee e ON e.id=x.employee
            WHERE x.day BETWEEN @p0 AND @p1 ORDER BY x.occurred DESC
            """, r => new ExpenseRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetBoolean(4)), start, end);

    internal static long LowStock(StoreSession db) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE track_stock=1 AND stock>0 AND stock<=minimum");

    internal static long OutOfStock(StoreSession db) =>
        db.Connection.Value<long>("SELECT count(*) FROM product WHERE track_stock=1 AND stock=0");

    internal static long Receivables(StoreSession db) =>
        db.Connection.Value<long>("SELECT COALESCE(SUM(amount),0) FROM customer_ledger");

    internal static long Payables(StoreSession db) =>
        db.Connection.Value<long>("SELECT COALESCE(SUM(amount),0) FROM supplier_ledger");
}
