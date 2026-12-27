using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Market.Core.Modules.Reporting;

internal sealed class ReportingModule(StoreDatabase store, IShiftPosting finance) : IReporting
{
    static (string Start, string End) Range(string period)
    {
        var date = period.Length switch { 4 => period + "-01-01", 7 => period + "-01", 10 => period, _ => "" };
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new StoreError("Choose a day, month or year.");
        return (date, period.Length switch { 4 => period + "-12-31", 7 => period + "-" + DateTime.DaysInMonth(day.Year, day.Month), _ => date });
    }

    static List<Summary> Daily(SqliteConnection db, string start, string end) => db.Query("""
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
            r.GetInt64(5), r.GetInt64(6), r.GetInt64(7),r.GetInt64(8),r.GetInt64(9),r.GetInt64(10)), start, end);

    public List<Summary> Report(string user, string period)
    {
        using var db = store.Open();
        Authorize(db, user, true);
        var (start, end) = Range(period);
        return Daily(db, start, end);
    }

    public Overview Overview(string user, string period)
    {
        using var db = store.Open();
        using var tx = db.BeginTransaction(deferred: true);
        Authorize(db, user, true);
        var (start, end) = Range(period);
        var days = Daily(db, start, end);
        var best = db.Query("""
            SELECT p.name,p.barcode,SUM(CASE WHEN r.original IS NULL THEN l.quantity ELSE -l.quantity END),
              p.weighted,SUM(CASE WHEN r.original IS NULL THEN l.net ELSE -l.net END) sales,p.unit_label
            FROM receipt r JOIN line l ON l.receipt=r.id JOIN product p ON p.id=l.product
            WHERE r.day BETWEEN @p0 AND @p1 GROUP BY p.id ORDER BY sales DESC,p.name
            """, r => new Leader(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetBoolean(3), r.GetInt64(4),r.GetString(5)), start, end);
        var stock = db.Query("SELECT name,barcode,stock,weighted,cost,unit_label FROM product WHERE track_stock=1 ORDER BY name",
            r => new StockValue(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetBoolean(3), r.GetInt64(4),
                Round(r.GetInt64(2) * r.GetInt64(4), r.GetBoolean(3) ? 1000 : 1),r.GetString(5)));
        var expenses = db.Query("""
            SELECT x.day,e.name,x.reason,x.amount,x.shift_id IS NOT NULL FROM expense x JOIN employee e ON e.id=x.employee
            WHERE x.day BETWEEN @p0 AND @p1 ORDER BY x.occurred DESC
            """, r => new ExpenseRow(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetBoolean(4)), start, end);
        var shifts = finance.PeriodShifts(db, start, end);
        return new(days, best, stock, expenses, shifts);
    }

    public DashboardData Dashboard(string user)
    {
        using var db=store.Open();
        using var tx=db.BeginTransaction(deferred:true);
        Authorize(db,user,true);
        var now=store.Now;
        var today=Day(now);
        var days=Daily(db,Day(now.AddDays(-6)),today).ToDictionary(x=>x.Day);
        var week=Enumerable.Range(-6,7).Select(offset=>{
            var day=Day(now.AddDays(offset));
            return days.GetValueOrDefault(day)??new Summary(day,0,0,0,0);
        }).ToList();
        return new(week[^1],week,
            db.Value<long>("SELECT count(*) FROM product WHERE track_stock=1 AND stock>0 AND stock<=minimum"),
            db.Value<long>("SELECT count(*) FROM product WHERE track_stock=1 AND stock=0"),
            db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM customer_ledger"),
            db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM supplier_ledger"));
    }

    static readonly Dictionary<string,Func<Summary,long>> Metrics=new()
    {
        ["Sales"]=d=>d.Sales, ["Revenue"]=d=>d.Revenue, ["Discounts"]=d=>d.Discounts,
        ["Refunds"]=d=>d.Refunds, ["Net sales"]=d=>d.Net, ["Cash"]=d=>d.Cash,
        ["Card"]=d=>d.Card, ["Credit sales"]=d=>d.Credit, ["Cash repayments"]=d=>d.CashRepayments,
        ["Card repayments"]=d=>d.CardRepayments, ["Cost"]=d=>d.Cost,
        ["Gross profit"]=d=>d.Profit, ["Expenses"]=d=>d.Expenses, ["After expenses"]=d=>d.AfterExpenses
    };
    public static string[] ReportColumns=>Metrics.Keys.ToArray();

    public ReportTable CustomReport(string user,ReportRequest input)
    {
        using var db=store.Open();
        Authorize(db,user,true);
        static DateOnly Parse(string date)=>DateOnly.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out var day)?day:throw new StoreError("Choose a valid date range.");
        if(Parse(input.From)>Parse(input.To))throw new StoreError("Choose a valid date range.");
        var columns=input.Columns;
        if(columns==null||columns.Length==0||columns.Length>Metrics.Count||columns.Any(x=>x==null||!Metrics.ContainsKey(x))||
            columns.Distinct().Count()!=columns.Length)throw new StoreError("Select distinct report columns.");
        var rows=Daily(db,input.From,input.To).Select(d=>new ReportRow(d.Day,columns.Select(c=>Metrics[c](d)).ToArray())).ToList();
        try
        {
            return new(columns,rows,Enumerable.Range(0,columns.Length).Select(i=>rows.Sum(r=>r.Values[i])).ToArray());
        }
        catch(OverflowException){throw new StoreError("Report total too large. Choose a shorter period.");}
    }
}
