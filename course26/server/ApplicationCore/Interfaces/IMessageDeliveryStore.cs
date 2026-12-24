namespace Course26.ApplicationCore;

public sealed record MessageDeliveryState(
    string MessageId, string Status, uint Parts, uint AcceptedParts, uint SentParts, uint DeliveredParts);
public sealed record OutgoingFragment(EncryptedMessageFragment Fragment, string Recipient, int Attempts);
public sealed record DeliveryReceipt(
    string Room, string Sender, string MessageId, uint Part, string Recipient, string Reply, bool Acknowledged);

// Durable outbox and delivery evidence. All access is serialized by ChatApplication.
public interface IMessageDeliveryStore
{
    string Queue(EncryptedMessageFragment fragment, string recipient);
    MessageDeliveryState? Status(string room, string sender, string messageId);
    string? FragmentStatus(string room, string sender, string messageId, uint part);
    IReadOnlyList<OutgoingFragment> Due(long now, int limit);
    void Sent(EncryptedMessageFragment fragment, long retryAt);
    void Retry(EncryptedMessageFragment fragment, long retryAt);
    void AddReceipt(string receipt, EncryptedMessageFragment fragment, string recipient, string reply, long expires);
    DeliveryReceipt? Receipt(string receipt);
    void Acknowledge(string receipt);
    IReadOnlyList<string> PendingBrokerAcks(int limit);
    void CompleteBrokerAck(string receipt);
    void Cancel(string room, string sender, string messageId, string recipient);
    void CancelRoom(string room);
    void CleanReceipts(long now);
}
