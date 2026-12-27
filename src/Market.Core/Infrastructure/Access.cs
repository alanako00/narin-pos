using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal static class Access
{
    internal static Staff Authorize(StoreSession db, string id, bool manager = false) =>
        Authorize(db.Connection, id, manager);

    internal static void RequireOwner(StoreSession db, string user) => RequireOwner(db.Connection, user);

    static Staff Authorize(SqliteConnection db, string id, bool manager = false)
    {
        var staff = db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL FROM employee WHERE id=@p0 AND active=1",
            ReadStaff, id).SingleOrDefault() ?? throw new UnauthorizedAccessException();
        if (manager && !staff.Manager) throw new UnauthorizedAccessException();
        return staff;
    }

    internal static Staff ReadStaff(SqliteDataReader row) =>
        new(row.GetString(0), row.GetString(1), row.GetBoolean(2) || row.GetBoolean(4), row.GetBoolean(3), row.GetBoolean(2), row.GetInt32(5), row.GetBoolean(6));

    internal static void RequireOwner(SqliteConnection db, string user)
    {
        if (!Authorize(db, user).Owner) throw new UnauthorizedAccessException();
    }

    internal static void Audit(SqliteConnection db, DateTimeOffset now, string? user, string action, string detail) =>
        db.Run("INSERT INTO audit(employee,occurred,action,detail) VALUES(@p0,@p1,@p2,@p3)",
                user, now.ToString("O"), action, detail);

}
