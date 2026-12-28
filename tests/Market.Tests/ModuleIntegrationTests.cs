using System.Text.Json;
using Market.Core;
using Market.Desktop;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Market.Tests;

public sealed class ModuleIntegrationTests : IDisposable
{
    sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    readonly string root = Directory.CreateTempSubdirectory("narin-modules-").FullName;
    readonly IStore shop;
    readonly string owner, product;
    Product Current => shop.Catalog(owner).Single(p => p.Id == product);

    public ModuleIntegrationTests()
    {
        shop = new Shop(root, new Clock());
        owner = shop.Initialize(new("Test", "Owner", "test-only-pass", false)).Id;
        product = shop.SaveProduct(owner, new(null, "001", "Radio", "Tech", 400, 1000, 2, 0, null));
    }

    public void Dispose() => Directory.Delete(root, true);

    void Execute(string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, "market.db"), Mode = SqliteOpenMode.ReadWrite, Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    // Fail the last statement, once all the participating modules have written.
    void FailAudit(string action, Action operation)
    {
        Execute($"""
            CREATE TRIGGER fail_audit BEFORE INSERT ON audit WHEN NEW.action='{action}'
            BEGIN SELECT RAISE(ABORT,'simulated audit failure'); END;
            """);
        try
        {
            var error = Assert.Throws<SqliteException>(operation);
            Assert.Contains("simulated audit failure", error.Message);
        }
        finally { Execute("DROP TRIGGER fail_audit"); }
    }

    [Fact]
    public void AbortedSaleRestoresHeldBasketSerialsDebtAndShiftThenRetriesOnce()
    {
        shop.SetBusinessSettings(owner, shop.GetBusinessSettings() with { SerialTracking = true, WarrantyTracking = true });
        shop.ChangeSerials(owner, new(product, Current.Revision, "enable", ["A", "B"]));
        shop.SaveWarranty(owner, new(product, 12));
        var buyer = shop.SaveCustomer(owner, new(null, "Buyer", ""));
        Item[] items = [new(product, 1, 1000, ["A"])];
        var held = shop.HoldSale(owner, null, "Customer", items);
        var payment = new Payment(Guid.NewGuid(), items, 300, Held: held, Customer: buyer, Credit: 700);
        var before = Current;
        var movements = shop.Movements(owner);
        FailAudit("Sale", () => shop.Pay(owner, payment));
        Assert.Equal(before, Current);
        Assert.Equal(movements, shop.Movements(owner));
        Assert.All(shop.Serials(owner, product), unit => Assert.Null(unit.Sale));
        Assert.Empty(shop.History(owner));
        Assert.Empty(shop.Warranties(owner));
        Assert.Empty(shop.Shifts(owner));
        Assert.Empty(shop.CustomerLedger(owner, buyer));
        Assert.Equal(held, Assert.Single(shop.HeldSales(owner)).Id);

        var sale = shop.Pay(owner, payment);
        Assert.Equal(sale.Id, shop.Pay(owner, payment).Id);
        Assert.Empty(shop.HeldSales(owner));
        Assert.Single(shop.Warranties(owner));
        Assert.Equal(300, Assert.Single(shop.Shifts(owner)).Expected);
        Assert.Equal(1, Current.Stock);
        Assert.Equal(700, Assert.Single(shop.CustomerLedger(owner, buyer)).Amount);
        var restored = Shop.Restore(shop.Backup(owner), Path.Combine(root, "copy"));
        Assert.Equal(Current, Assert.Single(restored.Catalog(owner)));
        Assert.Equal(sale.Number, restored.Serials(owner, product).Single(x => x.Code == "A").Sale);
        Assert.Equal(700, Assert.Single(restored.Customers(owner)).Balance);
        Assert.Equal(sale.Id, restored.Pay(owner, payment).Id);
    }

    [Fact]
    public void CheckoutReadsOnlyRequestedTrackingFlagsAndChecksSession()
    {
        var cashier = shop.AddStaff(owner, new("Cashier", "test-only-pass")).Id;
        var other = shop.SaveProduct(owner, new(null, "002", "Cable", "Tech", 100, 300, 4, 0, null));
        shop.SetBusinessSettings(owner, shop.GetBusinessSettings() with { SerialTracking = true });
        shop.ChangeSerials(owner, new(product, Current.Revision, "enable", ["A", "B"]));
        Assert.Empty(shop.SerializedProducts(cashier, [other]));
        Assert.Equal(product, Assert.Single(shop.SerializedProducts(cashier, [other, product, product])));
        Assert.Throws<UnauthorizedAccessException>(() => shop.Serials(cashier, product));
        shop.SetActive(owner, cashier, false);
        Assert.Throws<UnauthorizedAccessException>(() => shop.SerializedProducts(cashier, [product]));
    }

    [Fact]
    public void FailedReceivingLeavesPendingOrderCostAndSupplierBalanceUnchanged()
    {
        var supplier = shop.SaveSupplier(owner, new(null, "Parts", ""));
        shop.OrderStock(owner, new(Guid.NewGuid(), supplier, [new(product, 3, 600)]));
        var id = Assert.Single(shop.Orders(owner)).Id;
        var before = Current;
        var movements = shop.Movements(owner);
        FailAudit("Purchase Received", () => shop.FinishOrder(owner, id, true));
        Assert.Equal("Pending", Assert.Single(shop.Orders(owner)).State);
        Assert.Equal(before, Current);
        Assert.Equal(movements, shop.Movements(owner));
        Assert.Empty(shop.SupplierLedger(owner, supplier));

        Assert.True(shop.FinishOrder(owner, id, true));
        Assert.Throws<StoreError>(() => shop.FinishOrder(owner, id, true));
        Assert.Equal(5, Current.Stock);
        Assert.Equal(520, Current.Cost);
        Assert.Equal(1800, Assert.Single(shop.SupplierBalances(owner)).Balance);
        Assert.Equal(1800, Assert.Single(shop.SupplierLedger(owner, supplier)).Amount);
    }

    [Fact]
    public void RefundPreviewAndPostingRespectPermissionsRepaymentsAndSplitTender()
    {
        var cashier = shop.AddStaff(owner, new("Staff", "test-only-pass")).Id;
        var buyer = shop.SaveCustomer(owner, new(null, "Buyer", ""));
        Item[] items = [new(product, 2, 1000)];
        var quote = shop.Quote(owner, items, 0, 10, false);
        Assert.Equal(1800, quote.Total);
        var sale = shop.Pay(owner, new(Guid.NewGuid(), items, 300, Card: 500,
            Customer: buyer, Credit: 1000, Percent: 10, ExpectedTotal: quote.Total));
        var request = new RefundRequest(sale.Id, items);
        Assert.Throws<UnauthorizedAccessException>(() => shop.PreviewRefund(cashier, request));
        Assert.Equal(new RefundQuote(300, 500, 1000), shop.PreviewRefund(owner, request));
        shop.RepayCustomer(owner, buyer, Guid.NewGuid(), 650, 0);
        var preview = shop.PreviewRefund(owner, request);
        Assert.Equal(new RefundQuote(950, 500, 350), preview);
        var refund = shop.Pay(owner, new(Guid.NewGuid(), items, 0, Original: sale.Id));
        Assert.Equal(preview, new RefundQuote(refund.Cash, refund.Card, refund.Credit));
        Assert.Equal(0, Assert.Single(shop.Customers(owner)).Balance);
        Assert.Equal(0, Assert.Single(shop.Shifts(owner)).Expected);
        Assert.Equal(0, Assert.Single(shop.Report(owner, "2026")).Profit);
        Assert.Equal(2, Current.Stock);
        Assert.Throws<StoreError>(() => shop.PreviewRefund(owner, request));
    }

    [Fact]
    public void DesktopBridgeQuotesWithoutPostingAndRejectsStaleDiscounts()
    {
        var session = new DesktopSession(shop, new Clock());
        static JsonElement Input(object value) => JsonSerializer.SerializeToElement(value, JsonSerializerOptions.Web);
        session.Handle("login", Input(new Login("Owner", "test-only-pass")));
        Item[] items = [new(product, 1, 1000)];
        var request = Input(new QuoteRequest(items, 0, 10, true));
        var first = Assert.IsType<SaleQuote>(session.Handle("quote", request));
        Assert.Equal(900, first.Total);
        shop.SavePromotion(owner, new(product, 20, "2026-12-26", "2026-12-27"));
        var payment = new Payment(Guid.NewGuid(), items, 900, Percent: 10, ApplyOffers: true, ExpectedTotal: first.Total);
        Assert.Throws<StoreError>(() => session.Handle("pay", Input(payment)));
        Assert.Empty(shop.History(owner));
        Assert.Equal(2, Current.Stock);
        var revised = Assert.IsType<SaleQuote>(session.Handle("quote", request));
        Assert.Equal(720, revised.Total);
        var sale = Assert.IsType<Receipt>(session.Handle("pay", Input(payment with { ExpectedTotal = revised.Total })));
        Assert.Equal(180, sale.Change);
        var refund = Input(new RefundRequest(sale.Id, items));
        Assert.Equal(new RefundQuote(720, 0, 0), session.Handle("refund-quote", refund));
        Assert.Single(shop.History(owner));
        Assert.Equal(1, Current.Stock);
        session.Handle("logout");
        Assert.Throws<SessionExpiredException>(() => session.Handle("refund-quote", refund));
    }

    [Fact]
    public void ExpiryCountIncludesTodayAndDaySevenAcrossYearEndButExcludesEmptyStock()
    {
        string[] dates = ["2026-12-25", "2026-12-26", "2027-01-02", "2027-01-03", "2026-12-01"];
        shop.SaveProducts(owner, dates.Select((date, i) => new Product(null, $"B{i}", "Milk", "Food",
            100, 200, i == 4 ? 0 : 1, 0, null, Expiry: date)).ToArray());
        Assert.Equal(new ExpirySummary(1, 2), shop.ExpiryCounts(owner));
        Assert.Throws<UnauthorizedAccessException>(() => shop.ExpiryCounts("unknown"));
    }

    [Fact]
    public void CatalogFastPathPreservesMetadataAndMasksCostsWithoutMixingStores()
    {
        var cashier = shop.AddStaff(owner, new("Staff", "test-only-pass")).Id;
        var defaults = shop.GetBusinessSettings();
        var original = Current;
        shop.SetBusinessSettings(owner, defaults with { ProductVariants = true, WarrantyTracking = true });
        shop.SaveVariant(owner, new("Radio", "Blue", product));
        shop.SaveWarranty(owner, new(product, 6));
        var configured = Current;
        Assert.Equal("Blue", configured.Choice);
        Assert.Equal(6, configured.WarrantyMonths);
        Assert.Null(Assert.Single(shop.Catalog(cashier)).Cost);
        shop.SetBusinessSettings(owner, defaults);
        // Linking a variant advances the revision. Turning the display off must not undo it.
        Assert.Equal(original.Revision + 1, configured.Revision);
        Assert.Equal(original with { Revision = configured.Revision }, Current);
        Assert.Null(Assert.Single(shop.Catalog(cashier)).Cost);
        var second = new Shop(Path.Combine(root, "other"));
        var other = second.Initialize(new("Second", "Owner", "test-only-pass", false)).Id;
        Assert.Empty(second.Catalog(other));
        Assert.Throws<UnauthorizedAccessException>(() => second.Catalog(owner));
        shop.SetBusinessSettings(owner, defaults with { ProductVariants = true, WarrantyTracking = true });
        Assert.Equal(configured, Current);
    }
}
