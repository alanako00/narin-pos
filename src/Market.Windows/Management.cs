using Microsoft.Win32;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement Shifts()
    {
        var grid=Table("Employee","Day","Opening","Cash sales","Cash refunds","Cash repayments","Card repayments","Expenses","Card","Expected","Counted","Difference","Status");
        var rows=store.Shifts(Id);
        grid.ItemsSource=rows.Select(x=>Line(x,x.Name,x.Day,x.Opening,x.Sales,x.Refunds,x.CashRepayments,x.CardRepayments,x.Expenses,x.Card,x.Expected,x.Counted,x.Difference,
            T(x.Closed==null?"Open":"Closed"))).ToList();
        void Open()
        {
            var input=Input("0");
            if(Form("Open shift",Field("Starting cash",input),()=>store.StartShift(Id,Money(input)),"Open shift",focus:input))Navigate(page);
        }
        void CloseShift()
        {
            var x=Selected<Shift>(grid);
            if(x.Closed!=null)throw new StoreError("Closed");
            var count=Input();
            var difference=Text("");
            count.TextChanged+=(_,_)=>difference.Text=long.TryParse(count.Text,out var n)?T("Difference")+"  "+Cash(n-x.Expected):"";
            if(Form("Close shift",Stack(Text(x.Name+"  ·  "+T("Expected")+"  "+Cash(x.Expected),18,Green,true),
                Field("Counted",count),difference),()=>store.CloseShift(Id,new(x.Id,Money(count))),"Close shift",focus:count))Navigate(page);
        }
        var buttons=Row(Btn("Open shift",Open,true),Btn("Close shift",CloseShift));
        if(!Can("reports")&&Can("expenses"))buttons.Children.Add(Btn("Add expense",ExpenseForm));
        return Box(Area(grid,buttons));
    }
    void ChangePassword(Staff target)
    {
        var old=Password();var next=Password();
        bool self=target.Id==Id;
        if(!Form("Change password",Stack(Text(target.Name,17,Green,true),Field("Current password",old),
            Field("New password",next),Text(T("Password changes invalidate recovery codes and sessions."))),
            ()=>session.Handle("password/"+target.Id,Data(new Credentials(old.Password,next.Password))),focus:old))return;
        if(self)LoginPage();else Navigate(page);
        Say(T("Password updated. Sign in again."));
    }
    UIElement Team()
    {
        var owner=session.RequireOwner();
        var grid=Table("Username","Role","Status");
        grid.ItemsSource=store.Team(Id).Select(x=>Line(x,x.Name,T(Role(x)),T(x.Active?"Active":"Disabled"))).ToList();
        void Create(bool manager)
        {
            var name=Input();var pass=Password();
            if(Form(manager?"New manager":"New cashier",Stack(Field("Username",name),Field("Password",pass)),
                ()=>store.AddStaff(Id,new(name.Text,pass.Password,manager)),"Create account",focus:name))Navigate(page);
        }
        void Toggle()
        {
            var target=Selected<Staff>(grid);
            if(!Confirm(T(target.Active?"Disable":"Enable")+"  "+target.Name+"?"))return;
            store.SetActive(Id,target.Id,!target.Active);
            Navigate(page);
        }
        void Code()
        {
            var password=Password();
            string? code=null;
            if(!Form("Recovery code",Stack(Text(T("This replaces the previous code. Store the new code offline.")),
                Field("Current password",password)),()=>{
                var result=session.Handle("recovery-code",Data(new Credentials(password.Password,"")));
                code=Data(result).GetProperty("code").GetString();
            },"Generate code",focus:password))return;
            var display=Input(code!);display.IsReadOnly=true;display.FlowDirection=FlowDirection.LeftToRight;
            Form("Recovery code",Stack(Text(T("Save this single-use code now. It will not be shown again.")),display),width:620,focus:display);
            if(signedIn)Navigate(page);
        }
        return Box(Area(grid,Row(Btn("Add cashier",()=>Create(false),true),Btn("Add manager",()=>Create(true)),
            Btn(T("Enable")+" / "+T("Disable"),Toggle),Btn("Change password",()=>ChangePassword(Selected<Staff>(grid)))),
            Row(Text(T(owner.HasRecovery?"Recovery code active":"No recovery code yet")),Btn("Generate code",Code))));
    }

    UIElement Audit()
    {
        var grid=Table("#","Date and time","Employee","Action","Details");
        long before=long.MaxValue;
        void Load(long cursor)
        {
            var rows=store.Log(Id,cursor);
            if(rows.Count==0){Say(T("No records to show"));return;}
            before=rows.Last().Number;
            grid.ItemsSource=rows.Select(x=>Line(x,x.Number,Stamp(x.Occurred),x.Employee,T(x.Action),x.Detail)).ToList();
        }
        Load(before);
        return Box(Area(grid,Row(Btn("Latest",()=>Load(long.MaxValue)),Btn("Older entries",()=>Load(before)))));
    }

    UIElement Backups()
    {
        var path=Input();
        var status=Text("",15,Green,true);
        void Choose()
        {
            var dialog=new OpenFolderDialog{Title=T("Choose folder")};
            if(dialog.ShowDialog(this)==true)path.Text=dialog.FolderName;
        }
        void Backup()
        {
            status.Text="";
            var result=store.Backup(Id,string.IsNullOrWhiteSpace(path.Text)?null:path.Text.Trim());
            status.Text=T("Verified backup saved to")+"\n"+result;
        }
        return Box(Stack(Text(T("Local backups"),21,Green,true),
            Field("USB or local folder (optional)",path),Row(Btn("Choose folder",Choose),Btn("Create backup",Backup,true)),
            status,UsbBackupPanel(),Text(T("Restore a backup"),17,Ink,true),
            Text(T("Stop the register. Run the restore command from the installation guide with a new, empty folder."))));
    }
}
