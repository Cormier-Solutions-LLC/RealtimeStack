using Microsoft.Extensions.Options;

namespace RealtimeStack.Gateway;

public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    public string ServiceName { get; set; } = "realtimestack-gateway";

    public int ShutdownDrainSeconds { get; set; } = 25;

    public bool DetailedHealthChecks { get; set; }

    public string Topology { get; set; } = "unspecified";
}

public sealed class RealtimeStackOptions
{
    public const string SectionName = "RealtimeStack";

    public string EndpointPath { get; set; } = "/realtimestack/ws";

    public string[] WebSocketSubProtocols { get; set; } = ["realtimestack.v1"];

    public string SessionCookieName { get; set; } = "realtimestack_session";

    public RealtimeStackSessionSource SessionSource { get; set; } = RealtimeStackSessionSource.Cookie;

    public string AspNetCoreSessionIdKey { get; set; } = "RealtimeStack.SessionId";

    public string[] AllowedOrigins { get; set; } = [];

    public int MaximumFrameBytes { get; set; } = 16 * 1024;

    public int MaximumMessageBytes { get; set; } = 64 * 1024;

    public int OutboundQueueCapacity { get; set; } = 128;
    public int MaximumConnections { get; set; } = 4_096;
    public int MaximumConnectionsPerIdentity { get; set; } = 64;

    public int MaximumSubscriptions { get; set; } = 64;

    public int MaximumTrackedCorrelations { get; set; } = 512;

    public int SlowConsumerStrikeLimit { get; set; } = 3;

    public int HeartbeatSeconds { get; set; } = 15;

    public int IdleTimeoutSeconds { get; set; } = 45;

    public int TicketLifetimeSeconds { get; set; } = 30;

    public string TicketEndpointPath { get; set; } = "/realtimestack/tickets";

    public string? AuthorizationPolicy { get; set; }

    public string[] DurableEventClasses { get; set; } = [];
}

public enum RealtimeStackSessionSource
{
    Cookie,
    AspNetCoreSession,
}

public sealed class ProxyOptions
{
    public const string SectionName = "Proxy";

    public string[] TrustedNetworks { get; set; } = [];
}

public sealed class DiagnosticsOptions
{
    public const string SectionName = "Diagnostics";

    public bool Enabled { get; set; }

    public bool ProductionEnabled { get; set; }

    public string BasePath { get; set; } = "/diagnostics/v1";

    public string AuthorizationPolicy { get; set; } = string.Empty;

    public string[] AllowedOrigins { get; set; } = [];

    public string[] AllowedNetworks { get; set; } = [];

    public string[] LogCategoryAllowlist { get; set; } = ["RealtimeStack"];

    public int MaximumDetailItems { get; set; } = 100;

    public int MaximumConcurrentRequests { get; set; } = 8;

    public int MaximumTailSessions { get; set; } = 4;

    public int TailBufferCapacity { get; set; } = 128;

    public int TailEventsPerSecond { get; set; } = 50;

    public int TailBytesPerSecond { get; set; } = 64 * 1024;

    public int MaximumTailDurationSeconds { get; set; } = 900;

    public int MinimumLogOverrideSeconds { get; set; } = 30;

    public int MaximumLogOverrideSeconds { get; set; } = 3600;

    public int AuditCapacity { get; set; } = 500;

    public int AuditRetentionDays { get; set; } = 30;

    /// <summary>Recent redacted log records kept in memory for the paged Logs view. Zero disables history.</summary>
    public int LogHistoryCapacity { get; set; } = 500;

    public string CoordinationChannel { get; set; } = "diagnostics:log-level";
}

public sealed class MetricsOptions
{
    public const string SectionName = "Metrics";

    public bool Enabled { get; set; } = true;

    public string Path { get; set; } = "/metrics";

    public string? AuthorizationPolicy { get; set; }

    public string[] AllowedNetworks { get; set; } = [];

    public bool OtlpEnabled { get; set; }
}

public sealed class DiagnosticsEnvironmentValidator(IHostEnvironment environment) : IValidateOptions<DiagnosticsOptions>
{
    public ValidateOptionsResult Validate(string? name, DiagnosticsOptions options)
    {
        if (options.Enabled && environment.IsProduction() && !options.ProductionEnabled)
        {
            return ValidateOptionsResult.Fail(
                "Diagnostics:ProductionEnabled must be explicitly true before diagnostics can run in Production.");
        }
        if (options.Enabled && environment.IsProduction() && options.AllowedNetworks.Length == 0)
        {
            return ValidateOptionsResult.Fail(
                "Diagnostics:AllowedNetworks must be explicitly configured when diagnostics run in Production.");
        }

        return ValidateOptionsResult.Success;
    }
}
