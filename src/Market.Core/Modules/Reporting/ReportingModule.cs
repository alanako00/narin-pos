using System.Globalization;

namespace Market.Core.Modules.Reporting;

internal sealed class ReportingModule(IStoreTransactions store, IShiftPosting finance) : IReporting
{
    static (string Start, string End) Range(string period)
    {
        var date = period.Length switch { 4 => period + "-01-01", 7 => period + "-01", 10 => period, _ => "" };
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            throw new StoreError("Choose a day, month or year.");
        return (date, period.Length switch { 4 => period + "-12-31", 7 => period + "-" + DateTime.DaysInMonth(day.Year, day.Month), _ => date });
    }

    static List<Summary> Daily(StoreSession db, string start, string end) => ReportingData.Daily(db, start, end);

    public List<Summary> Report(string user, string period)
    {
        using var db = store.Open();
        Demand(db, user, "reports");
        var (start, end) = Range(period);
        return Daily(db, start, end);
    }

    public Overview Overview(string user, string period)
    {
        using var db = store.Open(snapshot: true);
        Demand(db, user, "reports");
        var (start, end) = Range(period);
        var days = Daily(db, start, end);
        var best = ReportingData.BestSellers(db, start, end);
        var stock = ReportingData.Valuation(db);
        var expenses = ReportingData.Expenses(db, start, end);
        var shifts = finance.PeriodShifts(db, start, end);
        return new(days, best, stock, expenses, shifts);
    }

    public DashboardData Dashboard(string user)
    {
        using var db = store.Open(snapshot: true);
        var actor = Demand(db, user, "dashboard");
        var now = store.Now;
        var today = Day(now);
        var days = Daily(db, Day(now.AddDays(-6)), today).ToDictionary(x => x.Day);
        var week = Enumerable.Range(-6, 7).Select(offset =>
        {
            var day = Day(now.AddDays(offset));
            return days.GetValueOrDefault(day) ?? new Summary(day, 0, 0, 0, 0);
        }).ToList();
        return new(week[^1], week,
            ReportingData.LowStock(db),
            ReportingData.OutOfStock(db),
            db.Enabled("customers") && Permitted(db, actor, "customers") ? ReportingData.Receivables(db) : 0,
            db.Enabled("purchasing") && Permitted(db, actor, "purchasing") ? ReportingData.Payables(db) : 0);
    }

    static readonly Dictionary<string, Func<Summary, long>> Metrics = new()
    {
        ["Sales"] = d => d.Sales,
        ["Revenue"] = d => d.Revenue,
        ["Discounts"] = d => d.Discounts,
        ["Refunds"] = d => d.Refunds,
        ["Net sales"] = d => d.Net,
        ["Cash"] = d => d.Cash,
        ["Card"] = d => d.Card,
        ["Credit sales"] = d => d.Credit,
        ["Cash repayments"] = d => d.CashRepayments,
        ["Card repayments"] = d => d.CardRepayments,
        ["Cost"] = d => d.Cost,
        ["Gross profit"] = d => d.Profit,
        ["Expenses"] = d => d.Expenses,
        ["After expenses"] = d => d.AfterExpenses
    };
    public static string[] ReportColumns => Metrics.Keys.ToArray();

    public ReportTable CustomReport(string user, ReportRequest input)
    {
        using var db = store.Open();
        Demand(db, user, "customReports");
        static DateOnly Parse(string date) => DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var day) ? day : throw new StoreError("Choose a valid date range.");
        if (Parse(input.From) > Parse(input.To)) throw new StoreError("Choose a valid date range.");
        var columns = input.Columns;
        if (columns == null || columns.Length == 0 || columns.Length > Metrics.Count || columns.Any(x => x == null || !Metrics.ContainsKey(x)) ||
            columns.Distinct().Count() != columns.Length) throw new StoreError("Select distinct report columns.");
        var rows = Daily(db, input.From, input.To).Select(d => new ReportRow(d.Day, columns.Select(c => Metrics[c](d)).ToArray())).ToList();
        try
        {
            return new(columns, rows, Enumerable.Range(0, columns.Length).Select(i => rows.Sum(r => r.Values[i])).ToArray());
        }
        catch (OverflowException) { throw new StoreError("Report total too large. Choose a shorter period."); }
    }
}
