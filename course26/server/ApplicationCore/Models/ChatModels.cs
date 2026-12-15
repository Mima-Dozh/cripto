using System.Text.Json.Serialization;

namespace Course26.ApplicationCore;

public sealed class EncryptedMessageFragment
{
    public string Recipient { get; set; } = "";
    public uint V { get; set; }
    public string Room { get; set; } = "";
    public string Sender { get; set; } = "";
    public string Id { get; set; } = "";
    public uint? Part { get; set; }

    [JsonIgnore]
    public bool HasPart => Part.HasValue;
    public uint Parts { get; set; }
    public string Iv { get; set; } = "";
    public string Delta { get; set; } = "";
    public uint Length { get; set; }
    public string Cipher { get; set; } = "";
    public string Tag { get; set; } = "";
}

public sealed class Contact
{
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public string Requester { get; set; } = "";
    public string Status { get; set; } = "";
}

public sealed class RoomMember
{
    public string Login { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public bool Connected { get; set; }
}

public sealed class Room
{
    public string Id { get; set; } = "";
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public List<RoomMember> Members { get; set; } = [];
    public string Algorithm { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Padding { get; set; } = "";
    public uint Closed { get; set; }
    public string PublicA { get; set; } = "";
    public string PublicB { get; set; } = "";
    public bool Connected { get; set; }
    public bool PeerConnected { get; set; }
    public string DhModulus { get; set; } = "";
    public string DhGenerator { get; set; } = "";
}

public sealed class Request
{
    public string MessageId { get; set; } = "";
    public string Login { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Salt { get; set; } = "";
    public bool? Accept { get; set; }

    [JsonIgnore]
    public bool HasAccept => Accept.HasValue;
    public string Peer { get; set; } = "";
    public List<string> Peers { get; set; } = [];
    public string Algorithm { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Padding { get; set; } = "";
    public string Room { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public bool Both { get; set; }
    public EncryptedMessageFragment? EncryptedFragment { get; set; }
    public bool HasMessageDelta { get; set; }
    public string Id { get; set; } = "";
    public string Receipt { get; set; } = "";
}

public sealed class Response
{
    public string MessageId { get; set; } = "";
    public string Status { get; set; } = "";
    public uint Parts { get; set; }
    public uint AcceptedParts { get; set; }
    public uint SentParts { get; set; }
    public uint DeliveredParts { get; set; }
    public string ModulusHex { get; set; } = "";
    public string GeneratorHex { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string Salt { get; set; } = "";
    public bool Ok { get; set; }
    public string Token { get; set; } = "";
    public string User { get; set; } = "";
    public List<Contact> Contacts { get; set; } = [];
    public List<Room> Rooms { get; set; } = [];
    public string Id { get; set; } = "";
    public EncryptedMessageFragment? Message { get; set; }
    public string Receipt { get; set; } = "";
}
