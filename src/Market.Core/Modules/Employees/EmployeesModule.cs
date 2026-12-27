using Microsoft.AspNetCore.Identity;
using System.Security.Cryptography;

namespace Market.Core.Modules.Employees;

internal sealed class EmployeesModule(IStoreTransactions store) : IEmployees, IEmployeeSetup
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
        var entry = EmployeesData.Credentials(db, login).SingleOrDefault();
        if (entry.User == null || login.Password is not { Length: > 0 and <= 128 } ||
            Hasher.VerifyHashedPassword(entry.User.Id, entry.Hash, login.Password) == PasswordVerificationResult.Failed)
        {
            if (EmployeesData.StoreCount(db) != 0) store.Audit(db, null, "Sign-in failed", "Invalid credentials");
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

    public Staff CreateUser(StoreSession db, Login login, bool manager)
    {
        var name = Required(login.Name, 40);
        if (login.Password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(login.Password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        var id = Key();
        EmployeesData.InsertEmployee(db, id, name, manager, Hasher.HashPassword(id, login.Password));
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
        var changed = EmployeesData.SetActive(db, active, id) == 1;
        if (changed) store.Audit(db, user, active ? "Enable" : "Disable", EmployeesData.EmployeeName(db, id)!);
        return changed;
    });

    public List<Staff> Team(string user)
    {
        using var db = store.Open();
        RequireOwner(db, user);
        return EmployeesData.Team(db);
    }

    public List<Change> Log(string user, long before = long.MaxValue)
    {
        using var db = store.Open();
        RequireOwner(db, user);
        return EmployeesData.AuditHistory(db, before);
    }

    public Staff AddStaff(string user, StaffInput member) => store.Write(db =>
    {
        RequireOwner(db, user);
        var staff = CreateUser(db, new(member.Name, member.Password), false);
        if (member.Manager) EmployeesData.MakeSupervisor(db, staff);
        store.Audit(db, user, member.Manager ? "New manager" : "New cashier", staff.Name);
        return Authorize(db, staff.Id);
    });

    static void Confirm(StoreSession db, string user, string current)
    {
        if (string.IsNullOrEmpty(current) || current.Length > 128 ||
            Hasher.VerifyHashedPassword(user, EmployeesData.PasswordHash(db, user)!, current) == PasswordVerificationResult.Failed)
            throw new StoreError("Incorrect password.");
    }

    public string RecoveryCode(string user, string current) => store.Write(db =>
    {
        RequireOwner(db, user);
        Confirm(db, user, current);
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        EmployeesData.SetRecovery(db, user, Hasher.HashPassword(user, code));
        store.Audit(db, user, "Recovery code", "Issued");
        return code;
    });

    static void Password(StoreSession db, string id, string password)
    {
        if (password is not { Length: >= 10 and <= 128 } || string.IsNullOrWhiteSpace(password))
            throw new StoreError("Use a password of 10 to 128 characters.");
        EmployeesData.SetPassword(db, id, Hasher.HashPassword(id, password));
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
        var owner = EmployeesData.RecoveryAccount(db, reset).SingleOrDefault();
        if (owner.Id == null || reset.Code is not { Length: 48 } ||
           Hasher.VerifyHashedPassword(owner.Id, owner.Code, reset.Code.ToUpperInvariant()) == PasswordVerificationResult.Failed)
            throw new StoreError("Invalid recovery code or username.");
        Password(db, owner.Id, reset.Password);
        store.Audit(db, owner.Id, "Owner recovery", "Code consumed");
        return true;
    });
}
