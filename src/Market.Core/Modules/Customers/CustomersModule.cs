using Microsoft.Data.Sqlite;

namespace Market.Core.Modules.Customers;

internal sealed class CustomersModule(StoreDatabase store, IShiftPosting finance, IFeaturePolicy features) : ICustomers, ICustomerPosting
{
    public long CustomerBalance(SqliteConnection db,string customer)=>
        db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM customer_ledger WHERE customer=@p0",customer);

    public List<Customer> Customers(string user)
    {
        using var db=store.Open();Authorize(db,user);
        return db.Query("""
            SELECT id,name,phone,COALESCE((SELECT SUM(amount) FROM customer_ledger WHERE customer=c.id),0)
            FROM customer c ORDER BY name
            """,r=>new Customer(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3)));
    }
    public string SaveCustomer(string user,Customer customer)=>store.Write(db=>{
        Authorize(db,user,true);
        var id=customer.Id??Key();var name=Required(customer.Name);
        var phone=string.IsNullOrWhiteSpace(customer.Phone)?"":Required(customer.Phone,40);
        if(customer.Id==null)db.Run("INSERT INTO customer VALUES(@p0,@p1,@p2)",id,name,phone);
        else if(db.Run("UPDATE customer SET name=@p0,phone=@p1 WHERE id=@p2",name,phone,id)!=1)
            throw new StoreError("Customer not found.");
        store.Audit(db,user,"Customer",name);
        return id;
    });
    public List<CustomerEntry> CustomerLedger(string user,string customer)
    {
        using var db=store.Open();Authorize(db,user);
        return db.Query("""
            SELECT l.occurred,l.amount,l.reason,e.name,l.cash,l.card FROM customer_ledger l
            JOIN employee e ON e.id=l.employee WHERE customer=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """,r=>new CustomerEntry(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5)),customer);
    }
    public void RequireCustomer(SqliteConnection db,string customer)
    {
        if(db.Value<long>("SELECT count(*) FROM customer WHERE id=@p0",customer)!=1)throw new StoreError("Customer not found.");
    }
    public void RecordCredit(SqliteConnection db,string user,string customer,long amount,string reason,string receipt)
    {
        if(amount==0)return;
        var balance=CustomerBalance(db,customer);
        if(amount>0&&balance>long.MaxValue-amount)throw new StoreError("Customer balance exceeds the limit.");
        if(amount<0&&balance< -amount)throw new StoreError("Customer balance changed.");
        db.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,receipt) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
            Key(),customer,user,store.Now.ToString("O"),Day(store.Now),amount,reason,receipt);
    }
    public void RepayCustomer(string user,string customer,Guid reference,long cash,long card)=>store.Write(db=>{
        Authorize(db,user);
        RequireCustomer(db,customer);
        if(reference==Guid.Empty||cash<0||card<0||card>StoreLimits.Tender||cash>StoreLimits.Tender-card||cash+card<=0)
            throw new StoreError("Check cash and card amounts.");
        string id=reference.ToString("N");
        var existing=db.Query("SELECT customer,employee,cash,card FROM customer_ledger WHERE id=@p0",
            r=>(Customer:r.GetString(0),Employee:r.GetString(1),Cash:r.GetInt64(2),Card:r.GetInt64(3)),id).SingleOrDefault();
        if(existing.Customer!=null)
        {
            if(existing.Customer!=customer||existing.Employee!=user||existing.Cash!=cash||existing.Card!=card)
                throw new StoreError("This payment reference has already been used.");
            return true;
        }
        if(cash+card>CustomerBalance(db,customer))throw new StoreError("Repayment exceeds customer balance.");
        var now=store.Now;var shift=finance.EnsureShift(db,user,now);
        db.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,shift_id,cash,card) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'Repayment',@p6,@p7,@p8)",
            id,customer,user,now.ToString("O"),Day(now),-(cash+card),shift,cash,card);
        store.Audit(db,user,"Customer repayment",id);
        return true;
    });

    public List<DebtReminder> DebtReminders(string user)
    {
        using var db=store.Open();
        features.Require(db,user,Feature.Reminders);
        return OpenDebts(db,Day(store.Now));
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

    public void SetReminder(string user,ReminderInput input)=>store.Write(db=>{
        features.Require(db,user,Feature.Reminders);
        var row=OpenDebts(db,Day(store.Now)).SingleOrDefault(x=>x.Receipt==input.Receipt)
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
        store.Audit(db,user,"Debt reminders",$"#{row.Number} · {due??"Default"}");
        return true;
    });
}
