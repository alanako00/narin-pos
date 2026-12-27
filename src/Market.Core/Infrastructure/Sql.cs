using Microsoft.Data.Sqlite;

namespace Market.Core.Infrastructure;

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
