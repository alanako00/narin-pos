using Microsoft.Data.Sqlite;
using System.Globalization;

namespace Market.Core;

internal static class Sql
{
    static SqliteCommand Command(SqliteConnection db, string sql, object?[] args)
    {
        var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++)
            cmd.Parameters.AddWithValue($"@p{i}", args[i] ?? DBNull.Value);
        return cmd;
    }

    public static int Run(this SqliteConnection db, string sql, params object?[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static T? Value<T>(this SqliteConnection db, string sql, params object?[] args)
    {
        using var cmd = Command(db, sql, args);
        return cmd.ExecuteScalar() is T v ? v : default;
    }

    public static List<T> Query<T>(this SqliteConnection db, string sql, Func<SqliteDataReader, T> read,
        params object?[] args)
    {
        using var cmd = Command(db, sql, args);
        using var rows = cmd.ExecuteReader();
        var list = new List<T>();
        while (rows.Read()) list.Add(read(rows));
        return list;
    }
}

public sealed partial class Shop
{
    readonly string file;
    readonly TimeProvider clock;
    readonly object backupLock = new();
    string? lastBackupDay;
    DateTimeOffset Now => clock.GetLocalNow();
    static string Key() => Guid.NewGuid().ToString("N");
    static string Day(DateTimeOffset date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public Shop(string directory, TimeProvider? time = null)
    {
        clock = time ?? TimeProvider.System;
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
        else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        file = Path.Combine(directory, "market.db");
        using var db = Connect(file);
        var version = db.Value<long>("PRAGMA user_version");
        if (version is < 0 or > 8) throw new StoreError("Unsupported database version.");
        if (version == 0 && db.Value<long>("SELECT COUNT(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'") > 0)
            throw new StoreError("Unrecognized database.");
        if (version > 0) Check(db, false);
        if (version is 1 or 2 or 3 or 4 or 5 or 6 or 7) Snapshot(db, true, prefix: "before-upgrade", allowUninitialized: true);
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
        if (version<=6)
        {
            ExecuteScript(db,"Business");
        }
        if(version<=7)
        {
            ExecuteScript(db,"BusinessCustomization");
            if (version > 0) Audit(db, null, "Upgrade", $"Schema {version} to 8");
            Check(db, true, allowUninitialized: true);
        }
        tx.Commit();
        db.Run("PRAGMA foreign_keys=ON");
        db.Run("PRAGMA optimize");
    }

    static void ExecuteScript(SqliteConnection db, string name)
    {
        using var script = new StreamReader(typeof(Shop).Assembly
            .GetManifestResourceStream($"Market.Core.{name}.sql")!);
        db.Run(script.ReadToEnd());
    }

    SqliteConnection Open() => Connect(file, existing: true);
    static SqliteConnection Connect(string path, bool readOnly = false, bool existing = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 8,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : existing ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate
        }.ToString());
        try
        {
            db.Open();
            db.Run("PRAGMA trusted_schema=OFF; PRAGMA synchronous=FULL");
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    T Write<T>(Func<SqliteConnection, T> save)
    {
        using var db = Open();
        if (db.Value<long>("SELECT COUNT(*) FROM store") != 0) Snapshot(db, false);
        using var tx = db.BeginTransaction();
        var result = save(db);
        tx.Commit();
        return result;
    }

    static void Check(SqliteConnection db, bool full, bool allowUninitialized = false)
    {
        var version = db.Value<long>("PRAGMA user_version");
        if (db.Value<string>(full ? "PRAGMA integrity_check" : "PRAGMA quick_check") != "ok" ||
           db.Value<long>("SELECT COUNT(*) FROM pragma_foreign_key_check") != 0 ||
           version is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8))
            throw new StoreError("Database verification failed.");
        if (!full) return;
        // An earlier version could create its schema before initial store setup.
        // Preserve that empty database during upgrade without relaxing normal
        // backup or restore checks for initialized stores.
        if (allowUninitialized &&
            db.Value<long>("""
                SELECT (SELECT count(*) FROM store)+(SELECT count(*) FROM employee)+
                    (SELECT count(*) FROM supplier)+(SELECT count(*) FROM product)+
                    (SELECT count(*) FROM receipt)+(SELECT count(*) FROM line)+
                    (SELECT count(*) FROM movement)
                """) == 0 &&
            (version == 1 || db.Value<long>("""
                SELECT (SELECT count(*) FROM shift)+(SELECT count(*) FROM expense)+
                    (SELECT count(*) FROM purchase)+(SELECT count(*) FROM purchase_item)
                """) == 0))
            return;
        if (db.Value<long>("SELECT count(*) FROM store") != 1 ||
           db.Value<long>("SELECT count(*) FROM employee WHERE manager=1 AND active=1") != 1 ||
           db.Value<long>("""
            SELECT count(*) FROM product p WHERE stock<>COALESCE(
              (SELECT sum(delta) FROM movement m WHERE p.id=m.product),0)
            """) != 0)
            throw new StoreError("Invalid store, owner or stock balance.");
        var amount = version == 1 ? "quantity*price" : "net";
        if (db.Value<long>($"SELECT count(*) FROM receipt r WHERE total<>COALESCE((SELECT SUM({amount}) FROM line WHERE receipt=r.id),0)") != 0)
            throw new StoreError("Invalid receipt balance.");
        if(version>=5&&(db.Value<long>("""
            SELECT count(*) FROM receipt r WHERE credit>0 AND
              (customer IS NULL OR NOT EXISTS(SELECT 1 FROM customer_ledger l WHERE l.receipt=r.id
               AND l.customer=r.customer AND l.amount=CASE WHEN r.original IS NULL THEN r.credit ELSE -r.credit END))
            """)!=0||db.Value<long>("""
            SELECT count(*) FROM (SELECT customer FROM customer_ledger GROUP BY customer HAVING SUM(amount)<0)
            """)!=0))throw new StoreError("Invalid customer balance.");
    }

    public string Backup(string user, string? folder = null)
    {
        using var db = Open();
        RequireOwner(db, user);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || folder.StartsWith("//") || !Directory.Exists(folder))
                throw new StoreError("Choose an existing absolute local or USB directory.");
        }
        else folder = null;
        var result = Snapshot(db, true, folder);
        Audit(db, user, "Backup", Path.GetFileName(result));
        return result;
    }

    string Snapshot(SqliteConnection db, bool manual, string? folder = null, string prefix = "manual",
        bool allowUninitialized = false)
    {
        lock (backupLock)
        {
            var day = Day(Now);
            var dir = folder ?? Path.Combine(Path.GetDirectoryName(file)!, "backups");
            var name = manual ? $"{prefix}-{day}-{Key()}.db" : $"daily-{day}.db";
            var path = Path.Combine(dir, name);
            if (!manual && lastBackupDay == day && File.Exists(path)) return path;
            Directory.CreateDirectory(dir);
            if (!File.Exists(path)) CopyVerified(db, path, allowUninitialized);
            else { using var old = Connect(path, true); Check(old, true, allowUninitialized); }
            if (!manual) lastBackupDay = day;
            return path;
        }
    }

    static void CopyVerified(SqliteConnection db, string path, bool allowUninitialized = false)
    {
        var tmp = path + "." + Key() + ".tmp";
        try
        {
            using (var copy = Connect(tmp))
            {
                db.BackupDatabase(copy);
                copy.Run("PRAGMA journal_mode=DELETE");
                Check(copy, true, allowUninitialized);
            }
            using (var check = Connect(tmp, true)) Check(check, true, allowUninitialized);
            File.Move(tmp, path, false);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    // Restore to a separate location so that a failed recovery cannot overwrite a live till.
    public static Shop Restore(string source, string target)
    {
        if (!File.Exists(source) || (Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target).Any()))
            throw new StoreError("Choose an existing backup and an empty recovery folder.");
        using var input = Connect(source, true);
        Check(input, true);
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(target);
        else Directory.CreateDirectory(target, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        CopyVerified(input, Path.Combine(target, "market.db"));
        var shop = new Shop(target);
        using var db = shop.Open();
        Check(db, true);
        shop.Audit(db, null, "Restore", "Verified snapshot restored");
        return shop;
    }
}
