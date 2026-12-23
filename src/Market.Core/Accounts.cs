using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;

namespace Market.Core;

public sealed partial class Shop
{
    static void RequireOwner(SqliteConnection db, string user)
    {
        if (!Authorize(db, user).Owner) throw new UnauthorizedAccessException();
    }

    void Audit(SqliteConnection db, string? user, string action, string detail) =>
        db.Run("INSERT INTO audit(employee,occurred,action,detail) VALUES(@p0,@p1,@p2,@p3)",
                user, Now.ToString("O"), action, detail);

    public List<Change> Log(string user, long before = long.MaxValue)
    {
        using var db = Open();
        RequireOwner(db, user);
        return db.Query("""
            SELECT a.number,a.occurred,COALESCE(e.name,'System'),a.action,a.detail
            FROM audit a LEFT JOIN employee e ON e.id=a.employee
            WHERE a.number<@p0 ORDER BY a.number DESC LIMIT 150
            """, r => new Change(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)), before);
    }

    public Staff AddStaff(string user, StaffInput member) => Write(db =>
    {
        RequireOwner(db, user);
        var staff = CreateUser(db, new(member.Name, member.Password), false);
        if (member.Manager) db.Run("UPDATE employee SET supervisor=1 WHERE id=@p0", staff.Id);
        Audit(db, user, member.Manager ? "New manager" : "New cashier", staff.Name);
        return Authorize(db, staff.Id);
    });

    static void Confirm(SqliteConnection db, string user, string current)
    {
        if (string.IsNullOrEmpty(current) || current.Length > 128 ||
            Hasher.VerifyHashedPassword(user, db.Value<string>("SELECT hash FROM employee WHERE id=@p0", user)!, current) == PasswordVerificationResult.Failed)
            throw new StoreError("Incorrect password.");
    }

    public string RecoveryCode(string user, string current) => Write(db =>
    {
        RequireOwner(db, user);
        Confirm(db, user, current);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        db.Run("UPDATE employee SET recovery=@p0 WHERE id=@p1", Hasher.HashPassword(user, code), user);
        Audit(db, user, "Recovery code", "Issued");
        return code;
    });

    static void Password(SqliteConnection db, string id, string password)
    {
        if (password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        db.Run("UPDATE employee SET hash=@p0,epoch=epoch+1,recovery=NULL WHERE id=@p1", Hasher.HashPassword(id, password), id);
    }

    public bool ChangePassword(string user, string target, Credentials data) => Write(db =>
    {
        if (user != target) RequireOwner(db, user);
        Authorize(db, user);
        Confirm(db, user, data.Current);
        var account = Authorize(db, target);
        Password(db, target, data.Password);
        Audit(db, user, "Password changed", account.Name);
        return true;
    });

    public bool Recover(Reset reset) => Write(db =>
    {
        var owner = db.Query("SELECT id,recovery FROM employee WHERE manager=1 AND active=1 AND name=@p0 AND recovery IS NOT NULL",
            r => (Id: r.GetString(0), Code: r.GetString(1)), Required(reset.Name, 40)).SingleOrDefault();
        if (owner.Id == null || reset.Code is not { Length: 48 } ||
           Hasher.VerifyHashedPassword(owner.Id, owner.Code, reset.Code.ToUpperInvariant()) == PasswordVerificationResult.Failed)
            throw new StoreError("Invalid recovery code or username.");
        Password(db, owner.Id, reset.Password);
        Audit(db, owner.Id, "Owner recovery", "Code consumed");
        return true;
    });
}
