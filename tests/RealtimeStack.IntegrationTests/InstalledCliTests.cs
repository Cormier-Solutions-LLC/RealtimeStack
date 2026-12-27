using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RealtimeStack.Client;
using RealtimeStack.Contracts;
using RealtimeStack.Gateway;
using RealtimeStack.Redis;

namespace RealtimeStack.IntegrationTests;

public sealed class InstalledCliTests
{
    private sealed class InstalledToolFactAttribute : FactAttribute
    {
        public InstalledToolFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("REALTIME_TEST_TOOL")))
                Skip = "Requires the installed tool, disposable loopback Redis and fixture TLS certificate.";
        }
    }

    private sealed class Authentication(string ticket) : IRealtimeStackAuthenticationProvider
    {
        public Task<RealtimeStackAuthenticationMaterial> GetAuthenticationAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new RealtimeStackAuthenticationMaterial(connectionTicket: ticket));
        }
    }

    [InstalledToolFact]
    public async Task InstalledToolSharesDeliveryDenialReplayAndDrainWithTheGateway()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var ct = deadline.Token;
        using var certificate = X509Certificate2.CreateFromPemFile(
            Environment.GetEnvironmentVariable("SSL_CERT_FILE")!,
            Environment.GetEnvironmentVariable("REALTIME_TEST_KEY"));
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Redis:Endpoint", "127.0.0.1:6379");
            builder.UseSetting("Redis:InstancePrefix", $"fixture-{Guid.NewGuid():N}");
            builder.UseSetting("Redis:RequiredForReadiness", "true");
            builder.UseSetting("Gateway:DetailedHealthChecks", "true");
        });
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));
        var services = factory.Services;
        var address = services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        var endpoint = new UriBuilder(address) { Scheme = "wss", Path = "/realtimestack/ws" }.Uri;
        var store = services.GetRequiredService<IConnectionTicketStore>();
        var registry = services.GetRequiredService<RealtimeStackConnectionRegistry>();
        var state = services.GetRequiredService<GatewayState>();
        const string route = "topics/fixture";
        const string denied = "topics/other";
        var identity = new RealtimeStackIdentity("fixture", "reader", ["fixture"], DateTimeOffset.UtcNow.AddMinutes(2));
        ValueTask<string> TicketAsync() => store.IssueAsync(identity, endpoint.Authority, TimeSpan.FromSeconds(45), ct);

        async Task<JsonElement> RunAsync(string command, string? topic = null, int exit = 0, bool invalid = false)
        {
            var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("REALTIME_TEST_TOOL")!)
            {
                RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
            };
            start.ArgumentList.Add(command);
            start.ArgumentList.Add(command == "health" ? address : endpoint.AbsoluteUri);
            if (topic != null) start.ArgumentList.Add(topic);
            foreach (var option in new[] { "--apply", "--json", "--non-interactive" }) start.ArgumentList.Add(option);
            start.Environment.Remove("REALTIME_TEST_KEY");
            start.Environment.Remove("REALTIMESTACK_NEXT_TICKET");
            start.Environment.Remove("REALTIMESTACK_TICKET");
            if (command != "health")
                start.Environment["REALTIMESTACK_TICKET"] = invalid ? "invalid-fixture" : await TicketAsync();
            if (command == "reconnect") start.Environment["REALTIMESTACK_NEXT_TICKET"] = await TicketAsync();
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            async Task<string> ReadProgressAsync()
            {
                var lines = new List<string>();
                while (await process.StandardError.ReadLineAsync(ct) is { } line)
                {
                    lines.Add(line);
                    if (command != "reconnect") continue;
                    using var progress = JsonDocument.Parse(line);
                    if (progress.RootElement.GetProperty("stage").GetString() == "subscribed")
                        await registry.NotifyServiceRestartAsync();
                }
                return string.Join(Environment.NewLine, lines);
            }
            var stderr = ReadProgressAsync();
            try { await process.WaitForExitAsync(ct); }
            finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            var output = await stdout;
            var streams = output + await stderr;
            foreach (var key in new[] { "REALTIMESTACK_TICKET", "REALTIMESTACK_NEXT_TICKET" })
                if (start.Environment.TryGetValue(key, out var value))
                    Assert.False(streams.Contains(value!, StringComparison.Ordinal));
            Assert.DoesNotContain("fixture-content", streams, StringComparison.Ordinal);
            Assert.True(process.ExitCode == exit, $"{command} returned {process.ExitCode}");
            using var json = JsonDocument.Parse(output);
            return json.RootElement.GetProperty(exit == 0 ? "result" : "error").Clone();
        }

        async Task WaitForSubscriptionsAsync(int count)
        {
            while (registry.GetAggregateSnapshot().Subscriptions != count) await Task.Delay(25, ct);
        }

        while (!await state.IsReadyAsync(ct)) await Task.Delay(25, ct);
        var healthy = await RunAsync("health");
        Assert.Equal("healthy", healthy.GetProperty("ready").GetString());
        Assert.False(healthy.GetProperty("draining").GetBoolean());
        await RunAsync("connect", invalid: true, exit: 3);
        await RunAsync("connect");
        await RunAsync("smoke", denied, exit: 3);
        Assert.True((await RunAsync("smoke", route)).GetProperty("delivered").GetBoolean());

        using var sdk = new RealtimeStackClient(new RealtimeStackClientOptions
        {
            Endpoint = endpoint, MaximumReconnectAttempts = 0
        }, new Authentication(await TicketAsync()));
        await sdk.ConnectAsync(ct);
        await sdk.SubscribeAsync(denied, "denied", ct);
        Assert.Equal(ProtocolErrorCodes.Unauthorized, (await sdk.ReceiveAsync(ct)).Error?.Code);
        await sdk.SubscribeAsync(route, "listen", ct);
        Assert.Equal(ProtocolMessageTypes.Acknowledge, (await sdk.ReceiveAsync(ct)).Type);
        Assert.True((await RunAsync("publish", route)).GetProperty("acknowledged").GetBoolean());
        var received = await sdk.ReceiveAsync(ct);
        Assert.Equal(ProtocolMessageTypes.Event, received.Type);
        Assert.Equal(route, received.Route);
        Assert.Equal(received.CorrelationId, received.Payload!.Value.GetProperty("probe").GetString());
        var subscriber = RunAsync("subscribe", route);
        await WaitForSubscriptionsAsync(2);
        await sdk.PublishAsync(route, JsonSerializer.SerializeToElement("fixture-content"), "from-sdk", ct);
        Assert.True((await subscriber).GetProperty("received").GetBoolean());
        await sdk.DisconnectAsync(ct);
        await WaitForSubscriptionsAsync(0);
        Assert.True((await RunAsync("reconnect", route)).GetProperty("subscriptionRestored").GetBoolean());
        state.BeginDrain();
        var drain = await RunAsync("health");
        Assert.Equal("unavailable", drain.GetProperty("ready").GetString());
        Assert.True(drain.GetProperty("draining").GetBoolean());
    }
}
