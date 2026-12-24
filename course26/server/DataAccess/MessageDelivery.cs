using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Course26.ApplicationCore;

namespace Course26.Server.DataAccess;

public sealed partial class Database : IMessageDeliveryStore
{
    static string Text(JsonObject row, string field) => row[field]!.GetValue<string>();
    static uint Count(JsonObject row, string field) => checked((uint)row[field]!.GetValue<long>());
    static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    static string PayloadHash(string payload) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));

    public MessageDeliveryState? Status(string room, string sender, string messageId)
    {
        var rows = Query("""
            SELECT m.message_id,m.status,m.parts,
                count(f.part) AS accepted,
                coalesce(sum(f.status IN ('sent','delivered')),0) AS sent,
                coalesce(sum(f.status='delivered'),0) AS delivered
            FROM messages m LEFT JOIN message_fragments f
                ON f.room=m.room AND f.sender=m.sender AND f.message_id=m.message_id
            WHERE m.room=? AND m.sender=? AND m.message_id=?
            GROUP BY m.room,m.sender,m.message_id
            """, room, sender, messageId);
        return rows.Count == 0 ? null : new(messageId, Text(rows[0], "status"),
            Count(rows[0], "parts"), Count(rows[0], "accepted"), Count(rows[0], "sent"), Count(rows[0], "delivered"));
    }

    public string Queue(EncryptedMessageFragment fragment, string recipient)
    {
        var e = fragment;
        if (e.V != 3 || string.IsNullOrEmpty(e.Recipient) || e.Recipient != recipient)
            throw new ChatException(ErrorCode.InvalidArgument, "Неверный формат или получатель блока");
        string payload = ChatJson.Write(e);
        string hash = PayloadHash(payload);
        string envelope = System.Text.Json.JsonSerializer.Serialize(new { e.V, e.Iv, e.Delta, e.Length });
        using var transaction = connection.BeginTransaction();
        Query("INSERT INTO messages(room,sender,message_id,recipient,parts,status,envelope) VALUES(?,?,?,?,?,'queued',?) ON CONFLICT DO NOTHING",
            e.Room, e.Sender, e.Id, recipient, Number(e.Parts), envelope);
        var message = Query("SELECT * FROM messages WHERE room=? AND sender=? AND message_id=?", e.Room, e.Sender, e.Id)[0];
        if (Text(message, "status") == "cancelled")
            throw new ChatException(ErrorCode.FailedPrecondition, "Передача отменена");
        if (Count(message, "parts") != e.Parts || Text(message, "recipient") != recipient || Text(message, "envelope") != envelope)
            throw new ChatException(ErrorCode.AlreadyExists, "message_id уже используется с другими параметрами");
        Query("""
            INSERT INTO message_fragments(room,sender,message_id,part,status,payload,payload_hash)
            VALUES(?,?,?,?,'queued',?,?) ON CONFLICT DO NOTHING
            """, e.Room, e.Sender, e.Id, Number(e.Part!.Value), payload, hash);
        var stored = Query("SELECT payload_hash FROM message_fragments WHERE room=? AND sender=? AND message_id=? AND part=?",
            e.Room, e.Sender, e.Id, Number(e.Part.Value))[0];
        if (Text(stored, "payload_hash") != hash)
            throw new ChatException(ErrorCode.AlreadyExists, "Фрагмент с этим message_id и part уже содержит другие данные");
        transaction.Commit();
        return Text(message, "status");
    }

    public string? FragmentStatus(string room, string sender, string messageId, uint part)
    {
        var rows = Query("""
            SELECT CASE WHEN m.status='cancelled' THEN 'cancelled' ELSE f.status END AS status
            FROM messages m LEFT JOIN message_fragments f
                ON f.room=m.room AND f.sender=m.sender AND f.message_id=m.message_id AND f.part=?
            WHERE m.room=? AND m.sender=? AND m.message_id=?
            """,
            Number(part), room, sender, messageId);
        return rows.Count == 0 || rows[0]["status"] == null ? null : Text(rows[0], "status");
    }

    public IReadOnlyList<OutgoingFragment> Due(long now, int limit) =>
        Query("""
            WITH pending AS (
                SELECT f.payload,m.recipient,f.attempts,f.retry_at,f.rowid AS sequence,
                    m.updated_utc,
                    row_number() OVER (
                        PARTITION BY f.room,f.sender,f.message_id ORDER BY f.retry_at,f.part
                    ) AS position
                FROM message_fragments f
                JOIN messages m USING(room,sender,message_id) JOIN rooms r ON r.id=m.room
                WHERE f.status='queued' AND m.status NOT IN ('cancelled','delivered')
                    AND r.closed=0 AND f.retry_at<=?
            )
            SELECT payload,recipient,attempts FROM pending
            ORDER BY position,updated_utc,retry_at,sequence LIMIT ?
            """, Number(now), Number(limit))
        .Select(row => new OutgoingFragment(ChatJson.Read<EncryptedMessageFragment>(Text(row, "payload")),
            Text(row, "recipient"), checked((int)Count(row, "attempts")))).ToList();

    void Refresh(string room, string sender, string messageId) => Query("""
        UPDATE messages SET status=CASE
            WHEN (SELECT count(*) FROM message_fragments f WHERE f.room=messages.room AND f.sender=messages.sender
                AND f.message_id=messages.message_id AND f.status='delivered')=parts THEN 'delivered'
            WHEN (SELECT count(*) FROM message_fragments f WHERE f.room=messages.room AND f.sender=messages.sender
                AND f.message_id=messages.message_id AND f.status IN ('sent','delivered'))=parts THEN 'sent'
            ELSE 'queued' END, updated_utc=strftime('%Y-%m-%dT%H:%M:%fZ','now')
        WHERE room=? AND sender=? AND message_id=? AND status!='cancelled'
        """, room, sender, messageId);

    public void Sent(EncryptedMessageFragment e, long retryAt)
    {
        using var transaction = connection.BeginTransaction();
        Query("UPDATE message_fragments SET status='sent',attempts=attempts+1,retry_at=? WHERE room=? AND sender=? AND message_id=? AND part=? AND status IN ('queued','sent')",
            Number(retryAt), e.Room, e.Sender, e.Id, Number(e.Part!.Value));
        Refresh(e.Room, e.Sender, e.Id);
        transaction.Commit();
    }

    public void Retry(EncryptedMessageFragment e, long retryAt) => Query(
        "UPDATE message_fragments SET attempts=attempts+1,retry_at=? WHERE room=? AND sender=? AND message_id=? AND part=? AND status IN ('queued','sent')",
        Number(retryAt), e.Room, e.Sender, e.Id, Number(e.Part!.Value));

    public void AddReceipt(string receipt, EncryptedMessageFragment e, string recipient, string reply, long expires) =>
        Query("INSERT INTO message_receipts(receipt,room,sender,message_id,part,recipient,broker_reply,expires) VALUES(?,?,?,?,?,?,?,?)",
            receipt, e.Room, e.Sender, e.Id, Number(e.Part!.Value), recipient, reply, Number(expires));

    public DeliveryReceipt? Receipt(string receipt)
    {
        var rows = Query("SELECT * FROM message_receipts WHERE receipt=?", receipt);
        if (rows.Count == 0) return null;
        var r = rows[0];
        return new(Text(r,"room"), Text(r,"sender"), Text(r,"message_id"), Count(r,"part"),
            Text(r,"recipient"), Text(r,"broker_reply"), Count(r,"acknowledged") == 1);
    }

    public void Acknowledge(string receipt)
    {
        using var transaction = connection.BeginTransaction();
        var r = Receipt(receipt) ?? throw new ChatException(ErrorCode.NotFound, "Квитанция не найдена");
        Query("UPDATE message_fragments SET status='delivered',payload=NULL WHERE room=? AND sender=? AND message_id=? AND part=? AND status!='cancelled'",
            r.Room, r.Sender, r.MessageId, Number(r.Part));
        Query("UPDATE message_receipts SET acknowledged=1 WHERE receipt=?", receipt);
        Refresh(r.Room, r.Sender, r.MessageId);
        transaction.Commit();
    }

    public void Cancel(string room, string sender, string messageId, string recipient)
    {
        using var transaction = connection.BeginTransaction();
        // A tombstone also protects a cancellation that arrives before the first fragment.
        Query("INSERT INTO messages(room,sender,message_id,recipient,parts,status) VALUES(?,?,?,?,0,'cancelled') ON CONFLICT DO NOTHING",
            room, sender, messageId, recipient);
        if (Status(room, sender, messageId)!.Status == "delivered")
            throw new ChatException(ErrorCode.FailedPrecondition, "Сообщение уже доставлено");
        Query("UPDATE messages SET status='cancelled',updated_utc=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE room=? AND sender=? AND message_id=?",
            room, sender, messageId);
        Query("UPDATE message_fragments SET status='cancelled',payload=NULL WHERE room=? AND sender=? AND message_id=? AND status!='delivered'",
            room, sender, messageId);
        transaction.Commit();
    }

    public void CancelRoom(string room)
    {
        using var transaction = connection.BeginTransaction();
        Query("UPDATE messages SET status='cancelled',updated_utc=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE room=? AND status!='delivered'", room);
        Query("UPDATE message_fragments SET status='cancelled',payload=NULL WHERE room=? AND status!='delivered'", room);
        transaction.Commit();
    }

    public IReadOnlyList<string> PendingBrokerAcks(int limit) =>
        Query("SELECT receipt FROM message_receipts WHERE acknowledged=1 AND broker_reply!='' LIMIT ?", Number(limit))
            .Select(row => Text(row, "receipt")).ToList();

    public void CompleteBrokerAck(string receipt) =>
        Query("UPDATE message_receipts SET broker_reply='' WHERE receipt=?", receipt);

    public void CleanReceipts(long now) => Query("DELETE FROM message_receipts WHERE expires<? AND (acknowledged=0 OR broker_reply='')", Number(now));
}
