using static Market.Core.Infrastructure.Connections;
using static Market.Core.Infrastructure.Validation;
using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal sealed class BackupService(Connections connections, string file, TimeProvider clock, ConfigurationReader reader) : IBackups
{
    readonly object backupLock = new();
    string? lastBackupDay;
    DateTimeOffset Now => clock.GetLocalNow();

    public string Backup(string user, string? folder = null)
    {
        using var db = connections.Open();
        RequireOwner(db, user);
        if (!string.IsNullOrWhiteSpace(folder))
        {
            if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || folder.StartsWith("//") || !Directory.Exists(folder))
                throw new StoreError("Choose an existing absolute local or USB directory.");
        }
        else folder = null;
        var result = Snapshot(db, true, folder);
        Access.Audit(db, Now, user, "Backup", Path.GetFileName(result));
        return result;
    }

    internal string Snapshot(SqliteConnection db, bool manual, string? folder = null, string prefix = "manual",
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
            if (!File.Exists(path)) CopyVerified(db, path, allowUninitialized, reader);
            else
            {
                using var old = Connect(path, true);
                Check(old, true, allowUninitialized, reader);
                if (old.Value<string>("SELECT branch FROM store") != db.Value<string>("SELECT branch FROM store"))
                    throw new StoreError("Backup belongs to another store.");
            }
            if (!manual) lastBackupDay = day;
            return path;
        }
    }

    internal static void CopyVerified(SqliteConnection db, string path, bool allowUninitialized = false, ConfigurationReader? verifier = null)
    {
        var tmp = path + "." + Key() + ".tmp";
        try
        {
            using (var copy = Connect(tmp))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                db.BackupDatabase(copy);
                copy.Run("PRAGMA journal_mode=DELETE");
                Check(copy, true, allowUninitialized, verifier);
            }
            using (var check = Connect(tmp, true)) Check(check, true, allowUninitialized, verifier);
            File.Move(tmp, path, false);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public string AutomaticBackup(string folder)
    {
        using var db = connections.Open();
        var branch = db.Value<string>("SELECT branch FROM store");
        if (string.IsNullOrEmpty(branch)) throw new StoreError("Set up your store first.");
        if (branch.Length > 80 || branch.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
            throw new StoreError("Invalid store identifier.");
        if (!Directory.Exists(folder)) throw new StoreError("Backup folder is unavailable.");
        lock (backupLock)
        {
            var path = Path.Combine(folder, $"narin-{branch}-{Now:yyyy-MM-dd-HH}.db");
            if (!File.Exists(path)) CopyVerified(db, path, verifier:reader);
            else
            {
                using var existing = Connect(path, true);
                Check(existing, true, reader:reader);
                if (existing.Value<string>("SELECT branch FROM store") != branch) throw new StoreError("Backup belongs to another store.");
            }
            return path;
        }
    }
}
