using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Crypto4;
namespace Lab4;

public sealed record Hello(int Version, string Algorithm, string Public, string Nonce);
public sealed record Finished(string Tag);
public sealed record Ready(int Port, int Pid, int PrimeBits, string Generator);
public sealed record PeerResult(string Role, int Pid, string Algorithm, string KeyFingerprint, string MessageHash, string Message);

public sealed class PeerProtocol(IDiffieHellman dh, IEntropy entropy)
{
    public const int MaximumFrame = 1024 * 1024;
    public static async Task Send<T>(Stream stream, T message, CancellationToken cancellation)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message);
        if (payload.Length > MaximumFrame) throw new ArgumentException("Frame too large");
        byte[] header = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellation); await stream.WriteAsync(payload, cancellation);
    }
    public static async Task<T> Receive<T>(Stream stream, CancellationToken cancellation)
    {
        byte[] header = new byte[4]; await stream.ReadExactlyAsync(header, cancellation);
        int length = BinaryPrimitives.ReadInt32BigEndian(header);
        if (length < 1 || length > MaximumFrame) throw new ArgumentException("Invalid frame length");
        byte[] payload = new byte[length]; await stream.ReadExactlyAsync(payload, cancellation);
        return JsonSerializer.Deserialize<T>(payload) ?? throw new ArgumentException("Missing message");
    }
    Hello MakeHello(CipherSuite suite, DhParticipant participant) => new(1, suite.Name, Convert.ToHexString(dh.Group.Encode(participant.PublicValue)), Convert.ToHexString(entropy.Bytes(32)));
    void Validate(Hello hello, CipherSuite suite)
    {
        if (hello.Version != 1 || hello.Algorithm != suite.Name || hello.Nonce is null || hello.Nonce.Length != 64 || Convert.FromHexString(hello.Nonce).Length != 32)
            throw new ArgumentException("Invalid protocol version, algorithm or nonce");
        dh.Group.Decode(hello.Public);
    }
    static byte[] Transcript(Hello alice, Hello bob) => Encoding.UTF8.GetBytes(string.Join('\n', "lab4-v1", alice.Algorithm, alice.Public, alice.Nonce, bob.Public, bob.Nonce));
    static void CheckFinished(SecureChannel channel, Finished finished, string role, byte[] transcript)
    {
        if (!Sha256.Equal(channel.Finished(role, transcript), Convert.FromHexString(finished.Tag))) throw new ArgumentException("Key confirmation failed");
    }
    static PeerResult Result(string role, CipherSuite suite, SecureChannel channel, byte[] message) => new(role, Environment.ProcessId, suite.Name, channel.KeyFingerprint, Convert.ToHexString(Sha256.Hash(message)), Encoding.UTF8.GetString(message));

    public async Task<PeerResult> Listen(CipherSuite suite, int port, Action<Ready> ready, CancellationToken cancellation)
    {
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(1);
        var participant = dh.CreateParticipant();
        ready(new(((IPEndPoint)listener.LocalEndpoint).Port, Environment.ProcessId, (int)dh.Group.P.GetBitLength(), dh.Group.Generator.ToString()));
        using var socket = await listener.AcceptTcpClientAsync(cancellation);
        listener.Stop();
        using var stream = socket.GetStream();
        var alice = await Receive<Hello>(stream, cancellation); Validate(alice, suite);
        var bob = MakeHello(suite, participant); await Send(stream, bob, cancellation);
        byte[] transcript = Transcript(alice, bob);
        var channel = new SecureChannel(suite, participant.Agree(dh.Group.Decode(alice.Public)), transcript, entropy);
        await Send(stream, new Finished(Convert.ToHexString(channel.Finished("bob", transcript))), cancellation);
        CheckFinished(channel, await Receive<Finished>(stream, cancellation), "alice", transcript);
        var message = channel.Open(await Receive<EncryptedRecord>(stream, cancellation), "alice-to-bob");
        await Send(stream, channel.Seal([.. "ACK: "u8.ToArray(), .. message], "bob-to-alice"), cancellation);
        return Result("Bob", suite, channel, message);
    }
    public async Task<PeerResult> Connect(CipherSuite suite, int port, string text, CancellationToken cancellation)
    {
        byte[] message = Encoding.UTF8.GetBytes(text);
        if (message.Length > 65536) throw new ArgumentException("Message exceeds 64 KiB");
        var participant = dh.CreateParticipant();
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, port, cancellation);
        using var stream = socket.GetStream();
        var alice = MakeHello(suite, participant); await Send(stream, alice, cancellation);
        var bob = await Receive<Hello>(stream, cancellation); Validate(bob, suite);
        byte[] transcript = Transcript(alice, bob);
        var channel = new SecureChannel(suite, participant.Agree(dh.Group.Decode(bob.Public)), transcript, entropy);
        CheckFinished(channel, await Receive<Finished>(stream, cancellation), "bob", transcript);
        await Send(stream, new Finished(Convert.ToHexString(channel.Finished("alice", transcript))), cancellation);
        await Send(stream, channel.Seal(message, "alice-to-bob"), cancellation);
        var reply = channel.Open(await Receive<EncryptedRecord>(stream, cancellation), "bob-to-alice");
        if (!reply.SequenceEqual(new byte[] { 65, 67, 75, 58, 32 }.Concat(message))) throw new InvalidOperationException("Wrong encrypted acknowledgement");
        return Result("Alice", suite, channel, message);
    }
}
