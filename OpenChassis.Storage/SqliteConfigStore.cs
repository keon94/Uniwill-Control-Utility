using Microsoft.Data.Sqlite;

namespace OpenChassis.Storage;

/// <summary>
/// <see cref="IConfigStore"/> in one SQLite file: a single table of (section, key, value).
/// WAL journaling lets reads run beside a write. This app's own writes queue for a lock: SQLite's
/// has no queue, so on a slow disk one thread could lose every race until the command timeout.
/// Another process's write is waited for up to that timeout. <see cref="Update"/> takes SQLite's
/// write lock before it reads (BEGIN IMMEDIATE), so a read-modify-write can't interleave with another.
/// </summary>
public sealed class SqliteConfigStore : IConfigStore
{
    private readonly string _connectionString;
    private readonly Lock _writing = new();

    public SqliteConfigStore(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            DefaultTimeout = 10,
        }.ToString();

        using SqliteConnection connection = Open();
        Execute(connection, null, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS config (
                section TEXT NOT NULL,
                key     TEXT NOT NULL,
                value   TEXT NOT NULL,
                PRIMARY KEY (section, key)
            ) WITHOUT ROWID;
            """);
    }

    public IReadOnlyDictionary<string, string> Read(string section)
    {
        using SqliteConnection connection = Open();
        using SqliteCommand command = Command(connection, null, "SELECT key, value FROM config WHERE section = $section", ("$section", section));
        using SqliteDataReader reader = command.ExecuteReader();

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        while (reader.Read())
            values[reader.GetString(0)] = reader.GetString(1);
        return values;
    }

    public void Write(string section, IReadOnlyDictionary<string, string?> values)
    {
        if (values.Count == 0)
            return;

        using Lock.Scope turn = _writing.EnterScope();
        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        foreach ((string key, string? value) in values)
            Put(connection, transaction, section, key, value);
        transaction.Commit();
    }

    public void Replace(string section, IReadOnlyDictionary<string, string> values)
    {
        using Lock.Scope turn = _writing.EnterScope();
        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction();
        using (SqliteCommand clear = Command(connection, transaction, "DELETE FROM config WHERE section = $section", ("$section", section)))
            clear.ExecuteNonQuery();
        foreach ((string key, string value) in values)
            Put(connection, transaction, section, key, value);
        transaction.Commit();
    }

    public string? Update(string section, string key, Func<string?, string?> change)
    {
        using Lock.Scope turn = _writing.EnterScope();
        using SqliteConnection connection = Open();
        using SqliteTransaction transaction = connection.BeginTransaction(deferred: false);
        using SqliteCommand read = Command(connection, transaction,
            "SELECT value FROM config WHERE section = $section AND key = $key", ("$section", section), ("$key", key));
        string? value = change(read.ExecuteScalar() as string);
        Put(connection, transaction, section, key, value);
        transaction.Commit();
        return value;
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }

    private static void Put(SqliteConnection connection, SqliteTransaction transaction, string section, string key, string? value)
    {
        using SqliteCommand command = value is null
            ? Command(connection, transaction, "DELETE FROM config WHERE section = $section AND key = $key",
                ("$section", section), ("$key", key))
            : Command(connection, transaction,
                "INSERT INTO config (section, key, value) VALUES ($section, $key, $value) ON CONFLICT (section, key) DO UPDATE SET value = excluded.value",
                ("$section", section), ("$key", key), ("$value", value));
        command.ExecuteNonQuery();
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        using SqliteCommand command = Command(connection, transaction, sql);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object Value)[] parameters)
    {
        SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach ((string name, object value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command;
    }
}
