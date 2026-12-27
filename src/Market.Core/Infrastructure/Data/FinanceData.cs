using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal static class FinanceData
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

    internal static List<Shift> ShiftHistory(StoreSession db, Staff staff, string user) =>
        db.Connection.Query(ShiftQuery + " WHERE (@p0=1 OR s.employee=@p1) ORDER BY s.closed IS NULL DESC,s.opened DESC LIMIT 100", ReadShift, staff.Manager, user);

    internal static List<(string Id, string Day)> OpenShift(StoreSession db, string user) =>
        db.Connection.Query("SELECT id,day FROM shift WHERE employee=@p0 AND closed IS NULL",
            r => (Id: r.GetString(0), Day: r.GetString(1)), user);

    internal static int InsertShift(StoreSession db, string id, string user, DateTimeOffset at, long? opening) =>
        db.Connection.Run("INSERT INTO shift(id,employee,day,opened,opening) VALUES(@p0,@p1,@p2,@p3,@p4)",
            id, user, Day(at), at.ToString("O"), opening ?? 0);

    internal static int CloseShift(StoreSession db, CloseCount count, string user, Staff staff, DateTimeOffset timestamp) =>
        db.Connection.Run("""
            UPDATE shift SET counted=@p0,closed=@p1,closed_by=@p2
            WHERE id=@p3 AND closed IS NULL AND (employee=@p2 OR @p4=1)
            """, count.Amount, timestamp.ToString("O"), user, count.Id, staff.Manager);

    internal static List<Shift> FindShift(StoreSession db, CloseCount count) =>
        db.Connection.Query(ShiftQuery + " WHERE s.id=@p0", ReadShift, count.Id);

    internal static int InsertExpense(StoreSession db, Expense cost, string user, DateTimeOffset now, string? shift) =>
        db.Connection.Run("INSERT INTO expense VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6)", cost.Id.ToString("N"), user,
            Day(now), now.ToString("O"), Required(cost.Reason, 120), cost.Amount, shift);

    internal static List<Shift> PeriodShifts(StoreSession db, string start, string end) =>
        db.Connection.Query(ShiftQuery + " WHERE s.day BETWEEN @p0 AND @p1 ORDER BY s.opened DESC", ReadShift, start, end);
}
