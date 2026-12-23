using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Market.Core;
using Microsoft.Data.Sqlite;

const string host = "127.0.0.1:5278";
const string url = "http://" + host;
const string cookie = "narin.session";
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(url).ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 128 * 1024);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.AddPolicy("login", _ => RateLimitPartition.GetFixedWindowLimiter("local", _ =>
        new FixedWindowRateLimiterOptions { PermitLimit = 12, Window = TimeSpan.FromMinutes(1) }));
});
var folder = Environment.GetEnvironmentVariable("NARIN_DATA") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NarinPOS");
var shop = new Shop(Path.GetFullPath(folder));
var sessions = new ConcurrentDictionary<string, (string User, DateTime Expires)>();
var app = builder.Build();
app.Use(async (ctx, next) =>
{
    var req = ctx.Request;
    var res = ctx.Response;
    res.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    res.Headers["X-Content-Type-Options"] = "nosniff";
    res.Headers.CacheControl = "no-store";
    if (req.Host.Value != host || (req.Method != "GET" && (req.Headers["X-Narin"] != "1" ||
        (req.Headers.ContainsKey("Origin") && req.Headers.Origin != url))))
    {
        res.StatusCode = 403;
        return;
    }
    var session = req.Cookies[cookie] ?? "";
    if (sessions.TryGetValue(session, out var s) && s.Expires > DateTime.UtcNow)
        ctx.Items["user"] = s.User;
    try { await next(); }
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
    catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == 2067)
    {
        res.StatusCode = 409;
        await res.WriteAsJsonAsync(new { error = "That barcode or account or supplier name is already in use." });
    }
    catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException && !res.HasStarted)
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
    sessions[token] = (employee.Id, DateTime.UtcNow.AddHours(8));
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
    return new { store = shop.StoreName(), user = current };
});
app.MapPost("/api/setup", (HttpContext ctx, Setup input) => SignIn(ctx, shop.Initialize(input))).RequireRateLimiting("login");
app.MapPost("/api/login", (HttpContext ctx, Login input) => SignIn(ctx, shop.SignIn(input))).RequireRateLimiting("login");
app.MapPost("/api/logout", (HttpContext ctx) => { SignOut(ctx); return Results.Ok(); });
app.MapGet("/api/products", (HttpContext ctx) => shop.Catalog(User(ctx)));
app.MapPost("/api/products", (HttpContext ctx, Product p) => new { id = shop.SaveProduct(User(ctx), p) });
app.MapGet("/api/suppliers", (HttpContext ctx) => shop.Suppliers(User(ctx)));
app.MapPost("/api/suppliers", (HttpContext ctx, Supplier s) => new { id = shop.SaveSupplier(User(ctx), s) });
app.MapGet("/api/team", (HttpContext ctx) => shop.Team(User(ctx)));
app.MapPost("/api/team", (HttpContext ctx, Login input) => shop.AddCashier(User(ctx), input));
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
app.MapPost("/api/backup", (HttpContext ctx) => new { path = shop.Backup(User(ctx)) });

if (args.Contains("--open"))
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception) { Console.WriteLine($"Open {url} in your browser."); }
    });
app.Run();
