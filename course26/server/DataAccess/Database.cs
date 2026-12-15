using System.Text.Json.Nodes;
using Course26.ApplicationCore;
using Course26.Server.DataAccess.Migrations;
using Microsoft.Data.Sqlite;

namespace Course26.Server.DataAccess;

public sealed partial class Database : IChatStore, IDisposable
{
    readonly SqliteConnection connection;

    public Database(string directory)
        : this(directory, new SqliteMigrator()) { }

    public Database(string directory, IDatabaseMigrator migrator)
    {
        Directory.CreateDirectory(directory);
        connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "server.sqlite"),
                DefaultTimeout = 5,
            }.ToString()
        );
        try
        {
            connection.Open();
            Query("PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON;");
            migrator.Apply(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    List<JsonObject> Query(string sql, params string[] args)
    {
        using var command = connection.CreateCommand();
        // Named parameters, with all values bound separately from SQL.
        foreach (var (arg, i) in args.Select((a, i) => (a, i)))
        {
            int at = sql.IndexOf('?');
            sql = sql[..at] + "$p" + i + sql[(at + 1)..];
            command.Parameters.AddWithValue("$p" + i, arg);
        }
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<JsonObject>();
        while (reader.Read())
        {
            var row = new JsonObject();
            for (int i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] =
                    reader.IsDBNull(i) ? null
                    : reader.GetValue(i) is long n ? JsonValue.Create(n)
                    : JsonValue.Create(reader.GetString(i));
            rows.Add(row);
        }
        return rows;
    }

    public List<JsonObject> ActiveRooms() => Query("SELECT * FROM rooms WHERE closed=0");

    public List<JsonObject> FindUser(string login) =>
        Query("SELECT * FROM users WHERE login=?", login);

    public void AddUser(string login, string salt, string hash) =>
        Query("INSERT INTO users VALUES(?,?,?)", login, salt, hash);

    public List<JsonObject> RoomsForUser(string user) =>
        Query("SELECT r.* FROM rooms r JOIN room_members m ON m.room=r.id WHERE m.login=? AND r.closed=0", user);

    public List<JsonObject> ContactsForUser(string user) =>
        Query("SELECT * FROM contacts WHERE a=? OR b=?", user, user);

    public List<JsonObject> FindContact(string a, string b) =>
        Query("SELECT * FROM contacts WHERE a=? AND b=?", a, b);

    public void AddContact(string a, string b, string requester) =>
        Query("INSERT INTO contacts VALUES(?,?,?,'pending')", a, b, requester);

    public void AcceptContact(string a, string b) =>
        Query("UPDATE contacts SET status='accepted' WHERE a=? AND b=?", a, b);

    public void RemoveContact(string a, string b) =>
        Query("DELETE FROM contacts WHERE a=? AND b=?", a, b);

    public List<JsonObject> RoomsBetween(string a, string b) =>
        Query(
            "SELECT * FROM rooms WHERE closed=0 AND (SELECT count(*) FROM room_members WHERE room=rooms.id)=2 AND ((a=? AND b=?) OR (a=? AND b=?))",
            a,
            b,
            b,
            a
        );

    public void CloseRoom(string room) => Query("UPDATE rooms SET closed=1 WHERE id=?", room);

    public List<JsonObject> AcceptedContact(string a, string b) =>
        Query("SELECT * FROM contacts WHERE a=? AND b=? AND status='accepted'", a, b);

    public void CreateRoom(
        string room,
        string a,
        string b,
        string algorithm,
        string mode,
        string padding,
        string dhModulus = "",
        string dhGenerator = ""
    )
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b)
            throw new InvalidOperationException("Секретный чат требует двух разных участников");
        string[] members = [a, b];
        using var transaction = connection.BeginTransaction();
        Query("INSERT INTO rooms(id,a,b,algorithm,mode,padding,dhModulus,dhGenerator) VALUES(?,?,?,?,?,?,?,?)",
            room, members[0], members[1], algorithm, mode, padding, dhModulus, dhGenerator);
        for (int i = 0; i < members.Length; i++)
            Query("INSERT INTO room_members(room,login,position) VALUES(?,?,?)", room, members[i], i.ToString());
        transaction.Commit();
    }

    public List<RoomMember> Members(string room) =>
        Query("SELECT login,publicKey FROM room_members WHERE room=? ORDER BY position", room)
            .Select(r => ChatJson.Read<RoomMember>(r.ToJsonString())).ToList();

    public void SetMemberKey(string room, string user, string key)
    {
        using var transaction = connection.BeginTransaction();
        Query("UPDATE room_members SET publicKey=? WHERE room=? AND login=?", key, room, user);
        Query("UPDATE rooms SET publicA=? WHERE id=? AND a=?", key, room, user);
        Query("UPDATE rooms SET publicB=? WHERE id=? AND b=?", key, room, user);
        transaction.Commit();
    }

    public List<JsonObject> FindRoom(string room) => Query("SELECT * FROM rooms WHERE id=?", room);

    public void Dispose() => connection.Dispose();
}
