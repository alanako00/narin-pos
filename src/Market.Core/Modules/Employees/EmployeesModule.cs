using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;

namespace Market.Core.Modules.Employees;

internal sealed class EmployeesModule(StoreDatabase store) : IEmployees, IEmployeeSetup
{
    static readonly PasswordHasher<string> Hasher = new();

    public Staff Me(string user)
    {
        using var db = store.Open();
        return Authorize(db, user);
    }

    public Staff SignIn(Login login)
    {
        using var db = store.Open();
        var entry = db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL,hash FROM employee WHERE name=@p0 AND active=1",
            r => (User: ReadStaff(r), Hash: r.GetString(7)), Required(login.Name, 40)).SingleOrDefault();
        if (entry.User == null || login.Password is not { Length: > 0 and <= 128 } ||
            Hasher.VerifyHashedPassword(entry.User.Id, entry.Hash, login.Password) == PasswordVerificationResult.Failed)
        {
            if (db.Value<long>("SELECT COUNT(*) FROM store") != 0) store.Audit(db, null, "Sign-in failed", "Invalid credentials");
            throw new StoreError("Incorrect username or password.");
        }
        store.Audit(db, entry.User.Id, "Sign in", entry.User.Name);
        return entry.User;
    }

    public void SignOut(string user)
    {
        using var db = store.Open();
        store.Audit(db, user, "Sign out", "Session ended");
    }

    public Staff CreateUser(SqliteConnection db, Login login, bool manager)
    {
        var name = Required(login.Name, 40);
        if (login.Password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(login.Password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        var id = Key();
        db.Run("INSERT INTO employee(id,name,hash,manager) VALUES(@p0,@p1,@p2,@p3)",
            id, name, Hasher.HashPassword(id, login.Password), manager);
        return new Staff(id, name, manager, true, manager);
    }

    public Staff AddCashier(string user, Login login) => store.Write(db =>
    {
        RequireOwner(db, user);
        var created = CreateUser(db, login, false);
        store.Audit(db, user, "New cashier", created.Name);
        return created;
    });

    public bool SetActive(string user, string id, bool active) => store.Write(db =>
    {
        RequireOwner(db, user);
        var changed = db.Run("UPDATE employee SET active=@p0,epoch=epoch+1 WHERE id=@p1 AND manager=0", active, id) == 1;
        if (changed) store.Audit(db, user, active ? "Enable" : "Disable", db.Value<string>("SELECT name FROM employee WHERE id=@p0", id)!);
        return changed;
    });

    public List<Staff> Team(string user)
    {
        using var db = store.Open();
        RequireOwner(db, user);
        return db.Query("SELECT id,name,manager,active,supervisor,epoch,recovery IS NOT NULL FROM employee ORDER BY manager DESC,name", ReadStaff);
    }

    public List<Change> Log(string user, long before = long.MaxValue)
    {
        using var db = store.Open();
        RequireOwner(db, user);
        return db.Query("""
            SELECT a.number,a.occurred,COALESCE(e.name,'System'),a.action,a.detail
            FROM audit a LEFT JOIN employee e ON e.id=a.employee
            WHERE a.number<@p0 ORDER BY a.number DESC LIMIT 150
            """, r => new Change(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)), before);
    }

    public Staff AddStaff(string user, StaffInput member) => store.Write(db =>
    {
        RequireOwner(db, user);
        var staff = CreateUser(db, new(member.Name, member.Password), false);
        if (member.Manager) db.Run("UPDATE employee SET supervisor=1 WHERE id=@p0", staff.Id);
        store.Audit(db, user, member.Manager ? "New manager" : "New cashier", staff.Name);
        return Authorize(db, staff.Id);
    });

    static void Confirm(SqliteConnection db, string user, string current)
    {
        if (string.IsNullOrEmpty(current) || current.Length > 128 ||
            Hasher.VerifyHashedPassword(user, db.Value<string>("SELECT hash FROM employee WHERE id=@p0", user)!, current) == PasswordVerificationResult.Failed)
            throw new StoreError("Incorrect password.");
    }

    public string RecoveryCode(string user, string current) => store.Write(db =>
    {
        RequireOwner(db, user);
        Confirm(db, user, current);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        db.Run("UPDATE employee SET recovery=@p0 WHERE id=@p1", Hasher.HashPassword(user, code), user);
        store.Audit(db, user, "Recovery code", "Issued");
        return code;
    });

    static void Password(SqliteConnection db, string id, string password)
    {
        if (password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        db.Run("UPDATE employee SET hash=@p0,epoch=epoch+1,recovery=NULL WHERE id=@p1", Hasher.HashPassword(id, password), id);
    }

    public bool ChangePassword(string user, string target, Credentials data) => store.Write(db =>
    {
        if (user != target) RequireOwner(db, user);
        Authorize(db, user);
        Confirm(db, user, data.Current);
        var account = Authorize(db, target);
        Password(db, target, data.Password);
        store.Audit(db, user, "Password changed", account.Name);
        return true;
    });

    public bool Recover(Reset reset) => store.Write(db =>
    {
        var owner = db.Query("SELECT id,recovery FROM employee WHERE manager=1 AND active=1 AND name=@p0 AND recovery IS NOT NULL",
            r => (Id: r.GetString(0), Code: r.GetString(1)), Required(reset.Name, 40)).SingleOrDefault();
        if (owner.Id == null || reset.Code is not { Length: 48 } ||
           Hasher.VerifyHashedPassword(owner.Id, owner.Code, reset.Code.ToUpperInvariant()) == PasswordVerificationResult.Failed)
            throw new StoreError("Invalid recovery code or username.");
        Password(db, owner.Id, reset.Password);
        store.Audit(db, owner.Id, "Owner recovery", "Code consumed");
        return true;
    });
}
