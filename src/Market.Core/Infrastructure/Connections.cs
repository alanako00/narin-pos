using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

internal sealed class Connections(string file)
{
    internal SqliteConnection Open() => Connect(file, existing: true);
    internal static SqliteConnection Connect(string path, bool readOnly = false, bool existing = false)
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

}
