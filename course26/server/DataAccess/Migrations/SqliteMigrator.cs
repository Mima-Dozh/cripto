using System.Data;
using Microsoft.Data.Sqlite;

namespace Course26.Server.DataAccess.Migrations;

public sealed class SqliteMigrator : IDatabaseMigrator
{
    readonly SqlMigration[] migrations;
    readonly bool allowLegacy;

    public SqliteMigrator()
        : this(MigrationCatalog.All) { allowLegacy = true; }

    public SqliteMigrator(IEnumerable<SqlMigration> migrations)
    {
        this.migrations = migrations.OrderBy(m => m.Version).ToArray();
        if (this.migrations.Length == 0)
            throw new ArgumentException("Migration catalog is empty");
        for (int i = 0; i < this.migrations.Length; i++)
        {
            var migration = this.migrations[i];
            if (
                migration.Version != i + 1
                || string.IsNullOrWhiteSpace(migration.Name)
                || string.IsNullOrWhiteSpace(migration.Sql)
            )
                throw new ArgumentException(
                    "Migration versions must be consecutive starting at 1, with "
                        + "nonempty names and SQL"
                );
        }
    }

    public IReadOnlyList<int> Apply(SqliteConnection connection)
    {
        if (connection.State != ConnectionState.Open)
            throw new InvalidOperationException("Migration connection must be open");
        // BEGIN IMMEDIATE serializes writers before reading history. Another process
        // waits and then sees the committed versions instead of executing them twice.
        using var transaction = connection.BeginTransaction(deferred: false);
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    name TEXT NOT NULL,
                    checksum TEXT NOT NULL,
                    applied_utc TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }
        var history = new List<(long Version, string Name, string Checksum)>();
        using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText =
                "SELECT version, name, checksum FROM schema_migrations ORDER BY version";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                history.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        }
        bool legacy = allowLegacy && history.Count > 0
            && history[0] == LegacySchema.History[0];
        var pending = legacy ? LegacySchema.Upgrade : migrations;
        var expected = legacy
            ? LegacySchema.History.Concat(pending.Select(m => ((long)m.Version, m.Name, m.Checksum))).ToArray()
            : pending.Select(m => ((long)m.Version, m.Name, m.Checksum)).ToArray();
        for (int i = 0; i < history.Count; i++)
        {
            var entry = history[i];
            if (i >= expected.Length || entry.Version != i + 1)
                throw new InvalidOperationException(
                    $"Unknown or nonconsecutive database migration version {entry.Version}; use the matching application version");
            if (entry != expected[i])
                throw new InvalidOperationException(
                    $"Applied migration {entry.Version} was modified; restore its original SQL and add a new migration");
        }
        if (legacy && history.Count < LegacySchema.History.Length)
            throw new InvalidOperationException("Legacy upgrade requires both original migrations");
        var result = new List<int>();
        foreach (var migration in pending.Where(m => m.Version > history.Count))
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = migration.Sql;
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    "INSERT INTO schema_migrations(version,name,checksum,applied_utc) "
                    + "VALUES($version,$name,$checksum,$applied)";
                command.Parameters.AddWithValue("$version", migration.Version);
                command.Parameters.AddWithValue("$name", migration.Name);
                command.Parameters.AddWithValue("$checksum", migration.Checksum);
                command.Parameters.AddWithValue(
                    "$applied",
                    DateTimeOffset.UtcNow.ToString(
                        "O",
                        System.Globalization.CultureInfo.InvariantCulture
                    )
                );
                command.ExecuteNonQuery();
            }
            result.Add(migration.Version);
        }
        // The entire pending batch and its history either commit together or roll back.
        transaction.Commit();
        return result;
    }
}
