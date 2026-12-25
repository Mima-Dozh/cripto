using Course26.Server.DataAccess;
using Course26.Server.DataAccess.Migrations;
using Microsoft.Data.Sqlite;

static class MigrationChecks
{
    static SqliteConnection Open(string file)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = file,
                Pooling = false,
                DefaultTimeout = 15,
            }.ToString()
        );
        connection.Open();
        return connection;
    }

    static object? Sql(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    static void Reject(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        catch (SqliteException)
        {
            return;
        }
        throw new Exception("Expected migration rejection");
    }

    public static async Task Run()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "course26-migrations-" + Guid.NewGuid()
        );
        Directory.CreateDirectory(directory);
        try
        {
            var migrator = new SqliteMigrator();
            Check(MigrationCatalog.All.Count == 2, "Expected initial schema and DH parameters migration");
            using (var fresh = Open(Path.Combine(directory, "fresh.sqlite")))
            {
                Sql(fresh, "PRAGMA foreign_keys=ON");
                Check(migrator.Apply(fresh).SequenceEqual(new[] { 1, 2 }), "Schema not applied");
                Check((long)Sql(fresh, "SELECT count(*) FROM schema_migrations")! == 2,
                    "Expected two history entries");
                Check((long)Sql(fresh, "SELECT count(*) FROM sqlite_master WHERE type='table'")! == 9,
                    "Schema must create all eight application tables and history");
                Check((long)Sql(fresh, "SELECT count(*) FROM dh_parameters")! == 0,
                    "Empty database must wait for DH generation");
                Check((long)Sql(fresh, "SELECT count(*) FROM sqlite_master WHERE type='index' AND sql IS NOT NULL")! == 0,
                    "Initial schema must not create explicit indexes");
                Sql(fresh, """
                    INSERT INTO users VALUES('alice','salt','hash');
                    INSERT INTO rooms(id,a,b,dhModulus,dhGenerator) VALUES('room','alice','bobby','modulus','generator');
                    INSERT INTO room_members(room,login,position,publicKey) VALUES('room','alice',0,'public-a');
                    INSERT INTO room_members(room,login,position,publicKey) VALUES('room','bobby',1,'public-b');
                    INSERT INTO messages(room,sender,message_id,recipient,parts,status,envelope) VALUES('room','alice','msg','bobby',1048833,'sent','envelope');
                    INSERT INTO message_fragments(room,sender,message_id,part,status,payload,payload_hash) VALUES('room','alice','msg',1048832,'sent','encrypted','hash');
                    INSERT INTO message_receipts(receipt,room,sender,message_id,part,recipient,broker_reply,expires) VALUES('receipt','room','alice','msg',1048832,'bobby','reply',123);
                    """);
                string timestamp = (string)Sql(fresh, "SELECT applied_utc FROM schema_migrations WHERE version=1")!;
                Check(migrator.Apply(fresh).Count == 0, "Initial schema ran twice");
                Check((string)Sql(fresh, "SELECT applied_utc FROM schema_migrations WHERE version=1")! == timestamp,
                    "Repeated startup changed history");
                Check((string)Sql(fresh, "SELECT payload FROM message_fragments")! == "encrypted",
                    "Repeated startup lost ciphertext");
                Check(Sql(fresh, "PRAGMA foreign_key_check") == null, "Foreign keys are inconsistent");
                Reject(() => Sql(fresh, "UPDATE messages SET parts=1048834"));
                Reject(() => Sql(fresh, "UPDATE message_fragments SET part=1048833"));
                Reject(() => Sql(fresh, "UPDATE room_members SET position=0 WHERE login='bobby'"));
                foreach (string position in new[] { "-1", "2", "0.5", "NULL", "0", "1" })
                    Reject(() => Sql(fresh,
                        $"INSERT INTO room_members(room,login,position) VALUES('room','carol',{position})"));
                Reject(() => Sql(fresh, "UPDATE room_members SET position=2 WHERE login='bobby'"));
                Check((long)Sql(fresh, "SELECT count(*) FROM room_members WHERE room='room'")! == 2,
                    "Rejected writes changed the room membership");
                Reject(() => Sql(fresh, "DELETE FROM rooms WHERE id='room'"));
                Sql(fresh, "UPDATE schema_migrations SET checksum='tampered' WHERE version=1");
                Reject(() => migrator.Apply(fresh));
            }
            string applicationDirectory = Path.Combine(directory, "application");
            using (var database = new Database(applicationDirectory, migrator))
            {
                database.CreateRoom("direct", "alice", "bobby", "Twofish", "CBC", "PKCS7");
                database.SetMemberKey("direct", "bobby", "public-key");
                Reject(() => database.CreateRoom("invalid", "alice", "alice", "Twofish", "CBC", "PKCS7"));
                Check(database.FindRoom("invalid").Count == 0, "Invalid room persisted");
            }
            using (var database = new Database(applicationDirectory, migrator))
            {
                var members = database.Members("direct");
                Check(members.Count == 2 && members[1].PublicKey == "public-key",
                    "Restart lost room members or public key");
            }
            using (var previousSchema = Open(Path.Combine(directory, "dh-upgrade.sqlite")))
            {
                new SqliteMigrator(MigrationCatalog.All.Take(1)).Apply(previousSchema);
                Sql(previousSchema, """
                    INSERT INTO users VALUES('alice','salt','hash');
                    INSERT INTO rooms(id,a,b,dhModulus,dhGenerator,publicA,publicB)
                    VALUES('room','alice','bobby','modulus','generator','public-a','public-b');
                    """);
                string checksum = (string)Sql(previousSchema,
                    "SELECT checksum FROM schema_migrations WHERE version=1")!;
                Check(migrator.Apply(previousSchema).SequenceEqual(new[] { 2 }),
                    "Existing database must apply only DH migration");
                Check((string)Sql(previousSchema, "SELECT modulus_hex FROM dh_parameters")! == "modulus"
                    && (string)Sql(previousSchema, "SELECT generator_hex FROM dh_parameters")! == "generator",
                    "Existing room parameters were not reused");
                Check((string)Sql(previousSchema, "SELECT publicA || ':' || publicB FROM rooms")! == "public-a:public-b"
                    && (string)Sql(previousSchema, "SELECT password FROM users")! == "hash",
                    "DH migration changed room keys or accounts");
                Check((string)Sql(previousSchema, "SELECT checksum FROM schema_migrations WHERE version=1")! == checksum,
                    "DH migration rewrote initial history");
                Reject(() => Sql(previousSchema,
                    "INSERT INTO dh_parameters VALUES(2,'other-modulus','other-generator')"));
                Check(migrator.Apply(previousSchema).Count == 0, "DH migration ran twice");
            }
            using (var legacy = Open(Path.Combine(directory, "legacy.sqlite")))
            {
                Sql(legacy, """
                    CREATE TABLE users(login TEXT PRIMARY KEY,salt TEXT NOT NULL,password TEXT NOT NULL);
                    CREATE TABLE contacts(a TEXT,b TEXT,requester TEXT,status TEXT,PRIMARY KEY(a,b));
                    CREATE TABLE rooms(id TEXT PRIMARY KEY,a TEXT,b TEXT,algorithm TEXT,mode TEXT,padding TEXT,closed INTEGER DEFAULT 0,publicA TEXT,publicB TEXT);
                    CREATE INDEX ix_contacts_b ON contacts(b);
                    CREATE INDEX ix_rooms_active_a ON rooms(a) WHERE closed=0;
                    CREATE INDEX ix_rooms_active_b ON rooms(b) WHERE closed=0;
                    CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY,name TEXT NOT NULL,checksum TEXT NOT NULL,applied_utc TEXT NOT NULL);
                    INSERT INTO schema_migrations VALUES(1,'InitialSchema','90D9056CE88FB256350828DD374C3F90FA10023C43488B19E3473E9EBAC3B78C','original');
                    INSERT INTO schema_migrations VALUES(2,'ContactAndRoomIndexes','6688CBD6FB187FB3E76E1940BDB97A76A963A5EEAB3B72FB58795BEC68C8BF66','original');
                    INSERT INTO users VALUES('alice','salt','hash');
                    INSERT INTO contacts VALUES('alice','bobby','alice','accepted');
                    INSERT INTO rooms VALUES('room','alice','bobby','Twofish','CBC','PKCS7',0,'public-a','public-b');
                    """);
                // A failed backfill must roll back DDL and leave the old history intact.
                Sql(legacy, "UPDATE rooms SET b=a");
                Reject(() => migrator.Apply(legacy));
                Check((long)Sql(legacy, "SELECT count(*) FROM schema_migrations")! == 2,
                    "Failed legacy upgrade changed history");
                Check((long)Sql(legacy, "SELECT count(*) FROM pragma_table_info('rooms') WHERE name='dhModulus'")! == 0,
                    "Failed legacy upgrade left partial schema");
                Sql(legacy, "UPDATE rooms SET b='bobby'");
                Check(migrator.Apply(legacy).SequenceEqual(new[] { 3, 4 }), "Legacy upgrade not applied");
                Check((long)Sql(legacy, "SELECT count(*) FROM schema_migrations WHERE version<=2 AND applied_utc='original'")! == 2,
                    "Legacy history was rewritten");
                Check((string)Sql(legacy, "SELECT password FROM users")! == "hash"
                    && (string)Sql(legacy, "SELECT status FROM contacts")! == "accepted",
                    "Legacy accounts or contacts changed");
                Check((long)Sql(legacy, "SELECT count(*) FROM room_members")! == 2
                    && (string)Sql(legacy, "SELECT publicKey FROM room_members WHERE position=1")! == "public-b",
                    "Legacy members or keys lost");
                Check((long)Sql(legacy, "SELECT count(*) FROM dh_parameters")! == 0,
                    "Legacy upgrade invented DH parameters");
                Check(migrator.Apply(legacy).Count == 0, "Legacy upgrade ran twice");
                Sql(legacy, "UPDATE schema_migrations SET checksum='tampered' WHERE version=2");
                Reject(() => migrator.Apply(legacy));
            }
            using (var existing = Open(Path.Combine(directory, "existing.sqlite")))
            {
                Sql(existing, "CREATE TABLE users(login TEXT PRIMARY KEY); INSERT INTO users VALUES('keep');");
                Reject(() => migrator.Apply(existing));
                Check((string)Sql(existing, "SELECT login FROM users")! == "keep", "Existing data changed");
                Check((long)Sql(existing, "SELECT count(*) FROM sqlite_master WHERE type='table'")! == 1,
                    "Rejected initialization left partial tables");
            }
            using (var previous = Open(Path.Combine(directory, "previous-history.sqlite")))
            {
                Sql(previous, """
                    CREATE TABLE schema_migrations(version INTEGER PRIMARY KEY,name TEXT NOT NULL,checksum TEXT NOT NULL,applied_utc TEXT NOT NULL);
                    INSERT INTO schema_migrations VALUES(1,'InitialSchema','90D9056CE88FB256350828DD374C3F90FA10023C43488B19E3473E9EBAC3B78C','original');
                    INSERT INTO schema_migrations VALUES(2,'ContactAndRoomIndexes','previous','original');
                    INSERT INTO schema_migrations VALUES(3,'RoomDhParameters','previous','original');
                    INSERT INTO schema_migrations VALUES(4,'RoomMembers','previous','original');
                    INSERT INTO schema_migrations VALUES(5,'MessageDelivery','previous','original');
                    INSERT INTO schema_migrations VALUES(6,'NumberedCipherBlocks','previous','original');
                    CREATE TABLE saved_data(value TEXT);
                    INSERT INTO saved_data VALUES('keep');
                    """);
                Reject(() => migrator.Apply(previous));
                Check((long)Sql(previous, "SELECT count(*) FROM schema_migrations")! == 6,
                    "Rejected database history was rewritten");
                Check((string)Sql(previous, "SELECT value FROM saved_data")! == "keep",
                    "Rejected database data was changed");
            }
            using (var upgrade = Open(Path.Combine(directory, "upgrade.sqlite")))
            {
                var first = new SqlMigration(
                    1,
                    "First",
                    "CREATE TABLE items(id INTEGER PRIMARY KEY); INSERT INTO items VALUES(7);"
                );
                new SqliteMigrator([first]).Apply(upgrade);
                var broken = new SqlMigration(
                    2,
                    "Second",
                    "CREATE TABLE transient_table(id INTEGER); INSERT INTO "
                        + "nonexistent_table VALUES(1);"
                );
                Reject(() => new SqliteMigrator([first, broken]).Apply(upgrade));
                Check(
                    (long)Sql(upgrade, "SELECT count(*) FROM schema_migrations")! == 1,
                    "Failed migration was recorded"
                );
                Check(
                    (long)
                        Sql(
                            upgrade,
                            "SELECT count(*) FROM sqlite_master WHERE name='transient_table'"
                        )! == 0,
                    "Failed migration DDL was not rolled back"
                );
                Check(
                    (long)Sql(upgrade, "SELECT id FROM items")! == 7,
                    "Previous data lost on failure"
                );
                var second = new SqlMigration(
                    2,
                    "Second",
                    "ALTER TABLE items ADD COLUMN label TEXT NOT NULL DEFAULT 'kept';"
                );
                Check(
                    new SqliteMigrator([first, second]).Apply(upgrade).SequenceEqual(new[] { 2 }),
                    "Only pending migration should run"
                );
                Check(
                    (string)Sql(upgrade, "SELECT label FROM items WHERE id=7")! == "kept",
                    "Upgrade lost data"
                );
                Reject(() => new SqliteMigrator([first]).Apply(upgrade)); // Application downgrade.
                Reject(() =>
                    new SqliteMigrator([
                        first with
                        {
                            Sql = first.Sql + "\n-- edited",
                        },
                        second,
                    ]).Apply(upgrade)
                );
            }
            using (var failure = Open(Path.Combine(directory, "batch-failure.sqlite")))
            {
                Reject(() =>
                    new SqliteMigrator([
                        new(1, "Create", "CREATE TABLE should_rollback(id INTEGER);"),
                        new(2, "Fail", "THIS IS NOT SQL;"),
                    ]).Apply(failure)
                );
                Check(
                    (long)Sql(failure, "SELECT count(*) FROM sqlite_master WHERE type='table'")!
                        == 0,
                    "Pending batch was not atomic"
                );
            }
            string concurrentFile = Path.Combine(directory, "concurrent.sqlite");
            using var barrier = new Barrier(2);
            var runners = Enumerable
                .Range(0, 2)
                .Select(_ =>
                    Task.Run(() =>
                    {
                        using var connection = Open(concurrentFile);
                        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10)))
                            throw new TimeoutException("Migration worker did not start");
                        return new SqliteMigrator().Apply(connection).Count;
                    })
                )
                .ToArray();
            int[] counts = await Task.WhenAll(runners);
            Check(
                counts.Order().SequenceEqual(new[] { 0, 2 }),
                "Concurrent startup applied migrations twice"
            );
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
        Console.WriteLine(
            "Migrations: schema, DH upgrade, existing database rejection, pending upgrades, "
                + "idempotency, checksums, downgrade rejection, atomic rollback and "
                + "concurrent startup: OK"
        );
    }
}
