namespace Course26.Server.DataAccess.Migrations;

// The original two-entry history predates the consolidated initial schema.
// Keep its recorded checksums intact and append upgrades on this history branch.
internal static class LegacySchema
{
    public static readonly (long Version, string Name, string Checksum)[] History =
    [
        (1, "InitialSchema", "90D9056CE88FB256350828DD374C3F90FA10023C43488B19E3473E9EBAC3B78C"),
        (2, "ContactAndRoomIndexes", "6688CBD6FB187FB3E76E1940BDB97A76A963A5EEAB3B72FB58795BEC68C8BF66"),
    ];

    public static readonly SqlMigration[] Upgrade =
    [
        new(3, "CurrentRoomAndMessageSchema", """
        ALTER TABLE rooms ADD COLUMN dhModulus TEXT NOT NULL DEFAULT '';
        ALTER TABLE rooms ADD COLUMN dhGenerator TEXT NOT NULL DEFAULT '';
        CREATE TABLE room_members (
            room TEXT NOT NULL REFERENCES rooms(id),
            login TEXT NOT NULL,
            position INTEGER NOT NULL CHECK(position IN (0, 1)),
            publicKey TEXT,
            PRIMARY KEY (room, login),
            UNIQUE (room, position)
        );

        CREATE TABLE messages (
            room TEXT NOT NULL REFERENCES rooms(id),
            sender TEXT NOT NULL,
            message_id TEXT NOT NULL,
            recipient TEXT NOT NULL,
            parts INTEGER NOT NULL CHECK(parts BETWEEN 0 AND 1048833),
            status TEXT NOT NULL CHECK(status IN ('queued','sent','delivered','cancelled')),
            created_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            updated_utc TEXT NOT NULL DEFAULT (strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            envelope TEXT NOT NULL DEFAULT '',
            PRIMARY KEY(room,sender,message_id)
        );
        CREATE TABLE message_fragments (
            room TEXT NOT NULL,
            sender TEXT NOT NULL,
            message_id TEXT NOT NULL,
            part INTEGER NOT NULL CHECK(part BETWEEN 0 AND 1048832),
            status TEXT NOT NULL CHECK(status IN ('queued','sent','delivered','cancelled')),
            payload TEXT,
            payload_hash TEXT NOT NULL,
            attempts INTEGER NOT NULL DEFAULT 0,
            retry_at INTEGER NOT NULL DEFAULT 0,
            PRIMARY KEY(room,sender,message_id,part),
            FOREIGN KEY(room,sender,message_id) REFERENCES messages(room,sender,message_id)
        );
        CREATE TABLE message_receipts (
            receipt TEXT PRIMARY KEY,
            room TEXT NOT NULL,
            sender TEXT NOT NULL,
            message_id TEXT NOT NULL,
            part INTEGER NOT NULL,
            recipient TEXT NOT NULL,
            broker_reply TEXT NOT NULL,
            acknowledged INTEGER NOT NULL DEFAULT 0 CHECK(acknowledged IN (0,1)),
            expires INTEGER NOT NULL,
            FOREIGN KEY(room,sender,message_id,part) REFERENCES message_fragments(room,sender,message_id,part)
        );

        INSERT INTO room_members(room,login,position,publicKey)
        SELECT id,a,0,publicA FROM rooms;
        INSERT INTO room_members(room,login,position,publicKey)
        SELECT id,b,1,publicB FROM rooms;
        DROP INDEX ix_contacts_b;
        DROP INDEX ix_rooms_active_a;
        DROP INDEX ix_rooms_active_b;
        """),
        ServerDhParameters.Definition with { Version = 4 },
    ];
}
