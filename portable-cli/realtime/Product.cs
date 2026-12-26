using RealtimeStack.Client;
using RealtimeStack.Contracts;
using System.Net;
using System.Net.Sockets;

internal static class Product
{
    internal const string Id = "realtime";
    internal static readonly Command[] Commands =
    [
        new("inspect", "envelope.json", "Validate a captured client envelope at its recorded timestamp", ["publish.json"], false),
        new("exchange", "envelope.json", "Send a test publish between two loopback clients through a temporary relay", ["publish.json"], true),
        new("connect", "endpoint", "Check a gateway WebSocket handshake with an authorized connection ticket",
            ["wss://realtime.example/realtimestack/ws"], true)
    ];

    internal static object Run(string command, string[] args)
    {
        if (command == "connect") return ConnectAsync(args[0], Token).GetAwaiter().GetResult();
        var envelope = Read<MessageEnvelope>(args[0]);
        var valid = ProtocolValidator.Validate(envelope, envelope.Timestamp);
        Require(valid.IsValid && envelope.Timestamp != default, "Check version, route, timestamp, correlation id and payload.");
        if (command == "inspect") return new { envelope.Type, envelope.Version, valid = true };
        Require(envelope.Type == ProtocolMessageTypes.Publish, "Use a publish envelope.");
        if (!Apply) return new { preview = true, loopbackOnly = true, temporaryClients = 2 };
        return Exchange(envelope).GetAwaiter().GetResult();
    }

    sealed class TicketProvider(string ticket) : IRealtimeStackAuthenticationProvider
    {
        public Task<RealtimeStackAuthenticationMaterial> GetAuthenticationAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new RealtimeStackAuthenticationMaterial(connectionTicket: ticket));
        }
    }

    static async Task<object> ConnectAsync(string value, CancellationToken ct)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint) || endpoint.Scheme != "wss" ||
            endpoint.UserInfo.Length > 0 || endpoint.Fragment.Length > 0 || endpoint.Query.Length > 0)
            throw new Problem("Use the trusted gateway wss endpoint without a ticket, query string or fragment.");

        if (!Apply) return new { endpoint = endpoint.AbsoluteUri, preview = true, consumesTicket = true };
        var ticket = Environment.GetEnvironmentVariable("REALTIMESTACK_TICKET");
        if (string.IsNullOrWhiteSpace(ticket) || ticket.Length > 2048 || ticket.Any(char.IsWhiteSpace))
            throw new Problem("Supply an authorized one-use connection ticket through REALTIMESTACK_TICKET.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        using var client = new RealtimeStackClient(new RealtimeStackClientOptions
        {
            Endpoint = endpoint, MaximumReconnectAttempts = 0
        }, new TicketProvider(ticket));
        Progress("checking gateway");
        try
        {
            await client.ConnectAsync(deadline.Token);
            await client.DisconnectAsync(deadline.Token);
        }
        catch (RealtimeStackClientException)
        {
            throw new Problem("Gateway rejected the connection or could not be reached. Confirm the endpoint and request a fresh ticket.");
        }
        return new { connected = true, disconnected = true };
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
