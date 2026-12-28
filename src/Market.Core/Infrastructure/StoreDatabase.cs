using static Market.Core.Infrastructure.Connections;
using static Market.Core.Infrastructure.Validation;
using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

// One coordinator per store. Nested postings receive the open transaction's connection.
internal sealed class StoreDatabase : IStoreTransactions
{
    readonly Connections connections;
    readonly ConfigurationReader reader;
    readonly TimeProvider clock;
    internal BackupService Backups { get; }
    public DateTimeOffset Now => clock.GetLocalNow();
    public StoreSession Open(bool snapshot = false)
    {
        var session = new StoreSession(connections.Open(), reader);
        try
        {
            if (snapshot) session.BeginSnapshot();
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    public void Audit(StoreSession db, string? user, string action, string detail) =>
        Access.Audit(db.Connection, Now, user, action, detail);
    internal void Audit(SqliteConnection db, string? user, string action, string detail) =>
        Access.Audit(db, Now, user, action, detail);

    internal StoreDatabase(string directory, TimeProvider? time = null, ConfigurationReader? configuration = null)
    {
        reader = configuration ?? new();
        clock = time ?? TimeProvider.System;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var file = Path.Combine(directory, "market.db");
        connections = new Connections(file);
        Backups = new BackupService(connections, file, clock, reader);
        using var db = Connect(file);
        var version = db.Value<long>("PRAGMA user_version");
        if (version is < 0 or > 11) throw UnsupportedVersion(version);
        if (version == 0 && db.Value<long>("SELECT COUNT(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'") > 0)
            throw new StoreError("Unrecognized database.");
        if (version > 0) Check(db, false, allowUninitialized: true, reader);
        if (version is > 0 and < 10) Backups.Snapshot(db, true, prefix: "before-upgrade", allowUninitialized: true);
        if (version == 10) Backups.Snapshot(db, true, prefix: "before-configuration", allowUninitialized: true);
        db.Run("PRAGMA journal_mode=WAL");
        if (version < 3) db.Run("PRAGMA foreign_keys=OFF");
        using var tx = db.BeginTransaction();
        version = db.Value<long>("PRAGMA user_version");
        if (version == 0) ExecuteScript(db, "Schema");
        if (version <= 1) ExecuteScript(db, "Upgrade");
        if (version <= 2)
        {
            ExecuteScript(db, "ExpandLimits");
        }
        if (version <= 3)
        {
            ExecuteScript(db, "Operations");
        }
        if (version <= 4)
        {
            ExecuteScript(db, "Credit");
        }
        if (version <= 5)
        {
            ExecuteScript(db, "ReceiptSettings");
        }
        if (version <= 6)
        {
            ExecuteScript(db, "Business");
        }
        if (version <= 7)
        {
            ExecuteScript(db, "BusinessCustomization");
        }
        if (version <= 8)
        {
            ExecuteScript(db, "Tracking");
        }
        if (version <= 9)
        {
            ExecuteScript(db, "StoreFeatures");
            if (version > 0) Audit(db, null, "Upgrade", $"Schema {version} to 10");
            Check(db, true, allowUninitialized: true);
        }
        if (version <= 10)
        {
            ExecuteScript(db, "Configuration");
            if (version > 0) Audit(db, null, "Upgrade", "Schema 10 to 11");
            Check(db, true, allowUninitialized: true, reader);
        }
        tx.Commit();
        db.Run("PRAGMA foreign_keys=ON");
        db.Run("PRAGMA optimize");
    }

    static void ExecuteScript(SqliteConnection db, string name)
    {
        using var script = new StreamReader(typeof(StoreDatabase).Assembly
            .GetManifestResourceStream($"Market.Core.{name}.sql")!);
        db.Run(script.ReadToEnd());
    }

    public T Write<T>(Func<StoreSession, T> save)
    {
        using var session = Open();
        var db = session.Connection;
        if (db.Value<long>("SELECT COUNT(*) FROM store") != 0) Backups.Snapshot(db, false);
        using var tx = db.BeginTransaction();
        var result = save(session);
        tx.Commit();
        return result;
    }

    // Restore to a separate location so that a failed recovery cannot overwrite a live till.
    internal static StoreDatabase Restore(string source, string target)
    {
        if (!File.Exists(source) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
            throw new StoreError("Choose an existing backup and an empty recovery folder.");
        using var input = Connect(source, true);
        Check(input, true);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(target);
        else Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        BackupService.CopyVerified(input, Path.Combine(target, "market.db"));
        var shop = new StoreDatabase(target);
        using var db = shop.connections.Open();
        Check(db, true);
        shop.Audit(db, null, "Restore", "Verified snapshot restored");
        return shop;
    }
}
