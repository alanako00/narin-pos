namespace Market.Core.Infrastructure;

internal static class CustomersData
{
    internal static long Balance(StoreSession db, string customer) =>
        db.Connection.Value<long>("SELECT COALESCE(SUM(amount),0) FROM customer_ledger WHERE customer=@p0", customer);

    internal static List<Customer> Customers(StoreSession db) =>
        db.Connection.Query("""
            SELECT id,name,phone,COALESCE((SELECT SUM(amount) FROM customer_ledger WHERE customer=c.id),0)
            FROM customer c ORDER BY name
            """, r => new Customer(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3)));

    internal static int InsertCustomer(StoreSession db, string id, string name, string phone) =>
        db.Connection.Run("INSERT INTO customer VALUES(@p0,@p1,@p2)", id, name, phone);

    internal static int UpdateCustomer(StoreSession db, string name, string phone, string id) =>
        db.Connection.Run("UPDATE customer SET name=@p0,phone=@p1 WHERE id=@p2", name, phone, id);

    internal static List<CustomerEntry> Ledger(StoreSession db, string customer) =>
        db.Connection.Query("""
            SELECT l.occurred,l.amount,l.reason,e.name,l.cash,l.card FROM customer_ledger l
            JOIN employee e ON e.id=l.employee WHERE customer=@p0 ORDER BY l.occurred DESC,l.rowid DESC
            """, r => new CustomerEntry(r.GetString(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetInt64(5)), customer);

    internal static long CustomerCount(StoreSession db, string customer) =>
        db.Connection.Value<long>("SELECT count(*) FROM customer WHERE id=@p0", customer);

    internal static int AddCredit(StoreSession db, string customer, string user, long amount, string reason, string receipt, DateTimeOffset timestamp) =>
        db.Connection.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,receipt) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,@p6,@p7)",
            Key(), customer, user, timestamp.ToString("O"), Day(timestamp), amount, reason, receipt);

    internal static List<(string Customer, string Employee, long Cash, long Card)> Repayment(StoreSession db, string id) =>
        db.Connection.Query("SELECT customer,employee,cash,card FROM customer_ledger WHERE id=@p0",
            r => (Customer: r.GetString(0), Employee: r.GetString(1), Cash: r.GetInt64(2), Card: r.GetInt64(3)), id);

    internal static int AddRepayment(StoreSession db, string id, string customer, string user, DateTimeOffset now, long cash, long card, string? shift) =>
        db.Connection.Run("INSERT INTO customer_ledger(id,customer,employee,occurred,day,amount,reason,shift_id,cash,card) VALUES(@p0,@p1,@p2,@p3,@p4,@p5,'Repayment',@p6,@p7,@p8)",
            id, customer, user, now.ToString("O"), Day(now), -(cash + card), shift, cash, card);

    internal static List<(string Id, long Number, string Day, string Customer, string Name, string Phone, long Balance, long Credit, string Due, string Source)> OpenBalances(StoreSession db) =>
        db.Connection.Query("""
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
            """, r => (Id: r.GetString(0), Number: r.GetInt64(1), Day: r.GetString(2), Customer: r.GetString(3),
                Name: r.GetString(4), Phone: r.GetString(5), Balance: r.GetInt64(6), Credit: r.GetInt64(7),
                Due: r.GetString(8), Source: r.GetString(9)));

    internal static int DeleteReminder(StoreSession db, DebtReminder row) =>
        db.Connection.Run("DELETE FROM debt_reminder WHERE receipt=@p0", row.Receipt);

    internal static int SetReminder(StoreSession db, DebtReminder row, string? due) =>
        db.Connection.Run("""
                INSERT INTO debt_reminder VALUES(@p0,@p1)
                ON CONFLICT(receipt) DO UPDATE SET due=excluded.due
                """, row.Receipt, due);
}
