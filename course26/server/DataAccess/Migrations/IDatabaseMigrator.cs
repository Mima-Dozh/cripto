using Microsoft.Data.Sqlite;

namespace Course26.Server.DataAccess.Migrations;

public interface IDatabaseMigrator
{
    IReadOnlyList<int> Apply(SqliteConnection connection);
}
