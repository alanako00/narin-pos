using Microsoft.Data.Sqlite;

namespace Market.Core;

public sealed partial class Shop : IStore
{
    readonly StoreDatabase store;
    public Shop(string directory, TimeProvider? time = null) : this(new StoreDatabase(directory, time)) { }
    Shop(StoreDatabase store) => this.store = store;
    public static Shop Restore(string source, string target) => new(StoreDatabase.Restore(source, target));
    public string Backup(string user, string? folder = null) => store.Backups.Backup(user, folder);
    public string AutomaticBackup(string folder) => store.Backups.AutomaticBackup(folder);
    SqliteConnection Open() => store.Open();
    T Write<T>(Func<SqliteConnection,T> action) => store.Write(action);
    DateTimeOffset Now => store.Now;
    void Audit(SqliteConnection db, string? user, string action, string detail) => store.Audit(db, user, action, detail);
}
