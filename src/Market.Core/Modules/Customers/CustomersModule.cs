namespace Market.Core.Modules.Customers;

internal sealed class CustomersModule(IStoreTransactions store, IShiftPosting finance, IFeaturePolicy features) : ICustomers, ICustomerPosting
{
    public long CustomerBalance(StoreSession db, string customer) =>
        CustomersData.Balance(db, customer);

    public List<Customer> Customers(string user)
    {
        using var db = store.Open(snapshot: true); Demand(db, user, "customers", settlement: true);
        var customers = CustomersData.Customers(db);
        return db.Enabled("customers") ? customers : customers.Where(c => c.Balance>0).ToList();
    }
    public string SaveCustomer(string user, Customer customer) => store.Write(db =>
    {
        Demand(db, user, "customers.edit");
        var id = customer.Id ?? Key(); var name = Required(customer.Name);
        var phone = string.IsNullOrWhiteSpace(customer.Phone) ? "" : Required(customer.Phone, 40);
        if (customer.Id == null) CustomersData.InsertCustomer(db, id, name, phone);
        else if (CustomersData.UpdateCustomer(db, name, phone, id) != 1)
            throw new StoreError("Customer not found.");
        store.Audit(db, user, "Customer", name);
        return id;
    });
    public List<CustomerEntry> CustomerLedger(string user, string customer)
    {
        using var db = store.Open(snapshot: true); Demand(db, user, "customers", settlement: true);
        if (!db.Enabled("customers") && CustomerBalance(db, customer) <= 0)
            throw new UnauthorizedAccessException();
        return CustomersData.Ledger(db, customer);
    }
    public void RequireCustomer(StoreSession db, string customer)
    {
        if (CustomersData.CustomerCount(db, customer) != 1) throw new StoreError("Customer not found.");
    }
    public void RecordCredit(StoreSession db, string user, string customer, long amount, string reason, string receipt)
    {
        if (amount == 0) return;
        var balance = CustomerBalance(db, customer);
        if (amount > 0 && balance > long.MaxValue - amount) throw new StoreError("Customer balance exceeds the limit.");
        if (amount < 0 && balance < -amount) throw new StoreError("Customer balance changed.");
        CustomersData.AddCredit(db, customer, user, amount, reason, receipt, store.Now);
    }
    public void RepayCustomer(string user, string customer, Guid reference, long cash, long card) => store.Write(db =>
    {
        if (!Permitted(db, Authorize(db,user), "customers")) throw new UnauthorizedAccessException();
        RequireCustomer(db, customer);
        if (reference == Guid.Empty || cash < 0 || card < 0 || card > StoreLimits.Tender || cash > StoreLimits.Tender - card || cash + card <= 0)
            throw new StoreError("Check cash and card amounts.");
        string id = reference.ToString("N");
        var existing = CustomersData.Repayment(db, id).SingleOrDefault();
        if (existing.Customer != null)
        {
            if (existing.Customer != customer || existing.Employee != user || existing.Cash != cash || existing.Card != card)
                throw new StoreError("This payment reference has already been used.");
            return true;
        }
        RequireFeature(db,"customers",settlement:true,user);
        if (cash + card > CustomerBalance(db, customer)) throw new StoreError("Repayment exceeds customer balance.");
        var now = store.Now; var shift = finance.EnsureShift(db, user, now);
        CustomersData.AddRepayment(db, id, customer, user, now, cash, card, shift);
        store.Audit(db, user, "Customer repayment", id);
        return true;
    });

    public List<DebtReminder> DebtReminders(string user)
    {
        using var db = store.Open();
        features.Require(db, user, Feature.Reminders);
        return OpenDebts(db, Day(store.Now));
    }

    // Payments are account-wide. Allocate them oldest sale first for display only.
    // Refunds reduce their original sale before the remaining balance is allocated.
    static List<DebtReminder> OpenDebts(StoreSession db, string today)
    {
        var rows = CustomersData.OpenBalances(db);
        var result = new List<DebtReminder>();
        string? customer = null;
        long remaining = 0;
        foreach (var row in rows)
        {
            if (customer != row.Customer) { customer = row.Customer; remaining = row.Balance; }
            var open = Math.Min(remaining, row.Credit);
            if (open <= 0) continue;
            remaining -= open;
            var status = string.CompareOrdinal(row.Due, today) switch { < 0 => "Overdue", 0 => "Due today", _ => "Upcoming" };
            result.Add(new(row.Id, row.Number, row.Day, row.Customer, row.Name, row.Phone, open, row.Due, status, row.Source));
        }
        return result.OrderBy(x => x.Due, StringComparer.Ordinal).ThenBy(x => x.Number).ToList();
    }

    public void SetReminder(string user, ReminderInput input) => store.Write(db =>
    {
        features.Require(db, user, Feature.Reminders);
        var row = OpenDebts(db, Day(store.Now)).SingleOrDefault(x => x.Receipt == input.Receipt)
            ?? throw new StoreError("Choose an outstanding credit sale.");
        var due = Expiry(input.Due);
        if (due == null) CustomersData.DeleteReminder(db, row);
        else
        {
            if (string.CompareOrdinal(due, row.Day) < 0) throw new StoreError("Reminder date cannot precede the sale.");
            CustomersData.SetReminder(db, row, due);
        }
        store.Audit(db, user, "Debt reminders", $"#{row.Number} · {due ?? "Default"}");
        return true;
    });
}
