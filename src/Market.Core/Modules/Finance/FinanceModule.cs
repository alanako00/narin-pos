using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Finance;

internal sealed class FinanceModule(StoreDatabase store) : IFinance, IShiftPosting
{
    const string ShiftQuery = """
        SELECT s.id,s.employee,e.name,s.day,s.opened,s.opening,s.closed,s.counted,
        COALESCE((SELECT SUM(total-card-credit) FROM receipt WHERE shift_id=s.id AND original IS NULL),0),
        COALESCE((SELECT SUM(total-card-credit) FROM receipt WHERE shift_id=s.id AND original IS NOT NULL),0),
        COALESCE((SELECT SUM(amount) FROM expense WHERE shift_id=s.id),0),
        COALESCE((SELECT SUM(CASE WHEN original IS NULL THEN card ELSE -card END) FROM receipt WHERE shift_id=s.id),0),
        COALESCE((SELECT SUM(cash) FROM customer_ledger WHERE shift_id=s.id),0),
        COALESCE((SELECT SUM(card) FROM customer_ledger WHERE shift_id=s.id),0)
        FROM shift s JOIN employee e ON e.id=s.employee
        """;
    static Shift ReadShift(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), r.GetString(2),
        r.GetString(3), r.GetString(4), r.GetInt64(5), r.IsDBNull(6) ? null : r.GetString(6),
        r.IsDBNull(7) ? null : r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10), r.GetInt64(11),r.GetInt64(12),r.GetInt64(13));

    public List<Shift> Shifts(string user)
    {
        using var db = store.Open();
        var staff = Authorize(db, user);
        return db.Query(ShiftQuery + " WHERE (@p0=1 OR s.employee=@p1) ORDER BY s.closed IS NULL DESC,s.opened DESC LIMIT 100", ReadShift, staff.Manager, user);
    }

    public string EnsureShift(SqliteConnection db, string user, DateTimeOffset at, long? opening = null)
    {
        var active = db.Query("SELECT id,day FROM shift WHERE employee=@p0 AND closed IS NULL",
            r => (Id: r.GetString(0), Day: r.GetString(1)), user).SingleOrDefault();
        if (active.Id != null)
        {
            if (opening != null) throw new StoreError("A shift is already open.");
            if (active.Day != Day(at)) throw new StoreError("Close the previous day’s shift first.");
            return active.Id;
        }
        if (opening is < 0 or > StoreLimits.OpeningCashOrExpense) throw new StoreError("Invalid opening cash.");
        var id = Key();
        db.Run("INSERT INTO shift(id,employee,day,opened,opening) VALUES(@p0,@p1,@p2,@p3,@p4)",
            id, user, Day(at), at.ToString("O"), opening ?? 0);
        store.Audit(db, user, "Open shift", $"{opening ?? 0} IQD");
        return id;
    }

    public string StartShift(string user, long amount) => store.Write(db =>
    {
        Authorize(db, user);
        return EnsureShift(db, user, store.Now, amount);
    });

    public Shift CloseShift(string user, CloseCount count) => store.Write(db =>
    {
        var staff = Authorize(db, user);
        if (count.Amount is < 0 or > StoreLimits.Tender) throw new StoreError("Invalid closing cash.");
        if (db.Run("""
            UPDATE shift SET counted=@p0,closed=@p1,closed_by=@p2
            WHERE id=@p3 AND closed IS NULL AND (employee=@p2 OR @p4=1)
            """, count.Amount, store.Now.ToString("O"), user, count.Id, staff.Manager) != 1)
            throw new StoreError("Unable to close this shift.");
        var shift = db.Query(ShiftQuery + " WHERE s.id=@p0", ReadShift, count.Id).Single();
        store.Audit(db, user, "Close shift", $"{shift.Name} · {count.Amount} IQD · Δ {shift.Difference}");
        return shift;
    });

    public bool Spend(string user, Expense cost) => store.Write(db =>
    {
        Authorize(db, user, true);
        if (cost.Id == Guid.Empty || cost.Amount is <= 0 or > StoreLimits.OpeningCashOrExpense) throw new StoreError("Invalid expense.");
        var now = store.Now;
        var shift = cost.Drawer ? EnsureShift(db, user, now) : null;
        db.Run("INSERT INTO expense VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)", cost.Id.ToString("N"), user,
            Day(now), now.ToString("O"), Required(cost.Reason, 120), cost.Amount, shift);
        store.Audit(db, user, "Expense", $"{cost.Reason} · {cost.Amount} IQD");
        return true;
    });
    public List<Shift> PeriodShifts(SqliteConnection db, string start, string end) =>
        db.Query(ShiftQuery + " WHERE s.day BETWEEN @p0 AND @p1 ORDER BY s.opened DESC", ReadShift, start, end);
}
