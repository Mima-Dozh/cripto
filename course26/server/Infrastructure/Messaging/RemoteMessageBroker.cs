using System.Collections.Concurrent;
using System.Net.Http.Json;
using Course26.ApplicationCore;

namespace Course26.Infrastructure;

public sealed record BrokerWorkerRequest(
    string Room = "",
    string User = "",
    string Reply = "",
    EncryptedMessageFragment? Fragment = null,
    string[]? Members = null,
    DeliveredFragment? Delivered = null
);

public sealed record BrokerWorkerError(int Code, string Message, bool ApplicationError = false);

// Room membership comes from SQLite during API startup. Workers declare RabbitMQ queues lazily.
public sealed class RemoteMessageBroker : IMessageBroker, IDisposable
{
    readonly HttpClient writer;
    readonly HttpClient reader;
    readonly ConcurrentDictionary<string, string[]> rooms = new();

    public RemoteMessageBroker(string producerUrl, string consumerUrl)
    {
        writer = Client(producerUrl);
        reader = Client(consumerUrl);
    }

    static HttpClient Client(string url) => new()
    {
        BaseAddress = new Uri(url.TrimEnd('/') + "/"),
        Timeout = TimeSpan.FromSeconds(60),
    };

    public Task InitializeAsync() => Task.CompletedTask;

    public Task Ensure(string id, string a, string b) => Ensure(id, new[] { a, b });

    public Task Ensure(string id, IReadOnlyList<string> members)
    {
        rooms[id] = members.ToArray();
        return Task.CompletedTask;
    }

    BrokerWorkerRequest Request(string room, string user = "")
    {
        if (!rooms.TryGetValue(room, out var members))
            throw new BrokerException(404, "Чат не найден");
        return new(Room: room, User: user, Members: members);
    }

    static async Task<T> Call<T>(HttpClient client, string path, BrokerWorkerRequest request)
    {
        try
        {
            using var response = await client.PostAsJsonAsync(path, request);
            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadFromJsonAsync<BrokerWorkerError>();
                if (error?.ApplicationError == true)
                    throw new ChatException((ErrorCode)error.Code, error.Message);
                throw new BrokerException(error?.Code ?? 503, error?.Message ?? "RabbitMQ worker недоступен");
            }
            return await response.Content.ReadFromJsonAsync<T>()
                ?? throw new BrokerException(503, "Пустой ответ RabbitMQ worker");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            throw new BrokerException(503, "RabbitMQ worker недоступен");
        }
    }

    public async Task Send(string room, string user, EncryptedMessageFragment fragment) =>
        await Call<bool>(writer, "send", Request(room, user) with { Fragment = fragment });

    public Task<BrokerMessage> Receive(string room, string user) =>
        Call<BrokerMessage>(reader, "receive", Request(room, user));

    public async Task Ack(string reply) =>
        await Call<bool>(reader, "ack", new(Reply: reply));

    public async Task Discard(DeliveredFragment fragment) =>
        await Call<bool>(reader, "discard", Request(fragment.Room, fragment.Recipient) with { Delivered = fragment });

    public void Nack(string reply) =>
        Call<bool>(reader, "nack", new(Reply: reply)).GetAwaiter().GetResult();

    public async Task Remove(string room)
    {
        // Stop outstanding reads before deleting the queues. A failed operation can be retried.
        await Call<bool>(reader, "remove", Request(room));
        await Call<bool>(writer, "remove", Request(room));
        rooms.TryRemove(room, out _);
    }

    public void Dispose()
    {
        writer.Dispose();
        reader.Dispose();
    }
}
