namespace Course26.ApplicationCore;

public sealed record BrokerMessage(byte[] Data, string Reply, int Status);
public sealed record DeliveredFragment(string Room, string Recipient, string Sender, string MessageId, uint Part);

public interface IMessageBroker
{
    Task InitializeAsync();
    Task Ensure(string id, IReadOnlyList<string> members);
    Task Ensure(string id, string a, string b) => Ensure(id, new[] { a, b });
    Task Remove(string id);
    Task Send(string room, string user, EncryptedMessageFragment encryptedFragment);
    Task<BrokerMessage> Receive(string room, string user);
    Task Ack(string reply);
    Task Discard(DeliveredFragment fragment);
    void Nack(string reply);
}
