using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Market.Core.Infrastructure;

// One verifier per store. Cache only the last verified envelope, never a mutable permission decision.
internal sealed class ConfigurationReader(Func<string, CustomerPlan>? verifier = null)
{
    readonly Func<string, CustomerPlan> verify = verifier ?? OfflineConfiguration.Verify;
    sealed record Verified(string Document, CustomerPlan Plan);
    volatile Verified? last;

    internal CustomerPlan Verify(string document, Installation identity)
    {
        var cached = last;
        if (cached == null || cached.Document != document)
        {
            cached = new Verified(document, verify(document));
            last = cached;
        }
        if (cached.Plan.Identity != identity) throw new StoreError("Configuration belongs to a different customer, store or installation.");
        return cached.Plan;
    }

    internal CustomerPlan Load(SqliteConnection db)
    {
        var entry = db.Query("""
            SELECT customer,branch,installation,i.revision,h.document,
                   COALESCE((SELECT MAX(revision) FROM configuration_history),0)
            FROM installation i CROSS JOIN store s
            LEFT JOIN configuration_history h ON h.revision=i.revision
            WHERE i.singleton=1 AND s.singleton=1
            """, r => (Id:new Installation(r.GetString(0),r.GetString(1),r.GetString(2)),
                Revision:r.GetInt64(3), Document:r.IsDBNull(4)?null:r.GetString(4), Latest:r.GetInt64(5))).SingleOrDefault();
        if (entry.Id == null || entry.Latest != entry.Revision)
            throw new StoreError("[DB-CONFIG] Missing identity or inconsistent revision history.");
        if (entry.Revision == 0)
            return new(1, entry.Id, 0, "legacy", FeatureRegistry.Legacy, new());
        var plan = Verify(entry.Document!, entry.Id);
        if (plan.Revision != entry.Revision) throw new StoreError("[DB-CONFIG] Signed revision mismatch.");
        return plan;
    }

    internal void CheckHistory(SqliteConnection db)
    {
        var current = Load(db);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT revision,document FROM configuration_history ORDER BY revision";
        using var rows = command.ExecuteReader();
        while (rows.Read())
            if (Verify(rows.GetString(1), current.Identity).Revision != rows.GetInt64(0))
                throw new StoreError("[DB-CONFIG] Invalid historical revision.");
    }

    internal static string[] ReadPermissions(string encoded)
    {
        try
        {
            var permissions = JsonSerializer.Deserialize<string[]>(encoded);
            RoleRules.Validate(permissions!);
            return permissions!;
        }
        catch (Exception ex) when (ex is JsonException or StoreError)
        {
            throw new StoreError("[DB-ROLE] Invalid employee permissions.");
        }
    }

    internal static EmployeeRole Role(StoreSession db, Staff staff)
    {
        if (staff.Owner) return new("Owner", RoleRules.All);
        var role = db.Connection.Query("""
            SELECT a.role,r.permissions FROM role_assignment a LEFT JOIN employee_role r ON a.role=r.name
            WHERE a.employee=@p0
            """, r => new EmployeeRole(r.GetString(0), ReadPermissions(r.GetString(1))), staff.Id)
            .SingleOrDefault();
        if (role != null) return role;
        return staff.Manager ? new("Manager",RoleRules.All) : new("Cashier",RoleRules.Cashier);
    }
}
