using System.Globalization;
using System.Text.Json;
using Market.Core;

namespace Market.Desktop;

// The desktop register has one in-memory operator. No credentials, session cookies
// or store paths are supplied by a web server. All mutations call the same IStore.
public sealed class DesktopSession(IStore store, TimeProvider? time = null)
{
    readonly TimeProvider clock = time ?? TimeProvider.System;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    readonly Queue<DateTimeOffset> attempts = new();
    Staff? current;
    DateTimeOffset expires;

    Staff? Current()
    {
        if (current == null) return null;
        if (clock.GetUtcNow() < expires)
        {
            try
            {
                var staff = store.Me(current.Id);
                if (staff.Epoch == current.Epoch) return staff;
            }
            catch (UnauthorizedAccessException) { }
        }
        current = null;
        return null;
    }

    public Staff RequireUser() => Current() ?? throw new SessionExpiredException();
    public void RequireAction(string action)
    {
        if (!store.AccessFor(RequireUser().Id).Can(action)) throw new UnauthorizedAccessException();
    }

    public Staff RequireOwner()
    {
        var user = RequireUser();
        if (!user.Owner) throw new UnauthorizedAccessException();
        return user;
    }

    void LimitLogins()
    {
        var now = clock.GetUtcNow();
        while (attempts.TryPeek(out var at) && at <= now.AddMinutes(-1)) attempts.Dequeue();
        if (attempts.Count >= 12) throw new StoreError("Too many attempts. Try again in a minute.");
        attempts.Enqueue(now);
    }

    public object Handle(string path, JsonElement data = default)
    {
        var parts = path.Split('?', 2);
        var route = parts[0].Split('/');
        var query = new Dictionary<string, string>();
        if (parts.Length == 2)
        {
            foreach (var pair in parts[1].Split('&'))
            {
                var keyValue = pair.Split('=', 2);
                if (keyValue.Length == 2) query[keyValue[0]] = Uri.UnescapeDataString(keyValue[1]);
            }
        }
        long? Number(string name) => long.TryParse(query.GetValueOrDefault(name),out var n) ? n : null;
        int Offset() => (int)Math.Clamp(Number("offset") ?? 0, 0, int.MaxValue);
        var read = data.ValueKind == JsonValueKind.Undefined;
        T Input<T>() => data.Deserialize<T>(Json) ?? throw new StoreError("Invalid input.");

        if (path == "state" && read)
        {
            var actor = Current();
            return new { store = store.StoreName(), business = store.GetBusinessSettings(), user = actor,
                access = actor == null ? null : store.AccessFor(actor.Id),
                today = clock.GetLocalNow().ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) };
        }
        if (path is "login" or "setup" or "recover" or "recovery-code" || route[0]=="password") LimitLogins();
        if (path == "recover") return store.Recover(Input<Reset>());
        if (path is "login" or "setup")
        {
            current = path == "setup" ? store.Initialize(Input<Setup>()) : store.SignIn(Input<Login>());
            expires = clock.GetUtcNow().AddHours(8);
            return current;
        }
        if (path == "logout")
        {
            var active = Current();
            current = null;
            if (active != null) store.SignOut(active.Id);
            return true;
        }
        var user = RequireUser().Id;
        if (path == "held")
        {
            if (read) return store.HeldSales(user);
            var hold = Input<HoldRequest>();
            return new { id = store.HoldSale(user, null, hold.Label, hold.Items) };
        }
        if (path == "supplier-balances" && read) return store.SupplierBalances(user);
        if (path == "supplier-payment" && !read)
        {
            var payment = Input<SupplierPayment>();
            if (payment.Amount <= 0) throw new StoreError("Invalid supplier amount.");
            store.SupplierAdjustment(user, payment.Supplier, -payment.Amount, payment.Reason);
            return true;
        }
        if(path=="warranties"&&!read){store.SaveWarranty(user,Input<WarrantyInput>());return true;}
        if(path=="debt-reminders"&&!read){store.SetReminder(user,Input<ReminderInput>());return true;}
        if(route is ["variants",var variantId,"unlink"]&&!read){store.UnlinkVariant(user,variantId);return true;}
        if(path=="serials"&&!read){store.ChangeSerials(user,Input<SerialChange>());return true;}
        if(path=="receipt-settings"&&!read){store.SetReceiptSettings(user,Input<ReceiptSettings>());return true;}
        if (path == "configuration" && read) return store.Configuration(user);
        if (path == "configuration/import" && !read) { store.ImportConfiguration(user,Input<ConfigurationImport>().Document); return true; }
        if (path == "roles" && !read) { store.SaveRole(user,Input<EmployeeRole>()); return true; }
        if (path == "roles/assign" && !read) { store.AssignRole(user,Input<RoleAssignment>()); return true; }
        if(path=="business-settings"&&!read){store.SetBusinessSettings(user,Input<BusinessSettings>());return true;}
        if(path=="customer-repayment"&&!read){var p=Input<RepaymentRequest>();store.RepayCustomer(user,p.Customer,p.Reference,p.Cash,p.Card);return true;}
        if(path=="promotions"&&!read){store.SavePromotion(user,Input<Promotion>());return true;}
        if(route is ["promotions",var promotion]&&!read){store.RemovePromotion(user,promotion);return true;}
        return route switch
        {
            ["variants"] when !read => new {id=store.SaveVariant(user,Input<VariantInput>())},
            ["warranties"] when read => store.Warranties(user),
            ["debt-reminders"] when read => store.DebtReminders(user),
            ["dashboard"] when read => store.Dashboard(user),
            ["report-columns"] when read && store.AccessFor(user).Can("customReports") => Shop.ReportColumns,
            ["custom-report"] => store.CustomReport(user,Input<ReportRequest>()),
            ["invoices"] when read => store.Invoices(user,Number("number")),
            ["invoices",var receipt] when read => new {invoice=store.GetInvoice(user,receipt)},
            ["invoices"] => store.IssueInvoice(user,Input<InvoiceRequest>()),
            ["serials",var product] when read => store.Serials(user,product),
            ["products"] when read => store.Catalog(user),
            ["products"] => new { id = store.SaveProduct(user,Input<Product>()) },
            ["products","batch"] =>new {count=store.SaveProducts(user,Input<Product[]>())},
            ["products","prices"] =>store.PreviewPrices(user,Input<PriceBatch>()),
            ["products","stocktake"] =>new {count=store.CompleteStocktake(user,Input<StockCount[]>())},
            ["stocktakes"] when read=>store.Stocktakes(user),
            ["stocktakes",var id] when read=>store.StocktakeDetails(user,id),
            ["products","import-preview"] =>store.PreviewImport(user,Input<ImportRequest>()),
            ["products","template"] when read && store.AccessFor(user).Can("catalogImport") =>CatalogExcel.Template(),
            ["receipt-settings"] when read =>store.GetReceiptSettings(user),
            ["customers"] when read=>store.Customers(user),
            ["customers"]=>new {id=store.SaveCustomer(user,Input<Customer>())},
            ["customers",var customer] when read=>store.CustomerLedger(user,customer),
            ["promotions"] when read=>store.Promotions(user),
            ["refund-quote"] when !read =>store.PreviewRefund(user, Input<RefundRequest>()),
            ["quote"]=>Quote(Input<QuoteRequest>()),
            ["suppliers"] when read => store.Suppliers(user),
            ["suppliers"] => new { id = store.SaveSupplier(user,Input<Supplier>()) },
            ["team"] when read => store.Team(user),
            ["team"] => store.AddStaff(user,Input<StaffInput>()),
            ["team",var employee,var flag] when bool.TryParse(flag,out var active) =>
                new { changed = store.SetActive(user,employee,active) },
            ["receipts"] => store.History(user,Number("number")),
            ["receipts",var id] => store.Details(user,id),
            ["pay"] => store.Pay(user,Input<Payment>()),
            ["overview",var period] => store.Overview(user,period),
            ["reports",var period] => store.Report(user,period),
            ["backup"] => new { path = store.Backup(user,Input<Destination>().Folder) },
            ["recovery-code"] => new { code = store.RecoveryCode(user,Input<Credentials>().Current) },
            ["password",var target] => store.ChangePassword(user,target,Input<Credentials>()),
            ["audit"] => store.Log(user,Number("before") ?? long.MaxValue),
            ["rename"] => new { changed=store.RenameGroup(user,Input<Rename>()) },
            ["movements"] => store.Movements(user,query.GetValueOrDefault("product"),Offset()),
            ["orders"] when read => store.Orders(user,Offset()),
            ["orders"] => new { number=store.OrderStock(user,Input<Order>()) },
            ["orders",var order,var flag] when bool.TryParse(flag,out var receive) => store.FinishOrder(user,order,receive,read?null:Input<Receiving>()),
            ["shifts"] => store.Shifts(user),
            ["shifts","open"] => new { id=store.StartShift(user,Input<Count>().Amount) },
            ["shifts","close"] => store.CloseShift(user,Input<CloseCount>()),
            ["expenses"] => store.Spend(user,Input<Expense>()),
            _ => throw new StoreError("Unknown desktop action.")
        };
        SaleQuote Quote(QuoteRequest q)=>store.Quote(user,q.Items,q.Discount,q.Percent,q.Offers);
    }

    public byte[] CustomExcel(ReportRequest request)=>Workbook.Export(store.CustomReport(RequireUser().Id,request));
    public byte[] Excel(string period) => Workbook.Export(store.Overview(RequireUser().Id,period),period);
}

public sealed class SessionExpiredException : Exception { }
