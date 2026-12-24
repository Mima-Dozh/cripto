using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using static Course26.ApplicationCore.Validation;

namespace Course26.ApplicationCore;

public sealed class ChatApplication(
    IChatStore db,
    IMessageDeliveryStore delivery,
    IMessageBroker broker,
    ISessionStore sessions,
    IServerSecurity security,
    TimeProvider time,
    ILogger<ChatApplication> logger
) : IChatApplication
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);
    readonly SemaphoreSlim gate = new(1, 1);
    readonly SemaphoreSlim dispatchGate = new(1, 1);


    record Limit(int Count, long Until);

    readonly Dictionary<string, Dictionary<string, string>> connections = [];
    readonly Dictionary<string, Limit> limits = [];
    long UtcNow => time.GetUtcNow().ToUnixTimeSeconds();
    long Now => time.GetTimestamp() / time.TimestampFrequency;

    static string S(JsonObject row, string key) => row[key]?.GetValue<string>() ?? "";

    static Response Ok() => new() { Ok = true };

    async Task<string> Connection(string room, string user)
    {
        string token = connections.GetValueOrDefault(room)?.GetValueOrDefault(user) ?? "";
        if (token == "")
            return "";
        if (await sessions.GetUserAsync(token) == user)
            return token;
        Disconnect(token);
        return "";
    }

    void Disconnect(string token)
    {
        foreach (var c in connections.Values)
        foreach (var user in c.Where(p => p.Value == token).Select(p => p.Key).ToArray())
            c.Remove(user);
    }

    void Clean()
    {
        delivery.CleanReceipts(UtcNow);
        foreach (var key in limits.Where(p => p.Value.Until < Now).Select(p => p.Key).ToArray())
            limits.Remove(key);

    }

    public async Task<Response> Invoke(
        string route,
        Request request,
        string authorization,
        string ip,
        CancellationToken cancellation
    )
    {
        await gate.WaitAsync(cancellation);
        try
        {
            Clean();
            return await Run(route, request, authorization, ip, cancellation);
        }
        catch (ChatException)
        {
            throw;
        }
        catch (BrokerException e)
        {
            throw new ChatException(
                e.Code == 404 ? ErrorCode.NotFound : ErrorCode.Unavailable,
                e.Message
            );
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw new ChatException(ErrorCode.Cancelled, "Запрос отменён");
        }
        catch (Exception e)
        {
            logger.LogError(e, "{Method} failed", route);
            throw new ChatException(ErrorCode.Unavailable, "Сервис временно недоступен");
        }
        finally
        {
            gate.Release();
        }
    }

    static Response DeliveryResponse(MessageDeliveryState state) => new()
    {
        Ok = true, MessageId = state.MessageId, Status = state.Status, Parts = state.Parts,
        AcceptedParts = state.AcceptedParts, SentParts = state.SentParts, DeliveredParts = state.DeliveredParts,
    };

    async Task AcknowledgeBroker(string id)
    {
        var receipt = delivery.Receipt(id);
        if (receipt == null || receipt.Reply.Length == 0) return;
        // RoomClose marks the room closed only after the broker has removed its queues.
        var room = db.FindRoom(receipt.Room);
        if (room.Count != 0 && room[0]["closed"]!.GetValue<long>() != 0)
        {
            delivery.CompleteBrokerAck(id);
            return;
        }
        try
        {
            try { await broker.Ack(receipt.Reply); }
            catch (BrokerException e) when (e.Code == 404)
            {
                // Delivery tags cannot survive a consumer restart. Recover using durable identity,
                // without waiting for the recipient to reconnect or discarding its other messages.
                await broker.Discard(new(receipt.Room, receipt.Recipient, receipt.Sender,
                    receipt.MessageId, receipt.Part));
            }
            delivery.CompleteBrokerAck(id);
        }
        catch (BrokerException e)
        {
            logger.LogWarning("RabbitMQ ACK deferred: {Code}", e.Code);
        }
    }

    public async Task<bool> DispatchMessages(CancellationToken cancellation)
    {
        const int batchSize = 16;
        await dispatchGate.WaitAsync(cancellation);
        try
        {
            await gate.WaitAsync(cancellation);
            try
            {
                foreach (string receipt in delivery.PendingBrokerAcks(32))
                    await AcknowledgeBroker(receipt);
            }
            finally { gate.Release(); }
            IReadOnlyList<OutgoingFragment> batch;
            await gate.WaitAsync(cancellation);
            try { batch = delivery.Due(UtcNow, batchSize); }
            finally { gate.Release(); }
            int published = 0;
            foreach (var item in batch)
            {
                cancellation.ThrowIfCancellationRequested();
                await gate.WaitAsync(cancellation);
                try
                {
                    var state = delivery.FragmentStatus(item.Fragment.Room, item.Fragment.Sender,
                        item.Fragment.Id, item.Fragment.Part!.Value);
                    if (state is "delivered" or "cancelled") continue;
                }
                finally { gate.Release(); }
                bool sent = false;
                try
                {
                    // Broker I/O must not block API acceptance, cancellation or recipient ACKs.
                    await broker.Send(item.Fragment.Room, item.Recipient, item.Fragment);
                    sent = true;
                    published++;
                }
                catch (Exception e) when (e is BrokerException or ChatException)
                {
                    logger.LogWarning("Message delivery deferred ({ErrorType})", e.GetType().Name);
                }
                await gate.WaitAsync(CancellationToken.None);
                try
                {
                    // Conditional updates cannot resurrect a concurrently cancelled/ACKed fragment.
                    if (sent) delivery.Sent(item.Fragment, UtcNow + 60);
                    else delivery.Retry(item.Fragment, UtcNow + Math.Min(60, 1 << Math.Min(item.Attempts + 1, 6)));
                }
                finally { gate.Release(); }
            }
            // Drain a backlog without sleeping between batches; failures retain their retry delay.
            return batch.Count == batchSize && published > 0;
        }
        finally { dispatchGate.Release(); }
    }

    async Task<Response> Run(
        string route,
        Request q,
        string authorization,
        string ip,
        CancellationToken cancellation
    )
    {
        if (route is "Register" or "GetSalt" or "Login")
        {
            var limit = limits.GetValueOrDefault(ip) ?? new Limit(0, Now + 60);
            limits[ip] = limit = limit with { Count = limit.Count + 1 };
            Require(
                limit.Count <= 30,
                "Слишком много попыток, подождите минуту",
                ErrorCode.ResourceExhausted
            );
            LoginValid(q.Login);
            var rows = db.FindUser(q.Login);
            if (route == "GetSalt")
            {
                Require(rows.Count != 0, "Пользователь не найден", ErrorCode.NotFound);
                return new() { Salt = S(rows[0], "salt") };
            }
            Require(Matches(q.Hash, "[a-f0-9]{128}"), "Неверный хеш пароля");
            if (route == "Register")
            {
                Require(rows.Count == 0, "Логин занят", ErrorCode.AlreadyExists);
                Require(Matches(q.Salt, "[a-f0-9]{32}"), "Неверная соль пароля");
                db.AddUser(q.Login, q.Salt, q.Hash);
                return Ok();
            }
            Require(
                rows.Count != 0
                    && CryptographicOperations.FixedTimeEquals(
                        Encoding.ASCII.GetBytes(q.Hash),
                        Encoding.ASCII.GetBytes(S(rows[0], "password"))
                    ),
                "Неверный логин или пароль",
                ErrorCode.Unauthenticated
            );
            string value = security.RandomId(32);
            await sessions.CreateAsync(security.Digest(value), q.Login, SessionLifetime);
            return new() { Token = value, User = q.Login };
        }
        string token = authorization.StartsWith("Bearer ", StringComparison.Ordinal)
            ? security.Digest(authorization[7..])
            : "";
        string? sessionUser = await sessions.GetUserAsync(token);
        if (sessionUser == null)
            Disconnect(token);
        Require(sessionUser != null, "Требуется вход", ErrorCode.Unauthenticated);
        string user = sessionUser!;
        if (route == "Logout")
        {
            await sessions.RemoveAsync(token);
            Disconnect(token);
            return Ok();
        }
        if (route == "State")
        {
            var response = new Response { User = user };
            foreach (var contact in db.ContactsForUser(user))
                response.Contacts.Add(ChatJson.Read<Contact>(contact.ToJsonString()));
            foreach (var row in db.RoomsForUser(user))
            {
                var room = ChatJson.Read<Room>(row.ToJsonString());
                if (room.DhModulus.Length == 0)
                {
                    room.DhModulus = security.LegacyDhParameters.ModulusHex;
                    room.DhGenerator = security.LegacyDhParameters.GeneratorHex;
                }
                room.Members = db.Members(room.Id);
                foreach (var member in room.Members)
                    member.Connected = await Connection(room.Id, member.Login) != "";
                room.Connected = await Connection(room.Id, user) == token;
                room.PeerConnected = room.Members.Any(m => m.Login != user && m.Connected);
                response.Rooms.Add(room);
            }
            return response;
        }
        if (route is "ContactRequest" or "ContactAnswer" or "ContactRemove")
        {
            LoginValid(q.Login);
            string a = string.CompareOrdinal(user, q.Login) < 0 ? user : q.Login,
                b = a == user ? q.Login : user;
            var rows = db.FindContact(a, b);
            if (route == "ContactRequest")
            {
                Require(
                    q.Login != user && db.FindUser(q.Login).Count != 0,
                    "Пользователь не найден"
                );
                Require(
                    rows.Count == 0,
                    "Запрос или контакт уже существует",
                    ErrorCode.AlreadyExists
                );
                db.AddContact(a, b, user);
            }
            else if (route == "ContactAnswer")
            {
                Require(q.HasAccept, "Укажите решение");
                Require(
                    rows.Count != 0
                        && S(rows[0], "status") == "pending"
                        && S(rows[0], "requester") != user,
                    "Входящий запрос не найден",
                    ErrorCode.NotFound
                );
                if (q.Accept == true)
                    db.AcceptContact(a, b);
                else
                    db.RemoveContact(a, b);
            }
            else
            {
                foreach (var row in db.RoomsBetween(user, q.Login))
                {
                    string id = S(row, "id");
                    delivery.CancelRoom(id);
                    await broker.Remove(id);
                    db.CloseRoom(id);
                    connections.Remove(id);
                }
                db.RemoveContact(a, b);
            }
            return Ok();
        }
        if (route == "RoomCreate")
        {
            // Keep the old field readable so an older client cannot silently create
            // a different room when it submits multiple recipients.
            Require(q.Peers.Count <= 1
                && (q.Peers.Count == 0 || q.Peer.Length == 0 || q.Peer == q.Peers[0]),
                "Секретный чат рассчитан ровно на двух участников");
            string peer = q.Peers.Count == 1 ? q.Peers[0] : q.Peer;
            LoginValid(peer);
            Require(peer != user, "Выберите другого участника");
            string a = string.CompareOrdinal(user, peer) < 0 ? user : peer;
            string b = a == user ? peer : user;
            Require(db.AcceptedContact(a, b).Count != 0,
                "Можно создать чат только с контактом", ErrorCode.PermissionDenied);
            string[] members = [user, peer];
            Require(
                Matches(q.Algorithm, "MAGENTA|Twofish")
                    && Matches(q.Mode, "ECB|CBC|PCBC|CFB|OFB|CTR|RandomDelta")
                    && Matches(q.Padding, "Zeros|ANSI_X923|PKCS7|ISO10126"),
                "Неверные параметры чата"
            );
            string id = security.RandomId();
            await broker.Ensure(id, members);
            var parameters = security.NewDhParameters;
            db.CreateRoom(id, user, peer, q.Algorithm, q.Mode, q.Padding,
                parameters.ModulusHex, parameters.GeneratorHex);
            return new() { Id = id };
        }
        string rid = q.Room;
        var rooms = db.FindRoom(rid);
        var roomMembers = db.Members(rid);
        Require(
            rooms.Count != 0 && roomMembers.Any(m => m.Login == user),
            "Чат не найден",
            ErrorCode.NotFound
        );
        if (route == "RoomMessageStatus")
        {
            Require(Matches(q.MessageId, "[a-f0-9]{32}"), "Неверный message_id");
            var state = delivery.Status(rid, user, q.MessageId);
            Require(state != null, "Сообщение не найдено", ErrorCode.NotFound);
            return DeliveryResponse(state!);
        }
        var r = rooms[0];
        Require(r["closed"]!.GetValue<long>() == 0, "Чат закрыт", ErrorCode.FailedPrecondition);
        // Preserve old group records and allow their members to leave or close them.
        if (route is not ("RoomLeave" or "RoomClose"))
            Require(roomMembers.Count == 2,
                "Секретный чат рассчитан ровно на двух участников. Создайте новый чат",
                ErrorCode.FailedPrecondition);
        if (route == "GetParameters")
        {
            string modulus = S(r, "dhModulus"), generator = S(r, "dhGenerator");
            if (modulus.Length == 0)
            {
                modulus = security.LegacyDhParameters.ModulusHex;
                generator = security.LegacyDhParameters.GeneratorHex;
            }
            return new() { ModulusHex = modulus, GeneratorHex = generator };
        }
        if (route == "GetPeerKey")
        {
            var peer = roomMembers.Single(m => m.Login != user);
            return new() { User = peer.Login, PublicKey = peer.PublicKey };
        }
        if (route == "PublishKey")
        {
            string modulus = S(r, "dhModulus");
            if (modulus.Length == 0)
                modulus = security.LegacyDhParameters.ModulusHex;
            security.PublicValid(q.PublicKey, modulus);
            string existingKey = roomMembers.Single(m => m.Login == user).PublicKey;
            Require(
                string.IsNullOrEmpty(existingKey) || existingKey == q.PublicKey,
                "DH-ключ изменился. Создайте новый чат",
                ErrorCode.FailedPrecondition
            );
            db.SetMemberKey(rid, user, q.PublicKey);
            if (!connections.ContainsKey(rid))
                connections[rid] = [];
            connections[rid][user] = token;
            return Ok();
        }
        if (route == "RoomLeave")
        {
            if (q.Both)
                connections.Remove(rid);
            else if (connections.TryGetValue(rid, out var c))
                c.Remove(user);
            return Ok();
        }
        if (route == "RoomClose")
        {
            delivery.CancelRoom(rid);
            await broker.Remove(rid);
            db.CloseRoom(rid);
            connections.Remove(rid);
            return Ok();
        }
        if (route == "RoomAck")
        {
            var receipt = delivery.Receipt(q.Receipt);
            Require(receipt != null && receipt.Recipient == user && receipt.Room == rid,
                "Квитанция не найдена", ErrorCode.NotFound);
            if (receipt!.Acknowledged)
            {
                await AcknowledgeBroker(q.Receipt);
                return Ok();
            }
            Require(delivery.FragmentStatus(rid, receipt.Sender, receipt.MessageId, receipt.Part) != "cancelled",
                "Передача отменена", ErrorCode.FailedPrecondition);
            // The recipient saved the fragment before ACK. Persist that evidence BEFORE acknowledging RabbitMQ.
            delivery.Acknowledge(q.Receipt);
            await AcknowledgeBroker(q.Receipt);
            return Ok();
        }
        string peerLogin = roomMembers.Single(m => m.Login != user).Login;
        Require(
            await Connection(rid, user) == token,
            "Подключитесь к чату",
            ErrorCode.FailedPrecondition
        );
        if (route == "RoomSend")
        {
            Require(
                roomMembers.All(m => !string.IsNullOrEmpty(m.PublicKey)),
                "Ожидание обмена DH",
                ErrorCode.FailedPrecondition
            );
            Require(q.EncryptedFragment != null, "Неверный фрагмент");
            var e = q.EncryptedFragment!;
            Require(q.HasMessageDelta == (S(r, "mode") == "RandomDelta"),
                "Дельта обязательна только для режима RandomDelta");
            Require(
                e.V == 3
                    && e.Room == rid
                    && e.Sender == user
                    && Matches(e.Id, "[a-f0-9]{32}")
                    && e.HasPart
                    && e.Parts > 0 && e.Parts <= 1048833u
                    && e.Part < e.Parts
                    && e.Length >= 4 && e.Length <= 16781316u,
                "Неверный фрагмент"
            );
            string recipient = e.Recipient;
            Require(recipient == peerLogin, "Неверный получатель");
            Require(
                Matches(e.Iv, "[a-f0-9]{32}")
                    && Matches(e.Delta, "[a-f0-9]{32}")
                    && Matches(e.Tag, "[a-f0-9]{64}"),
                "Неверный IV, Delta или тег"
            );
            uint expectedParts = S(r, "padding") == "Zeros" ? (e.Length + 15) / 16 : e.Length / 16 + 1;
            Require(Matches(e.Cipher, "[a-f0-9]{32}") && e.Parts == expectedParts,
                "Блок должен содержать 16 байт; число блоков должно учитывать набивку");
            // Commit the encrypted payload before acknowledging acceptance to the sender.
            string status = delivery.Queue(e, recipient);
            return new() { Ok = true, MessageId = e.Id, Status = status };
        }
        if (route == "RoomCancel")
        {
            Require(Matches(q.Id, "[a-f0-9]{32}"), "Неверный message_id");
            delivery.Cancel(rid, user, q.Id, peerLogin);
            return Ok();
        }
        if (route == "RoomReceive")
        {
            // Release the state lock during long polling, and always reacquire it before unwinding.
            BrokerMessage message;
            gate.Release();
            try
            {
                message = await broker.Receive(rid, user);
            }
            finally
            {
                await gate.WaitAsync(CancellationToken.None);
            }
            if (message.Status is 404 or 408)
                return new();
            Require(message.Status == 200, "Брокер недоступен", ErrorCode.Unavailable);
            Clean();
            if (
                cancellation.IsCancellationRequested
                || await Connection(rid, user) != token
                || db.FindRoom(rid)[0]["closed"]!.GetValue<long>() != 0
            )
            {
                broker.Nack(message.Reply);
                throw new ChatException(ErrorCode.FailedPrecondition, "Подключение закрыто");
            }
            var encryptedFragment = ChatJson.Read<EncryptedMessageFragment>(Encoding.UTF8.GetString(message.Data));
            var fragmentStatus = delivery.FragmentStatus(rid, encryptedFragment.Sender,
                encryptedFragment.Id, encryptedFragment.Part!.Value);
            if (fragmentStatus is "delivered" or "cancelled")
            {
                // A duplicate or cancelled record must acknowledge the RabbitMQ delivery, not be redelivered forever.
                await broker.Ack(message.Reply);
                return new();
            }
            // Adopt messages queued by older releases as they are received.
            delivery.Queue(encryptedFragment, user);
            delivery.Sent(encryptedFragment, UtcNow + 60);
            string receipt = security.RandomId();
            delivery.AddReceipt(receipt, encryptedFragment, user, message.Reply, UtcNow + 86400);
            return new() { Message = encryptedFragment, Receipt = receipt };
        }
        throw new ChatException(ErrorCode.Unimplemented, "Метод не найден");
    }
}
