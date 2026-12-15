namespace Course26.Server.DataAccess.Migrations;

internal static class InitialSchema
{
    public static readonly SqlMigration Definition = new(
        1,
        "InitialSchema",
        """
        CREATE TABLE users (
            login TEXT PRIMARY KEY,
            salt TEXT NOT NULL,
            password TEXT NOT NULL
        );
        CREATE TABLE contacts (
            a TEXT,
            b TEXT,
            requester TEXT,
            status TEXT,
            PRIMARY KEY (a, b)
        );
        CREATE TABLE rooms (
            id TEXT PRIMARY KEY,
            a TEXT,
            b TEXT,
            algorithm TEXT,
            mode TEXT,
            padding TEXT,
            closed INTEGER DEFAULT 0,
            publicA TEXT,
            publicB TEXT,
            dhModulus TEXT NOT NULL DEFAULT '',
            dhGenerator TEXT NOT NULL DEFAULT ''
        );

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
        """
    );
}
