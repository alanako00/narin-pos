using Microsoft.Win32;

namespace Market.Windows;

internal sealed partial class Register
{
    UIElement DashboardPage()
    {
        var snapshot=store.Dashboard(Id);
        var today=snapshot.Today;
        Border Metric(string name,string value,bool highlight=false)=>Box(Stack(
            Text(T(name),13,Muted,true),Text(value,21,highlight?Green:Ink,true)),highlight?Pale:null);
        var week=Table("Day","Sales","Net sales","Refunds","Expenses","After expenses");
        week.ItemsSource=snapshot.Week.AsEnumerable().Reverse().Select(x=>
            Line(x,x.Day,x.Sales,Cash(x.Net),Cash(x.Refunds),Cash(x.Expenses),Cash(x.AfterExpenses))).ToList();
        week.Height=346;
        var amounts=Row();
        if(business.Customers)amounts.Children.Add(Metric("Customer balances",Cash(snapshot.Receivables)));
        if(business.Purchasing)amounts.Children.Add(Metric("Supplier balances",Cash(snapshot.Payables)));
        return Scroll(Stack(Row(Text(T("Today")+" · "+today.Day,18,Ink,true),Btn("Refresh",()=>Navigate(page)),
            Btn("Custom reports",()=>Navigate("Custom reports")),Btn("Invoices",()=>Navigate("Invoices"))),
            Split(Split(Metric("Net sales",Cash(today.Net),true),Metric("After expenses",Cash(today.AfterExpenses),true)),
                Split(Metric("Sales",today.Sales.ToString(Inv)),Metric("Refunds",Cash(today.Refunds)))),
            Split(Split(Metric("Cash",Cash(today.Cash)),Metric("Card",Cash(today.Card))),
                Split(Metric("Low stock",snapshot.LowStock.ToString(Inv)),Metric("Sold out",snapshot.SoldOut.ToString(Inv)))),
            amounts, Box(Stack(Text(T("Last 7 days"),18,Ink,true),week))));
    }

    UIElement CustomReports()
    {
        var start=new DatePicker{SelectedDate=DateTime.Today.AddDays(1-DateTime.Today.Day),Margin=new Thickness(4),MinWidth=135};
        var end=new DatePicker{SelectedDate=DateTime.Today,Margin=new Thickness(4),MinWidth=135};
        var fields=Shop.ReportColumns.ToDictionary(k=>k,k=>Tick(k,k is "Sales" or "Net sales" or "Refunds" or "Expenses" or "After expenses"));
        var results=new ContentControl();
        void Run()
        {
            var from=start.SelectedDate?.ToString("yyyy-MM-dd",Inv)??"";
            var to=end.SelectedDate?.ToString("yyyy-MM-dd",Inv)??"";
            var data=store.CustomReport(Id,new(from,to,fields.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray()));
            var grid=Table(["Day",..data.Columns]);
            Entry Record(string day,long[] values)=>new(data,[day,..values.Select(n=>n.ToString("N0",Inv))]);
            grid.ItemsSource=data.Rows.Select(x=>Record(x.Day,x.Values)).Prepend(Record(T("Total"),data.Totals)).ToList();
            void Save()
            {
                if(!Can("customReports"))throw new UnauthorizedAccessException();
                var dialog=new SaveFileDialog{FileName=$"Narin-{from}-{to}.xlsx",Filter="Excel|*.xlsx",DefaultExt=".xlsx",OverwritePrompt=true};
                if(dialog.ShowDialog(this)!=true)return;
                if(!Path.GetExtension(dialog.FileName).Equals(".xlsx",StringComparison.OrdinalIgnoreCase))throw new StoreError("Invalid file extension.");
                var tmp=dialog.FileName+"."+Guid.NewGuid().ToString("N")+".tmp";
                try { File.WriteAllBytes(tmp,Workbook.Export(data));File.Move(tmp,dialog.FileName,true); }
                finally { File.Delete(tmp); }
            }
            results.Content=Area(grid,Row(Text(from+"  —  "+to+"   ·   "+T("IQD"),15,Green,true),Btn("Export Excel",Save)));
        }
        Run();
        return Box(Area(results,Stack(Row(Field("Start date",start),Field("End date",end),Btn("Run report",Run,true)),
            Row(fields.Values.ToArray()))));
    }
}
