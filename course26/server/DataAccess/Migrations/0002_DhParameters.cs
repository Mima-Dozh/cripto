namespace Course26.Server.DataAccess.Migrations;

internal static class ServerDhParameters
{
    public static readonly SqlMigration Definition = new(
        2,
        "DhParameters",
        """
        CREATE TABLE dh_parameters (
            id INTEGER PRIMARY KEY CHECK(id = 1),
            modulus_hex TEXT NOT NULL,
            generator_hex TEXT NOT NULL
        );
        INSERT INTO dh_parameters(id,modulus_hex,generator_hex)
        SELECT 1, dhModulus, dhGenerator FROM rooms
        WHERE dhModulus <> '' AND dhGenerator <> ''
        ORDER BY id LIMIT 1;
        """
    );
}
