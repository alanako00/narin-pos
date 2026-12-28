using Microsoft.Win32;
using System.Text.Json;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement ConfigurationPage()
    {
        session.RequireOwner();
        var current = store.Configuration(Id);
        var identity = current.Identity;
        void Export()
        {
            var file = new SaveFileDialog { FileName = "store-request.json", Filter = "JSON|*.json" };
            if (file.ShowDialog(Front) != true) return;
            File.WriteAllText(file.FileName, JsonSerializer.Serialize(new { identity, revision = current.Revision }, OfflineConfiguration.Json));
        }
        void Import()
        {
            var file = new OpenFileDialog { Filter = "Signed configuration|*.json" };
            if (file.ShowDialog(Front) != true) return;
            if (new FileInfo(file.FileName).Length > 32768) throw new StoreError("File exceeds 32 KiB.");
            var document = File.ReadAllText(file.FileName);
            var plan = OfflineConfiguration.Verify(document);
            if (plan.Identity != identity || plan.Revision <= current.Revision)
                throw new StoreError("Check the store identity and revision.");
            var removed = current.Authorized.Except(plan.Features);
            var message = $"{plan.Package} · {plan.Revision}\n" + T("Disabled") + "  " + string.Join(", ",removed);
            if (!Confirm(message)) return;
            store.ImportConfiguration(Id,document);
            Navigate("Configuration");
        }

        var left = Stack(Text(T("Configuration"),22,Ink,true),
            Text($"{current.Package} · {T("Revision")} {current.Revision}",18,Green,true),
            Text(T("Customer")+"  "+identity.Customer),Text(T("Store")+"  "+identity.Store),
            Text(T("Installation")+"  "+identity.InstallationId),
            Row(Btn("Export request",Export),Btn("Import signed file",Import,true)),
            Text(T("Authorized features"),16,Ink,true),Text(string.Join(", ",current.Authorized)),
            Text(T("Business rules"),16,Ink,true));
        foreach (var pair in JsonSerializer.SerializeToElement(current.Rules).EnumerateObject())
            left.Children.Add(Text(pair.Name+"  "+(pair.Value.ValueKind == JsonValueKind.Null ? "—" : pair.Value.ToString())));
        left.Children.Add(Text(T("Revision history"),16,Ink,true));
        foreach (var h in current.History)
            left.Children.Add(Text($"#{h.Revision} · {h.Package} · {Stamp(h.Applied)} · {h.Employee}" +
                (h.RollbackOf is long old ? $" · ↩ {old}" : "")));

        void Edit(EmployeeRole? role)
        {
            var name = Input(role?.Name ?? "");
            name.IsReadOnly = role != null;
            var options = current.Permissions.ToDictionary(key=>key,key=>Tick(key,role?.Permissions.Contains(key)==true));
            var fields = Stack(Field("Name",name));
            foreach (var option in options.Values) fields.Children.Add(option);
            if(Form("Role permissions",fields,()=>store.SaveRole(Id,new(name.Text,
                options.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray()))))
                Navigate("Configuration");
        }
        var right = Stack(Text(T("Employee roles"),22,Ink,true),Btn("New role",()=>Edit(null),true));
        foreach(var role in current.Roles)
            right.Children.Add(Btn(role.Name,()=>Edit(role)));
        right.Children.Add(Text(T("Role assignments"),16,Ink,true));
        foreach (var employee in store.Team(Id).Where(m=>!m.Owner))
        {
            var selected = current.Assignments.FirstOrDefault(a=>a.Employee==employee.Id)?.Role;
            var list = current.Roles.Select(r=>r.Name).ToList();
            var menu = Choice(list.Prepend(T("Original role")+" · "+T(Role(employee))),list.IndexOf(selected ?? "")+1,190);
            right.Children.Add(Field(employee.Name,Row(menu,Btn("Apply",()=>
            {
                store.AssignRole(Id,new(employee.Id,menu.SelectedIndex>0?list[menu.SelectedIndex-1]:null));
                Navigate("Configuration");
            }))));
        }
        return Split(Box(Scroll(left)),Box(Scroll(right)),1.3);
    }
}
