using RealtimeStack.Contracts;
using System.Net;
using System.Net.Sockets;

internal static class Product
{
    internal const string Id = "realtime";
    internal static readonly Command[] Commands =
    [
        new("inspect", "envelope.json", "Validate a captured client envelope at its recorded timestamp", ["publish.json"], false),
        new("exchange", "envelope.json", "Send a test publish between two loopback clients through a temporary relay", ["publish.json"], true)
    ];

    internal static object Run(string command, string[] args)
    {
        var envelope = Read<MessageEnvelope>(args[0]);
        var valid = ProtocolValidator.Validate(envelope, envelope.Timestamp);
        Require(valid.IsValid && envelope.Timestamp != default, "Check version, route, timestamp, correlation id and payload.");
        if (command == "inspect") return new { envelope.Type, envelope.Version, valid = true };
        Require(envelope.Type == ProtocolMessageTypes.Publish, "Use a publish envelope.");
        if (!Apply) return new { preview = true, loopbackOnly = true, temporaryClients = 2 };
        return Exchange(envelope).GetAwaiter().GetResult();
    }

    static async Task<object> Exchange(MessageEnvelope message)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        var ct = deadline.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;
        using var sender = new TcpClient(AddressFamily.InterNetwork);
        using var receiver = new TcpClient(AddressFamily.InterNetwork);
        await sender.ConnectAsync(endpoint, ct).ConfigureAwait(false);
        using var upstream = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
        await receiver.ConnectAsync(endpoint, ct).ConfigureAwait(false);
        using var downstream = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
        listener.Stop();
        Require(upstream.Client.RemoteEndPoint!.Equals(sender.Client.LocalEndPoint) &&
            downstream.Client.RemoteEndPoint!.Equals(receiver.Client.LocalEndPoint), "Unexpected connection. Retry.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Web);
        Require(bytes.Length <= 16384, "Use a test message up to 16 KiB.");
        byte[] buffer = new byte[bytes.Length];
        await sender.GetStream().WriteAsync(bytes, ct).ConfigureAwait(false);
        await upstream.GetStream().ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
        Progress("relaying");
        await downstream.GetStream().WriteAsync(buffer, ct).ConfigureAwait(false);
        await receiver.GetStream().ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
        Require(buffer.SequenceEqual(bytes), "Message mismatch.");
        return new { delivered = true, bytes = bytes.Length };
    }
}
