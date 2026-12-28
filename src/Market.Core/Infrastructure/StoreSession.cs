using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal interface IStoreTransactions
{
    DateTimeOffset Now { get; }
    StoreSession Open(bool snapshot = false);
    T Write<T>(Func<StoreSession, T> command);
    void Audit(StoreSession db, string? user, string action, string detail);
}

// Data adapters use this connection for the lifetime of one operation. Read
// snapshots are deferred, and only the coordinator commits write transactions.
internal sealed class StoreSession(SqliteConnection connection, ConfigurationReader reader) : IDisposable
{
    internal SqliteConnection Connection { get; } = connection;
    internal ConfigurationReader Reader { get; } = reader;
    CustomerPlan? plan;
    BusinessSettings? preferences;
    internal CustomerPlan Plan => plan ??= Reader.Load(Connection);
    internal BusinessSettings Preferences => preferences ??= SettingsData.Settings(this, "", null).SingleOrDefault() ?? new();
    internal bool Enabled(string feature) => Plan.Features.Contains(feature) && Switches.Enabled(Preferences, feature)
        && (feature != "debtReminders" || Enabled("customers"));

    internal bool Outstanding(string feature, string user) => feature switch
    {
        "customers" => Connection.Value<long>("SELECT EXISTS(SELECT customer FROM customer_ledger GROUP BY customer HAVING SUM(amount)>0)") != 0,
        "purchasing" => Connection.Value<long>("SELECT EXISTS(SELECT 1 FROM purchase WHERE state='Pending') OR EXISTS(SELECT supplier FROM supplier_ledger GROUP BY supplier HAVING SUM(amount)>0)") != 0,
        "heldSales" => Connection.Value<long>("SELECT EXISTS(SELECT 1 FROM held_sale WHERE employee=@p0)", user) != 0,
        _ => false
    };
    SqliteTransaction? snapshot;
    internal void BeginSnapshot() => snapshot = Connection.BeginTransaction(deferred: true);

    public void Dispose()
    {
        try { snapshot?.Dispose(); }
        finally { Connection.Dispose(); }
    }
}
