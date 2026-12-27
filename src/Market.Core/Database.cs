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
        if (version is < 0 or > 10) throw UnsupportedVersion(version);
        if (version == 0 && db.Value<long>("SELECT COUNT(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite_%'") > 0)
            throw new StoreError("Unrecognized database.");
        if (version > 0) Check(db, false, allowUninitialized: true);
        if (version is > 0 and < 10) Snapshot(db, true, prefix: "before-upgrade", allowUninitialized: true);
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
        }
        if(version<=8)
        {
            ExecuteScript(db,"Tracking");
        }
        if(version<=9)
        {
            ExecuteScript(db,"StoreFeatures");
            if (version > 0) Audit(db, null, "Upgrade", $"Schema {version} to 10");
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

    static StoreError UnsupportedVersion(long version) =>
        new($"[DB-VERSION] Unsupported database version {version}. This build reads versions 1 to 10.");

    static void Check(SqliteConnection db, bool full, bool allowUninitialized = false)
    {
        var version = db.Value<long>("PRAGMA user_version");
        if (version is < 1 or > 10) throw UnsupportedVersion(version);
        if (db.Value<string>(full ? "PRAGMA integrity_check" : "PRAGMA quick_check") != "ok")
            throw new StoreError("[DB-INTEGRITY] SQLite integrity check failed. Preserve the files and verify a separate backup.");
        if (db.Value<long>("SELECT EXISTS(SELECT 1 FROM pragma_foreign_key_check)") != 0)
            throw new StoreError("[DB-LINK] A database record references a missing record. Check a separate backup.");

        // A new or upgraded register can be waiting for first setup. Never restore
        // such a file as a store or offer setup over existing business records.
        var stores = db.Value<long>("SELECT count(*) FROM store");
        if (stores == 0 && db.Value<long>("""
                SELECT EXISTS(SELECT 1 FROM employee) OR EXISTS(SELECT 1 FROM supplier)
                    OR EXISTS(SELECT 1 FROM product) OR EXISTS(SELECT 1 FROM receipt)
                    OR EXISTS(SELECT 1 FROM line) OR EXISTS(SELECT 1 FROM movement)
                """) == 0 &&
            (version < 2 || db.Value<long>("""
                SELECT EXISTS(SELECT 1 FROM shift) OR EXISTS(SELECT 1 FROM expense)
                    OR EXISTS(SELECT 1 FROM purchase) OR EXISTS(SELECT 1 FROM purchase_item)
                """) == 0) &&
            (version < 5 || db.Value<long>("SELECT EXISTS(SELECT 1 FROM customer)") == 0))
        {
            if (allowUninitialized) return;
            throw new StoreError("[DB-EMPTY] Store setup was never completed. Choose a backup of an initialized store.");
        }
        if (stores != 1)
            throw new StoreError("[DB-STORE] Expected one store record. Check the data folder and preserve the original files.");
        if (db.Value<long>("SELECT count(*) FROM employee WHERE manager=1 AND active=1") != 1)
            throw new StoreError("[DB-OWNER] Expected exactly one active owner. Verify a separate backup before recovery.");
        if (!full) return;
        if (db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM product p WHERE stock<>COALESCE(
              (SELECT sum(delta) FROM movement m WHERE p.id=m.product),0))
            """) != 0)
            throw new StoreError("[DB-STOCK] Product stock disagrees with movement history. Preserve the files and reconcile before recovery.");
        if (version >= 9) CheckSerials(db);
        if(version>=10 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM warranty w JOIN receipt r ON r.id=w.receipt
                WHERE r.original IS NOT NULL OR w.expires<r.day OR date(w.expires) IS NOT w.expires)
            OR EXISTS(SELECT 1 FROM debt_reminder d JOIN receipt r ON r.id=d.receipt
                WHERE r.original IS NOT NULL OR r.credit<=0 OR d.due<r.day OR date(d.due) IS NOT d.due)
            """)!=0)throw new StoreError("Invalid warranty or debt reminder.");

        var amount = version == 1 ? "quantity*price" : "net";
        if (db.Value<long>($"SELECT count(*) FROM receipt r WHERE total<>COALESCE((SELECT SUM({amount}) FROM line WHERE receipt=r.id),0)") != 0)
            throw new StoreError("[DB-RECEIPT] A receipt total differs from its line amounts.");
        if(version>=2 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                WHERE s.original IS NOT NULL)
            OR EXISTS(SELECT 1 FROM receipt f JOIN line b ON b.receipt=f.id
                LEFT JOIN line a ON a.receipt=f.original AND a.product=b.product
                WHERE f.original IS NOT NULL GROUP BY f.original,b.product
                HAVING a.quantity IS NULL OR SUM(b.quantity)>a.quantity OR SUM(b.net)>a.net OR SUM(b.basis)>a.basis)
            OR EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                GROUP BY f.original HAVING SUM(f.total)>s.total OR SUM(f.card)>s.card)
            """)!=0)throw new StoreError("[DB-REFUND] A refund does not reconcile with its original sale.");
        // Account-wide balances alone cannot prove that a refund belongs to this sale.
        if (version >= 5 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt f JOIN receipt s ON s.id=f.original
                WHERE f.original IS NOT NULL GROUP BY f.original
                HAVING SUM(f.credit)>s.credit OR MAX(f.customer IS NOT s.customer)=1)
            """) != 0)
            throw new StoreError("[DB-REFUND] Refunds exceed the original credit or refer to a different customer.");
        if(version>=4 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM supplier_ledger GROUP BY supplier HAVING SUM(amount)<0)
            """)!=0)throw new StoreError("Invalid supplier balance.");
        if(version>=5 && db.Value<long>("""
            SELECT EXISTS(SELECT 1 FROM receipt WHERE card+credit>total)
            OR EXISTS(SELECT 1 FROM customer_ledger l LEFT JOIN receipt r ON r.id=l.receipt WHERE
                (l.receipt IS NULL AND (l.shift_id IS NULL OR l.amount<>-l.cash-l.card)) OR
                (l.receipt IS NOT NULL AND (l.shift_id IS NOT NULL OR l.cash<>0 OR l.card<>0 OR r.credit=0)))
            """)!=0)throw new StoreError("Invalid payment or repayment balance.");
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
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(dir);
            else Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if (!File.Exists(path)) CopyVerified(db, path, allowUninitialized);
            else
            {
                using var old = Connect(path, true);
                Check(old, true, allowUninitialized);
                if(old.Value<string>("SELECT branch FROM store")!=db.Value<string>("SELECT branch FROM store"))
                    throw new StoreError("Backup belongs to another store.");
            }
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
                if(!OperatingSystem.IsWindows())File.SetUnixFileMode(tmp,UnixFileMode.UserRead|UnixFileMode.UserWrite);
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
