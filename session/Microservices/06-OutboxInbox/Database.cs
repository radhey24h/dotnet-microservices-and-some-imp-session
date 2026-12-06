using Microsoft.Data.Sqlite;

namespace Session.OutboxInbox;

/// <summary>
/// A throw-away SQLite file per service ("database per service"). Plain ADO.NET on purpose: you can SEE the transaction
/// boundaries (BeginTransaction ... Commit), which is the whole point of the outbox and inbox patterns.
/// </summary>
public sealed class Database : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"session-outbox-{Guid.NewGuid():N}.db");

    public Database(string schema)
    {
        using var connection = Open();
        Execute(connection, schema);
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
        connection.Open();
        return connection;
    }

    public long Count(string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        foreach (var file in new[] { _path, _path + "-journal", _path + "-wal", _path + "-shm" })
        {
            try { File.Delete(file); } catch { /* best effort cleanup of a temp file */ }
        }
    }
}
