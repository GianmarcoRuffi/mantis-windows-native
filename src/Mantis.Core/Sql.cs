using Microsoft.Data.Sqlite;

namespace Mantis.Core;

internal static class Sql
{
    private static SqliteCommand Command(SqliteConnection db, string sql, SqliteTransaction? tx,
        (string Name, object? Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        command.Transaction = tx;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    internal static int Execute(this SqliteConnection db, string sql, SqliteTransaction? tx = null,
        params (string Name, object? Value)[] parameters)
    {
        using var command = Command(db, sql, tx, parameters);
        return command.ExecuteNonQuery();
    }

    internal static List<T> Read<T>(this SqliteConnection db, string sql, Func<SqliteDataReader, T> map,
        SqliteTransaction? tx = null, params (string Name, object? Value)[] parameters)
    {
        using var command = Command(db, sql, tx, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
            rows.Add(map(reader));
        return rows;
    }
}
