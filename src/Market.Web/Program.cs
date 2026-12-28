using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Market.Core;
using Microsoft.Data.Sqlite;

if (args.Length > 0 && args[0] == "--restore")
{
    if (args.Length != 3) { Console.Error.WriteLine("Usage: Market.Web --restore backup.db empty-folder"); Environment.ExitCode = 2; return; }
    try
    {
        Shop.Restore(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
        Console.WriteLine("Backup verified and restored to " + Path.GetFullPath(args[2]));
    }
    catch (Exception ex) { Console.Error.WriteLine("Restore failed. " + ex.Message); Environment.ExitCode = 1; }
    return;
}
var port = int.TryParse(Environment.GetEnvironmentVariable("NARIN_PORT"), out var custom) && custom is >= 1024 and <= 65535 ? custom : 5278;
var host = $"127.0.0.1:{port}";
var url = "http://" + host;
const string cookie = "narin.session";
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Configure(new ConfigurationBuilder().Build());
    k.Listen(System.Net.IPAddress.Loopback, port);
    k.Limits.MaxRequestBodySize = 128 * 1024;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("login", _ => RateLimitPartition.GetFixedWindowLimiter("local", _ =>
        new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
});
var folder = Environment.GetEnvironmentVariable("NARIN_DATA") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NarinPOS");
// Refuse to migrate an older store while another register owns this port.
try
{
    using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
    probe.Start();
}
catch (System.Net.Sockets.SocketException)
{
    Console.Error.WriteLine($"The register port {port} is in use. Close the other instance before upgrading.");
    Environment.ExitCode = 1;
    return;
}
folder=Path.GetFullPath(folder);
if(OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
else Directory.CreateDirectory(folder,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
FileStream lease;
try { lease=File.Open(Path.Combine(folder,"register.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
catch(IOException)
{
    Console.Error.WriteLine("Cannot lock the store. Close other registers and check folder access.");
    Environment.ExitCode=1;
    return;
}
using var registerLock=lease;
IStore shop = new Shop(folder);
var sessions = new ConcurrentDictionary<string, (string User, int Epoch, DateTime Expires)>();
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    var req = ctx.Request;
    var res = ctx.Response;
    res.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    res.Headers["Referrer-Policy"]="no-referrer";
    res.Headers["Cross-Origin-Resource-Policy"]="same-origin";
    res.Headers.CacheControl = "no-store";
    if (req.Host.Value != host || (req.Method != "GET" && (req.Headers["X-Narin"] != "1" ||
        (req.Headers.ContainsKey("Origin") && req.Headers.Origin != url))))
    {
        res.StatusCode = 403;
        return;
    }
    try
    {
        var session = req.Cookies[cookie] ?? "";
        if (sessions.TryGetValue(session, out var s) && s.Expires > DateTime.UtcNow)
        {
            try
            {
                if (shop.Me(s.User).Epoch == s.Epoch) ctx.Items["user"] = s.User;
                else sessions.TryRemove(session, out _);
            }
            catch (UnauthorizedAccessException) { sessions.TryRemove(session, out _); }
        }
        if(req.Method=="POST" && (req.Path.Value is "/api/serials" or "/api/products/import-preview" or "/api/products/batch" or "/api/products/stocktake" or "/api/products/prices" or "/api/receipt-settings" or "/api/business-settings") && ctx.Items["user"] is string manager && (shop.Me(manager).Owner || shop.AccessFor(manager).Can("products")))
        {
            var size=ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if(size!=null&&!size.IsReadOnly)size.MaxRequestBodySize=30_000_000;
        }
        await next();
    }
    catch (UnauthorizedAccessException)
    {
        res.StatusCode = ctx.Items.ContainsKey("user") ? 403 : 401;
        await res.WriteAsJsonAsync(new { error = "Please sign in with an authorized account." });
    }
    catch (StoreError ex)
    {
        res.StatusCode = 400;
        await res.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (Exception ex) when (ex is OverflowException or InvalidDataException or System.Xml.XmlException && !res.HasStarted)
    {
        res.StatusCode=400;
        await res.WriteAsJsonAsync(new { error="Check amounts and file format." });
    }
    catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
    {
        res.StatusCode = 409;
        await res.WriteAsJsonAsync(new { error = "That barcode or account or supplier name is already in use." });
    }
    catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
    {
        res.StatusCode = 409;
        await res.WriteAsJsonAsync(new { error = "Duplicate or invalid record. Refresh and check the original transaction." });
    }
    catch (Exception ex) when (ex is SqliteException or IOException && !res.HasStarted)
    {
        app.Logger.LogError(ex, "Storage operation failed");
        res.StatusCode = 503;
        await res.WriteAsJsonAsync(new { error = "Storage unavailable. Check disk space, permissions and receipts before retrying." });
    }
});
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

static string User(HttpContext ctx) => ctx.Items["user"] as string ?? throw new UnauthorizedAccessException();

void SignOut(HttpContext ctx)
{
    sessions.TryRemove(ctx.Request.Cookies[cookie] ?? "", out _);
    ctx.Response.Cookies.Delete(cookie);
}

IResult SignIn(HttpContext ctx, Staff employee)
{
    SignOut(ctx);
    foreach (var stale in sessions.Where(x => x.Value.Expires <= DateTime.UtcNow))
        sessions.TryRemove(stale.Key, out _);
    var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    sessions[token] = (employee.Id, employee.Epoch, DateTime.UtcNow.AddHours(8));
    ctx.Response.Cookies.Append(cookie, token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = "/"
    });
    return Results.Ok(employee);
}

app.MapGet("/api/state", (HttpContext ctx) =>
{
    Staff? current = null;
    if (ctx.Items["user"] is string id)
    {
        try { current = shop.Me(id); }
        catch (UnauthorizedAccessException) { SignOut(ctx); }
    }
    return new { store = shop.StoreName(),business=shop.GetBusinessSettings(), access=current == null ? null : shop.AccessFor(current.Id), user = current, today = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) };
});
app.MapPost("/api/setup", (HttpContext ctx, Setup input) => SignIn(ctx, shop.Initialize(input))).RequireRateLimiting("login");
app.MapPost("/api/login", (HttpContext ctx, Login input) => SignIn(ctx, shop.SignIn(input))).RequireRateLimiting("login");
app.MapPost("/api/logout", (HttpContext ctx) =>
{
    SignOut(ctx);
    if (ctx.Items["user"] is string id) shop.SignOut(id);
    return Results.Ok();
});
app.MapPost("/api/variants",(HttpContext ctx,VariantInput input)=>new {id=shop.SaveVariant(User(ctx),input)});
app.MapPost("/api/variants/{product}/unlink",(HttpContext ctx,string product)=>{shop.UnlinkVariant(User(ctx),product);return Results.Ok(true);});
app.MapGet("/api/warranties",(HttpContext ctx)=>shop.Warranties(User(ctx)));
app.MapPost("/api/warranties",(HttpContext ctx,WarrantyInput input)=>{shop.SaveWarranty(User(ctx),input);return Results.Ok(true);});
app.MapGet("/api/debt-reminders",(HttpContext ctx)=>shop.DebtReminders(User(ctx)));
app.MapPost("/api/debt-reminders",(HttpContext ctx,ReminderInput input)=>{shop.SetReminder(User(ctx),input);return Results.Ok(true);});
app.MapGet("/api/dashboard",(HttpContext ctx)=>shop.Dashboard(User(ctx)));
app.MapGet("/api/report-columns",(HttpContext ctx)=>shop.AccessFor(User(ctx)).Can("customReports")?Shop.ReportColumns:throw new UnauthorizedAccessException());
app.MapPost("/api/custom-report",(HttpContext ctx,ReportRequest input)=>shop.CustomReport(User(ctx),input));
app.MapPost("/api/custom-excel",(HttpContext ctx,ReportRequest input)=>Results.File(
    Workbook.Export(shop.CustomReport(User(ctx),input)),
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","Narin-report.xlsx"));
app.MapGet("/api/invoices",(HttpContext ctx,long? number)=>shop.Invoices(User(ctx),number));
app.MapGet("/api/invoices/{receipt}",(HttpContext ctx,string receipt)=>new { invoice=shop.GetInvoice(User(ctx),receipt) });
app.MapPost("/api/invoices",(HttpContext ctx,InvoiceRequest input)=>shop.IssueInvoice(User(ctx),input));
app.MapGet("/api/serials/{product}",(HttpContext ctx,string product)=>shop.Serials(User(ctx),product));
app.MapPost("/api/serials",(HttpContext ctx,SerialChange input)=>{shop.ChangeSerials(User(ctx),input);return Results.Ok(true);});
app.MapGet("/api/products", (HttpContext ctx) => shop.Catalog(User(ctx)));
app.MapPost("/api/products", (HttpContext ctx, Product p) => new { id = shop.SaveProduct(User(ctx), p) });
app.MapPost("/api/products/batch",(HttpContext ctx,Product[] products)=>new {count=shop.SaveProducts(User(ctx),products)});
app.MapPost("/api/products/prices",(HttpContext ctx,PriceBatch input)=>shop.PreviewPrices(User(ctx),input));
app.MapPost("/api/products/stocktake",(HttpContext ctx,StockCount[] counts)=>new {count=shop.CompleteStocktake(User(ctx),counts)});
app.MapGet("/api/stocktakes",(HttpContext ctx)=>shop.Stocktakes(User(ctx)));
app.MapGet("/api/stocktakes/{id}",(HttpContext ctx,string id)=>shop.StocktakeDetails(User(ctx),id));
app.MapPost("/api/products/import-preview",(HttpContext ctx,ImportRequest input)=>shop.PreviewImport(User(ctx),input));
app.MapGet("/api/products/template",(HttpContext ctx)=>{
    if(!shop.AccessFor(User(ctx)).Can("catalogImport"))throw new UnauthorizedAccessException();
    return Results.File(CatalogExcel.Template(),"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet","Narin-products.xlsx");
});
app.MapGet("/api/receipt-settings",(HttpContext ctx)=>shop.GetReceiptSettings(User(ctx)));
app.MapPost("/api/receipt-settings",(HttpContext ctx,ReceiptSettings input)=>{shop.SetReceiptSettings(User(ctx),input);return Results.Ok(true);});
app.MapGet("/api/configuration", (HttpContext ctx) => shop.Configuration(User(ctx)));
app.MapPost("/api/configuration/import", (HttpContext ctx, ConfigurationImport request) =>
{
    shop.ImportConfiguration(User(ctx), request.Document);
    return Results.Ok(true);
});
app.MapPost("/api/roles", (HttpContext ctx, EmployeeRole role) =>
{
    shop.SaveRole(User(ctx), role);
    return Results.Ok(true);
});
app.MapPost("/api/roles/assign", (HttpContext ctx, RoleAssignment assignment) =>
{
    shop.AssignRole(User(ctx), assignment);
    return Results.Ok(true);
});
app.MapPost("/api/business-settings",(HttpContext ctx,BusinessSettings input)=>{shop.SetBusinessSettings(User(ctx),input);return Results.Ok(true);});
app.MapGet("/api/customers",(HttpContext ctx)=>shop.Customers(User(ctx)));
app.MapPost("/api/customers",(HttpContext ctx,Customer input)=>new {id=shop.SaveCustomer(User(ctx),input)});
app.MapGet("/api/customers/{id}",(HttpContext ctx,string id)=>shop.CustomerLedger(User(ctx),id));
app.MapPost("/api/customer-repayment",(HttpContext ctx,RepaymentRequest input)=>{
    shop.RepayCustomer(User(ctx),input.Customer,input.Reference,input.Cash,input.Card);return Results.Ok(true);
});
app.MapGet("/api/promotions",(HttpContext ctx)=>shop.Promotions(User(ctx)));
app.MapPost("/api/promotions",(HttpContext ctx,Promotion input)=>{shop.SavePromotion(User(ctx),input);return Results.Ok(true);});
app.MapPost("/api/promotions/{product}",(HttpContext ctx,string product)=>{shop.RemovePromotion(User(ctx),product);return Results.Ok(true);});
app.MapPost("/api/refund-quote",(HttpContext ctx, RefundRequest input)=>shop.PreviewRefund(User(ctx),input));
app.MapPost("/api/quote",(HttpContext ctx,QuoteRequest input)=>shop.Quote(User(ctx),input.Items,input.Discount,input.Percent,input.Offers));
app.MapGet("/api/held", (HttpContext ctx) => shop.HeldSales(User(ctx)));
app.MapPost("/api/held", (HttpContext ctx, HoldRequest input) =>
    new { id = shop.HoldSale(User(ctx), null, input.Label, input.Items) });
app.MapGet("/api/supplier-balances", (HttpContext ctx) => shop.SupplierBalances(User(ctx)));
app.MapPost("/api/supplier-payment", (HttpContext ctx, SupplierPayment input) =>
{
    if (input.Amount <= 0) throw new StoreError("Invalid supplier amount.");
    shop.SupplierAdjustment(User(ctx), input.Supplier, -input.Amount, input.Reason);
    return Results.Ok(true);
});
app.MapGet("/api/suppliers", (HttpContext ctx) => shop.Suppliers(User(ctx)));
app.MapPost("/api/suppliers", (HttpContext ctx, Supplier s) => new { id = shop.SaveSupplier(User(ctx), s) });
app.MapGet("/api/team", (HttpContext ctx) => shop.Team(User(ctx)));
app.MapPost("/api/team", (HttpContext ctx, StaffInput input) => shop.AddStaff(User(ctx), input));
app.MapPost("/api/team/{id}/{active:bool}", (HttpContext ctx, string id, bool active) =>
{
    var changed = shop.SetActive(User(ctx), id, active);
    if (!active && changed)
        foreach (var entry in sessions.Where(x => x.Value.User == id)) sessions.TryRemove(entry.Key, out _);
    return new { changed };
});
app.MapGet("/api/receipts", (HttpContext ctx, long? number) => shop.History(User(ctx), number));
app.MapGet("/api/receipts/{id}", (HttpContext ctx, string id) => shop.Details(User(ctx), id));
app.MapPost("/api/pay", (HttpContext ctx, Payment p) => shop.Pay(User(ctx), p));
app.MapGet("/api/reports/{month}", (HttpContext ctx, string month) => shop.Report(User(ctx), month));
app.MapPost("/api/backup", (HttpContext ctx, Destination? input) => new { path = shop.Backup(User(ctx), input?.Folder) });
app.MapPost("/api/recovery-code", (HttpContext ctx, Credentials input) => new { code = shop.RecoveryCode(User(ctx), input.Current) }).RequireRateLimiting("login");
app.MapPost("/api/recover", (Reset input) => shop.Recover(input)).RequireRateLimiting("login");
app.MapPost("/api/password/{id}", (HttpContext ctx, string id, Credentials input) => shop.ChangePassword(User(ctx), id, input)).RequireRateLimiting("login");
app.MapGet("/api/audit", (HttpContext ctx, long? before) => shop.Log(User(ctx), before ?? long.MaxValue));
app.MapGet("/api/movements", (HttpContext ctx, string? product, int? offset) => shop.Movements(User(ctx), product, offset ?? 0));
app.MapPost("/api/rename", (HttpContext ctx, Rename input) => new { changed = shop.RenameGroup(User(ctx), input) });
app.MapGet("/api/orders", (HttpContext ctx, int? offset) => shop.Orders(User(ctx), offset ?? 0));
app.MapPost("/api/orders", (HttpContext ctx, Order input) => new { number = shop.OrderStock(User(ctx), input) });
app.MapPost("/api/orders/{id}/{receive:bool}", (HttpContext ctx, string id, bool receive, Receiving? input) => shop.FinishOrder(User(ctx), id, receive,input));
app.MapGet("/api/shifts", (HttpContext ctx) => shop.Shifts(User(ctx)));
app.MapPost("/api/shifts/open", (HttpContext ctx, Count input) => new { id = shop.StartShift(User(ctx), input.Amount) });
app.MapPost("/api/shifts/close", (HttpContext ctx, CloseCount input) => shop.CloseShift(User(ctx), input));
app.MapPost("/api/expenses", (HttpContext ctx, Expense input) => shop.Spend(User(ctx), input));
app.MapGet("/api/overview/{period}", (HttpContext ctx, string period) => shop.Overview(User(ctx), period));
app.MapGet("/api/excel/{period}", (HttpContext ctx, string period) => Results.File(
    Workbook.Export(shop.Overview(User(ctx), period), period),
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Narin-{period}.xlsx"));

if (args.Contains("--open"))
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { Console.WriteLine($"Open {url} in your browser."); }
    });
app.Run();
