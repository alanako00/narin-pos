using System.Text.Json;

namespace Market.Core.Infrastructure;

internal sealed class ConfigurationService(StoreDatabase store) : IConfigurationOperations
{
    public AccessView AccessFor(string user)
    {
        using var db = store.Open(snapshot:true);
        var staff = Authorize(db, user);
        var role = ConfigurationReader.Role(db,staff);
        var plan = db.Plan;
        var actions = role.Permissions.Where(x => db.Enabled(x switch
        {
            "customers.edit" => "customers", "shifts.manage" => "shifts", _ => x
        })).ToList();
        if (plan.Rules.OwnerRefundApproval && !staff.Owner) actions.Remove("returns");
        if (role.Permissions.Contains("customers") && !db.Enabled("customers") && db.Outstanding("customers",user))
            actions.Add("collect");
        if (role.Permissions.Contains("purchasing") && !db.Enabled("purchasing") && db.Outstanding("purchasing",user))
            actions.Add("settleOrders");
        if (role.Permissions.Contains("heldSales") && !db.Enabled("heldSales") && db.Outstanding("heldSales",user))
            actions.Add("resume");
        if (db.Enabled("cashDrawer") && plan.Rules.OpenCashDrawer) actions.Add("cashDrawer");
        return new(role.Name, actions.ToArray(), plan.Rules, plan.Package, plan.Revision);
    }

    public StoreConfiguration Configuration(string user)
    {
        using var db = store.Open(snapshot:true);
        RequireOwner(db,user);
        var plan = db.Plan;
        var history = db.Connection.Query("""
            SELECT h.revision,h.document,h.applied,e.name FROM configuration_history h JOIN employee e ON e.id=h.actor
            ORDER BY revision DESC
            """, r => {
                var old = db.Reader.Verify(r.GetString(1),plan.Identity);
                return new RevisionInfo(r.GetInt64(0),old.Package,r.GetString(2),r.GetString(3),old.RollbackOf);
            });
        var roles = db.Connection.Query("SELECT name,permissions FROM employee_role ORDER BY name",
            r => new EmployeeRole(r.GetString(0),JsonSerializer.Deserialize<string[]>(r.GetString(1))!));
        var assignments = db.Connection.Query("SELECT employee,role FROM role_assignment",
            r => new RoleAssignment(r.GetString(0),r.GetString(1)));
        return new(plan.Identity,plan.Revision,plan.Package,[..plan.Features],plan.Rules,
            history,[..RoleRules.All],roles,assignments);
    }

    public void ImportConfiguration(string user, string document) => store.Write(db =>
    {
        RequireOwner(db,user);
        var current = db.Plan;
        var next = db.Reader.Verify(document,current.Identity);
        if (next.Revision <= current.Revision)
            throw new StoreError("A newer signed revision is required.");
        if (next.RollbackOf is long target)
        {
            var prior = db.Connection.Value<string>("SELECT document FROM configuration_history WHERE revision=@p0",target)
                ?? throw new StoreError("Unknown rollback revision.");
            var previous = db.Reader.Verify(prior,current.Identity);
            if (previous.Package != next.Package || previous.Rules != next.Rules ||
                !previous.Features.ToHashSet().SetEquals(next.Features))
                throw new StoreError("Rollback content differs from the selected revision.");
        }
        var settings = Switches.Set(db.Preferences,next.Features);
        SettingsData.SaveSettings(db,settings.Type,settings);
        db.Connection.Run("INSERT INTO configuration_history VALUES(@p0,@p1,@p2,@p3)",
            next.Revision,document,store.Now.ToString("O"),user);
        db.Connection.Run("UPDATE installation SET revision=@p0 WHERE singleton=1",next.Revision);
        store.Audit(db,user,next.RollbackOf == null ? "Configuration applied" : "Configuration rollback",
            $"{next.Package} revision {next.Revision} from {current.Revision} target {next.RollbackOf}");
        return true;
    });

    public void SaveRole(string user, EmployeeRole role) => store.Write(db =>
    {
        RequireOwner(db,user);
        var name = Required(role.Name,40);
        if (new[]{"Owner","Manager","Cashier"}.Contains(name,StringComparer.OrdinalIgnoreCase))
            throw new StoreError("Choose a custom role name.");
        RoleRules.Validate(role.Permissions);
        var permissions = JsonSerializer.Serialize(role.Permissions);
        db.Connection.Run("""
            INSERT INTO employee_role VALUES(@p0,@p1)
            ON CONFLICT(name) DO UPDATE SET permissions=excluded.permissions
            """,name,permissions);
        db.Connection.Run("UPDATE employee SET epoch=epoch+1 WHERE id IN (SELECT employee FROM role_assignment WHERE role=@p0 COLLATE NOCASE)",name);
        store.Audit(db,user,"Role permissions",name+" "+permissions);
        return true;
    });

    public void AssignRole(string user, RoleAssignment assignment) => store.Write(db =>
    {
        RequireOwner(db,user);
        var id = assignment.Employee;
        if (id == user || db.Connection.Value<long>("SELECT COUNT(*) FROM employee WHERE id=@p0 AND manager=0",id)!=1)
            throw new StoreError("Choose an employee other than the owner.");
        if (assignment.Role == null)
            db.Connection.Run("DELETE FROM role_assignment WHERE employee=@p0",id);
        else
        {
            var role = db.Connection.Value<string>("SELECT name FROM employee_role WHERE name=@p0",assignment.Role)
                ?? throw new StoreError("Unknown employee role.");
            db.Connection.Run("INSERT INTO role_assignment VALUES(@p0,@p1) ON CONFLICT(employee) DO UPDATE SET role=excluded.role",id,role);
        }
        db.Connection.Run("UPDATE employee SET epoch=epoch+1 WHERE id=@p0",id);
        store.Audit(db,user,"Role assignment",$"{id} {assignment.Role ?? "restore original role"}");
        return true;
    });
}
