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
internal sealed class StoreSession(SqliteConnection connection) : IDisposable
{
    internal SqliteConnection Connection { get; } = connection;
    SqliteTransaction? snapshot;
    internal void BeginSnapshot() => snapshot = Connection.BeginTransaction(deferred: true);

    public void Dispose()
    {
        try { snapshot?.Dispose(); }
        finally { Connection.Dispose(); }
    }
}
