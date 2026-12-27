namespace Market.Core.Infrastructure;

internal static class EmployeesData
{
    internal static List<(Staff User, string Hash)> Credentials(StoreSession db, Login login) =>
        db.Connection.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL,hash FROM employee WHERE name=@p0 AND active=1",
            r => (User: ReadStaff(r), Hash: r.GetString(7)), Required(login.Name, 40));

    internal static long StoreCount(StoreSession db) =>
        db.Connection.Value<long>("SELECT COUNT(*) FROM store");

    internal static int InsertEmployee(StoreSession db, string id, string name, bool manager, string hash) =>
        db.Connection.Run("INSERT INTO employee(id,name,hash,manager) VALUES(@p0,@p1,@p2,@p3)",
            id, name, hash, manager);

    internal static int SetActive(StoreSession db, bool active, string id) =>
        db.Connection.Run("UPDATE employee SET active=@p0,epoch=epoch+1 WHERE id=@p1 AND manager=0", active, id);

    internal static string? EmployeeName(StoreSession db, string id) =>
        db.Connection.Value<string>("SELECT name FROM employee WHERE id=@p0", id);

    internal static List<Staff> Team(StoreSession db) =>
        db.Connection.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL FROM employee ORDER BY manager DESC,name", ReadStaff);

    internal static List<Change> AuditHistory(StoreSession db, long before) =>
        db.Connection.Query("""
            SELECT a.number,a.occurred,COALESCE(e.name,'System'),a.action,a.detail
            FROM audit a LEFT JOIN employee e ON e.id=a.employee
            WHERE a.number<@p0 ORDER BY a.number DESC LIMIT 150
            """, r => new Change(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)), before);

    internal static int MakeSupervisor(StoreSession db, Staff staff) =>
        db.Connection.Run("UPDATE employee SET supervisor=1 WHERE id=@p0", staff.Id);

    internal static string? PasswordHash(StoreSession db, string user) =>
        db.Connection.Value<string>("SELECT hash FROM employee WHERE id=@p0", user);

    internal static int SetRecovery(StoreSession db, string user, string hash) =>
        db.Connection.Run("UPDATE employee SET recovery=@p0 WHERE id=@p1", hash, user);

    internal static int SetPassword(StoreSession db, string id, string hash) =>
        db.Connection.Run("UPDATE employee SET hash=@p0,epoch=epoch+1,recovery=NULL WHERE id=@p1", hash, id);

    internal static List<(string Id, string Code)> RecoveryAccount(StoreSession db, Reset reset) =>
        db.Connection.Query("SELECT id,recovery FROM employee WHERE manager=1 AND active=1 AND name=@p0 AND recovery IS NOT NULL",
            r => (Id: r.GetString(0), Code: r.GetString(1)), Required(reset.Name, 40));
}
