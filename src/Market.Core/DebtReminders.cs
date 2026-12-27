using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop
{
    public List<DebtReminder> DebtReminders(string user)
    {
        using var db=Open();
        RequireFeature(db,user,Feature.Reminders);
        return OpenDebts(db,Day(Now));
    }

    // Payments are account-wide. Allocate them oldest sale first for display only.
    // Refunds reduce their original sale before the remaining balance is allocated.
    static List<DebtReminder> OpenDebts(SqliteConnection db,string today)
    {
        var rows=db.Query("""
            WITH balances AS (
              SELECT customer,SUM(amount) balance FROM customer_ledger GROUP BY customer HAVING SUM(amount)>0
            )
            SELECT r.id,r.number,r.day,c.id,c.name,c.phone,b.balance,
              r.credit-COALESCE((SELECT SUM(f.credit) FROM receipt f WHERE f.original=r.id),0),
              COALESCE(d.due,i.due,date(r.day,'+30 days')),
              CASE WHEN d.due IS NOT NULL THEN 'Custom' WHEN i.due IS NOT NULL THEN 'Invoice' ELSE '30 days' END
            FROM balances b JOIN customer c ON c.id=b.customer JOIN receipt r ON r.customer=c.id
            LEFT JOIN debt_reminder d ON d.receipt=r.id LEFT JOIN invoice i ON i.receipt=r.id
            WHERE r.original IS NULL AND r.credit>0 ORDER BY c.id,r.number DESC
            """,r=>(Id:r.GetString(0),Number:r.GetInt64(1),Day:r.GetString(2),Customer:r.GetString(3),
                Name:r.GetString(4),Phone:r.GetString(5),Balance:r.GetInt64(6),Credit:r.GetInt64(7),
                Due:r.GetString(8),Source:r.GetString(9)));
        var result=new List<DebtReminder>();
        string? customer=null;
        long remaining=0;
        foreach(var row in rows)
        {
            if(customer!=row.Customer){customer=row.Customer;remaining=row.Balance;}
            var open=Math.Min(remaining,row.Credit);
            if(open<=0)continue;
            remaining-=open;
            var status=string.CompareOrdinal(row.Due,today) switch { <0=>"Overdue",0=>"Due today",_=>"Upcoming" };
            result.Add(new(row.Id,row.Number,row.Day,row.Customer,row.Name,row.Phone,open,row.Due,status,row.Source));
        }
        return result.OrderBy(x=>x.Due,StringComparer.Ordinal).ThenBy(x=>x.Number).ToList();
    }

    public void SetReminder(string user,ReminderInput input)=>Write(db=>{
        RequireFeature(db,user,Feature.Reminders);
        var row=OpenDebts(db,Day(Now)).SingleOrDefault(x=>x.Receipt==input.Receipt)
            ??throw new StoreError("Choose an outstanding credit sale.");
        var due=Expiry(input.Due);
        if(due==null)db.Run("DELETE FROM debt_reminder WHERE receipt=@p0",row.Receipt);
        else
        {
            if(string.CompareOrdinal(due,row.Day)<0)throw new StoreError("Reminder date cannot precede the sale.");
            db.Run("""
                INSERT INTO debt_reminder VALUES(@p0,@p1)
                ON CONFLICT(receipt) DO UPDATE SET due=excluded.due
                """,row.Receipt,due);
        }
        Audit(db,user,"Debt reminders",$"#{row.Number} · {due??"Default"}");
        return true;
    });
}
