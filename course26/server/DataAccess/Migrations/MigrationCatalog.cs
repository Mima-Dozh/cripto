namespace Course26.Server.DataAccess.Migrations;

public static class MigrationCatalog
{
    public static IReadOnlyList<SqlMigration> All { get; } = Array.AsReadOnly<SqlMigration>([
        InitialSchema.Definition,
        ServerDhParameters.Definition,
    ]);
}
