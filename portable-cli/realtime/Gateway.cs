using RealtimeStack.Client;
using RealtimeStack.Contracts;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;

internal static partial class Product
{
    const string Example = "wss://realtime.example/realtimestack/ws";
    const string Topic = "topics/fixture";

    sealed class Tickets(string first, string? second) : IRealtimeStackAuthenticationProvider
    {
        int requests;
        public bool Refreshed => Volatile.Read(ref requests) == 2;

        public Task<RealtimeStackAuthenticationMaterial> GetAuthenticationAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ticket = Interlocked.Increment(ref requests) switch
            {
                1 => first,
                2 when second != null => second,
                _ => throw new RealtimeStackClientException("No fresh ticket available.")
            };
            return Task.FromResult(new RealtimeStackAuthenticationMaterial(connectionTicket: ticket));
        }
    }

    static string Ticket(string key)
    {
        var ticket = Environment.GetEnvironmentVariable(key);
        if (string.IsNullOrWhiteSpace(ticket) || ticket.Length > 2048 || ticket.Any(char.IsWhiteSpace))
            throw new Problem($"Supply an authorized one-use connection ticket through {key}.");
        return ticket;
    }

    static async Task<object> GatewayAsync(string command, string[] args, CancellationToken cancellationToken)
    {
        var health = command == "health";
        var reconnect = command == "reconnect";
        var scheme = health ? "https" : "wss";
        if (!Uri.TryCreate(args[0], UriKind.Absolute, out var endpoint) || endpoint.Scheme != scheme ||
            endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
            throw new Problem($"Use the trusted {scheme} endpoint without user information, query or fragment.");
        RealtimeStackRoute route = default;
        if (args.Length > 1 && !RealtimeStackRoute.TryParse(args[1], out route))
            throw new Problem("Use a canonical topic or user topic route.");
        if (!Apply) return new
        {
            preview = true, endpoint = endpoint.AbsoluteUri, consumesTicket = !health,
            tickets = health ? 0 : reconnect ? 2 : 1, publishesMarker = command is "publish" or "smoke",
            userScoped = route.IsUserScoped
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(reconnect ? 25 : 12));
        var ct = deadline.Token;
        try
        {
            if (health) return await HealthAsync(endpoint, ct);
            var first = Ticket("REALTIMESTACK_TICKET");
            var second = reconnect ? Ticket("REALTIMESTACK_NEXT_TICKET") : null;
            Require(first != second, "Reconnect requires a separate, unused ticket.");
            var tickets = new Tickets(first, second);
            using var client = new RealtimeStackClient(new RealtimeStackClientOptions
            {
                Endpoint = endpoint, MaximumReconnectAttempts = reconnect ? 1 : 0
            }, tickets);
            Progress("checking gateway");
            await client.ConnectAsync(ct);
            object result = command == "connect"
                ? new { connected = true, disconnected = true }
                : await CheckRouteAsync(client, tickets, command, route, ct);
            await client.DisconnectAsync(ct);
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Problem("Gateway check timed out. Delivery is unconfirmed. Check the gateway before retrying.");
        }
        catch (Exception ex) when (ex is RealtimeStackClientException or ChannelClosedException or HttpRequestException or JsonException or NotSupportedException)
        {
            throw new Problem("The gateway check failed. Confirm the endpoint, permissions and service availability. Use fresh tickets before retrying.");
        }
    }

    static async Task<object> CheckRouteAsync(RealtimeStackClient client, Tickets tickets, string command,
        RealtimeStackRoute route, CancellationToken ct)
    {
        var subscription = Guid.NewGuid().ToString("N");
        var marker = Guid.NewGuid().ToString("N");
        var publish = command is "publish" or "smoke";
        if (command != "publish")
        {
            await client.SubscribeAsync(route, subscription, ct);
            // An event can race the acknowledgment once the server activates the subscription.
            bool earlyEvent = false;
            ServerMessageEnvelope ack;
            do
            {
                ack = await NextAsync(client, route, ct);
                earlyEvent |= ack.Type == ProtocolMessageTypes.Event;
            } while (ack.Type == ProtocolMessageTypes.Event);
            Require(ack.Type == ProtocolMessageTypes.Acknowledge && ack.CorrelationId == subscription && !tickets.Refreshed,
                "Initial subscription was not confirmed.");
            Progress("subscribed");
            if (earlyEvent && command == "subscribe") return new { subscribed = true, received = true };
        }
        if (publish)
            await client.PublishAsync(route, JsonSerializer.SerializeToElement(new { probe = marker }), marker, ct);

        bool acknowledged = false, delivered = false;
        while (true)
        {
            var reply = await NextAsync(client, route, ct);
            if (command == "reconnect")
            {
                if (tickets.Refreshed && reply.Type == ProtocolMessageTypes.Acknowledge && reply.CorrelationId != subscription)
                    return new { reconnected = true, subscriptionRestored = true };
                continue;
            }
            if (command == "subscribe" && reply.Type == ProtocolMessageTypes.Event)
                return new { subscribed = true, received = true };
            if (!publish || reply.CorrelationId != marker) continue;
            if (reply.Type == ProtocolMessageTypes.Acknowledge) acknowledged = true;
            if (reply.Type == ProtocolMessageTypes.Event && reply.Payload is { ValueKind: JsonValueKind.Object } payload &&
                payload.TryGetProperty("probe", out var probe) && probe.ValueKind == JsonValueKind.String && probe.GetString() == marker)
                delivered = true;
            if (acknowledged && (command == "publish" || delivered))
                return new { acknowledged, deliveryChecked = command == "smoke", delivered };
        }
    }

    static async Task<ServerMessageEnvelope> NextAsync(RealtimeStackClient client, RealtimeStackRoute route, CancellationToken ct)
    {
        var reply = await client.ReceiveAsync(ct);
        if (reply.Type == ProtocolMessageTypes.Error)
            throw new Problem(reply.Error?.Code == ProtocolErrorCodes.Unauthorized
                ? "The gateway denied this route." : "The gateway rejected the operation.");
        Require(reply.Route == route.Value, "Unexpected gateway route.");
        return reply;
    }

    static async Task<object> HealthAsync(Uri endpoint, CancellationToken ct)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = new Uri(endpoint.AbsoluteUri.TrimEnd('/') + "/"),
            MaxResponseContentBufferSize = 65536
        };
        async Task<HealthStatusResponse> ReadProbeAsync(string name)
        {
            using var response = await http.GetAsync("health/" + name, ct);
            Require(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.ServiceUnavailable, "Unexpected status from health endpoint.");
            var probe = await response.Content.ReadFromJsonAsync(RealtimeStackJsonSerializerContext.Default.HealthStatusResponse, ct);
            if (probe == null || probe.Timestamp == default || !Version.TryParse(probe.Version, out _) ||
                probe.Status is not ("healthy" or "unavailable" or "starting" or "setup-required") ||
                (probe.Status == "healthy") != response.IsSuccessStatusCode)
                throw new Problem("Unexpected gateway health response.");
            return probe;
        }
        var startup = await ReadProbeAsync("startup");
        var live = await ReadProbeAsync("live");
        var ready = await ReadProbeAsync("ready");
        var state = ready.Checks?.GetValueOrDefault("draining");
        return new
        {
            startup = startup.Status, live = live.Status, ready = ready.Status, ready.Version,
            draining = state switch { "draining" => true, "accepting-traffic" => false, _ => (bool?)null }
        };
    }
}
