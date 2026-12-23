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
        using var db = Open();
        db.Run("PRAGMA journal_mode=WAL");
        using var tx = db.BeginTransaction();
        switch (db.Value<long>("PRAGMA user_version"))
        {
            case 0:
                using (var schema = new StreamReader(typeof(Shop).Assembly
                    .GetManifestResourceStream("Market.Core.Schema.sql")!))
                    db.Run(schema.ReadToEnd());
                break;
            case 1: break;
            default: throw new StoreError("This database requires a different version of Narin.");
        }
        tx.Commit();
    }

    SqliteConnection Open() => Connect(file);

    static SqliteConnection Connect(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 5
        }.ToString());
        db.Open();
        return db;
    }

    T Write<T>(Func<SqliteConnection, T> save)
    {
        using var db = Open();
        if (db.Value<long>("SELECT COUNT(*) FROM store") != 0)
            Snapshot(db, false);
        // BEGIN IMMEDIATE serializes stock checks and all corresponding writes.
        using var tx = db.BeginTransaction();
        var result = save(db);
        tx.Commit();
        return result;
    }

    public string Backup(string user)
    {
        using var db = Open();
        Authorize(db, user, true);
        return Snapshot(db, true);
    }

    string Snapshot(SqliteConnection db, bool manual)
    {
        lock (backupLock)
        {
            var day = Day(Now);
            var dir = Path.Combine(Path.GetDirectoryName(file)!, "backups");
            var name = manual ? $"manual-{day}-{Key()}.db" : $"daily-{day}.db";
            var path = Path.Combine(dir, name);
            if (!manual && lastBackupDay == day && File.Exists(path)) return path;
            Directory.CreateDirectory(dir);
            if (!File.Exists(path))
            {
                var temp = path + "." + Key() + ".tmp";
                using (var copy = Connect(temp))
                {
                    db.BackupDatabase(copy);
                    copy.Run("PRAGMA journal_mode=DELETE");
                    if (copy.Value<string>("PRAGMA integrity_check") != "ok" ||
                        copy.Value<long>("SELECT COUNT(*) FROM pragma_foreign_key_check") != 0)
                        throw new StoreError("Backup verification failed. Check the data folder.");
                }
                File.Move(temp, path);
            }
            if (!manual) lastBackupDay = day;
            return path;
        }
    }
}
