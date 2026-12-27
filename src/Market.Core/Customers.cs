using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop
{
    static long CustomerBalance(SqliteConnection db,string customer)=>
        db.Value<long>("SELECT COALESCE(SUM(amount),0) FROM customer_ledger WHERE customer=@p0",customer);

    public List<Customer> Customers(string user)
    {
        using var db=Open();Authorize(db,user);
        return db.Query("""
            SELECT id,name,phone,COALESCE((SELECT SUM(amount) FROM customer_ledger WHERE customer=c.id),0)
            FROM customer c ORDER BY name
            """,r=>new Customer(r.GetString(0),r.GetString(1),r.GetString(2),r.GetInt64(3)));
    }
    public string SaveCustomer(string user,Customer customer)=>Write(db=>{
        Authorize(db,user,true);
        var id=customer.Id??Key();var name=Required(customer.Name);
        var phone=string.IsNullOrWhiteSpace(customer.Phone)?"":Required(customer.Phone,40);
        if(customer.Id==null)db.Run("INSERT INTO customer VALUES(@p0,@p1,@p2)",id,name,phone);
        else if(db.Run("UPDATE customer SET name=@p0,phone=@p1 WHERE id=@p2",name,phone,id)!=1)
            throw new StoreError("Customer not found.");
        Audit(db,user,"Customer",name);
        return id;
    });
    public List<CustomerEntry> CustomerLedger(string user,string customer)
    {
        using var db=Open();Authorize(db,user);
        return db.Query("""
            SELECT l.occurred,l.amount,l.reason,e.name,l.cash,l.card FROM customer_ledger l
            JOIN employee e ON e.id=l.employee WHERE customer=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """,r=>new CustomerEntry(r.GetString(0),r.GetInt64(1),r.GetString(2),r.GetString(3),r.GetInt64(4),r.GetInt64(5)),customer);
    }
    static void RequireCustomer(SqliteConnection db,string customer)
    {
        if(db.Value<long>("SELECT count(*) FROM customer WHERE id=@p0",customer)!=1)throw new StoreError("Customer not found.");
    }
    void RecordCredit(SqliteConnection db,string user,string customer,long amount,string reason,string receipt)
    {
        if(amount==0)return;
        var balance=CustomerBalance(db,customer);
        if(amount>0&&balance>long.MaxValue-amount)throw new StoreError("Customer balance exceeds the limit.");
        if(amount<0&&balance< -amount)throw new StoreError("Customer balance changed.");
        db.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,receipt) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
            Key(),customer,user,Now.ToString("O"),Day(Now),amount,reason,receipt);
    }
    public void RepayCustomer(string user,string customer,Guid reference,long cash,long card)=>Write(db=>{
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
        var now=Now;var shift=EnsureShift(db,user,now);
        db.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,shift_id,cash,card) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'Repayment',@p6,@p7,@p8)",
            id,customer,user,now.ToString("O"),Day(now),-(cash+card),shift,cash,card);
        Audit(db,user,"Customer repayment",id);
        return true;
    });

    public List<Promotion> Promotions(string user)
    {
        using var db=Open();Authorize(db,user);
        return db.Query("SELECT product,percent,starts,ends FROM promotion",
            r=>new Promotion(r.GetString(0),r.GetInt32(1),r.GetString(2),r.GetString(3)));
    }
    public void SavePromotion(string user,Promotion promotion)=>Write(db=>{
        Authorize(db,user,true);
        if(promotion.Percent is <1 or >99||
            !DateOnly.TryParseExact(promotion.Starts,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var start)||
            !DateOnly.TryParseExact(promotion.Ends,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.None,out var end)||end<start)
            throw new StoreError("Check promotion percentage and dates.");
        db.Run("INSERT INTO promotion VALUES(@p0,@p1,@p2,@p3) ON CONFLICT(product) DO UPDATE SET percent=excluded.percent,starts=excluded.starts,ends=excluded.ends",
            promotion.Product,promotion.Percent,promotion.Starts,promotion.Ends);
        Audit(db,user,"Promotion",promotion.Product);return true;
    });
    public void RemovePromotion(string user,string product)=>Write(db=>{
        Authorize(db,user,true);db.Run("DELETE FROM promotion WHERE product=@p0",product);return true;
    });
    static SaleQuote ApplyDiscounts(SqliteConnection db,List<Entry> lines,long discount,int percent,bool offers,string day)
    {
        var gross=lines.Sum(x=>x.Net);
        if(gross>StoreLimits.SaleTotal)throw new StoreError("Sale total exceeds the limit.");
        if(percent is <0 or >99||discount is <0 or >StoreLimits.SaleTotal)throw new StoreError("Check discount percentage.");
        if(offers)for(int i=0;i<lines.Count;i++)
        {
            var line=lines[i];var rate=db.Value<long>("SELECT percent FROM promotion WHERE product=@p0 AND starts<=@p1 AND ends>=@p1",line.Id,day);
            var reduction=Math.Min(line.Net-1,MoneyMath.Prorate(line.Net,rate,100));
            lines[i]=line with {Net=line.Net-reduction};
        }
        var afterOffers=lines.Sum(x=>x.Net);
        var manual=checked(discount+MoneyMath.Prorate(afterOffers,percent,100));
        Discount(lines,manual);
        return new SaleQuote(gross,gross-afterOffers,manual,lines.Sum(x=>x.Net));
    }
    public SaleQuote Quote(string user,Item[] items,long discount,int percent,bool offers)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:true);Authorize(db,user);
        if(items==null||items.Length==0||items.Length>StoreLimits.TransactionLines||items.Any(x=>x==null||x.Quantity<1||x.Quantity>StoreLimits.Stock)||
            items.DistinctBy(x=>x.Id).Count()!=items.Length)throw new StoreError("Check product quantities and duplicates.");
        var day=Day(Now);
        return ApplyDiscounts(db,items.Select(x=>PriceLine(db,x,day)).ToList(),discount,percent,offers,day);
    }
}
