using RealtimeStack.Plugins.Logging;
using System.Runtime.CompilerServices;
using RealtimeStack.Contracts;
using RealtimeStack.Gateway;
using RealtimeStack.Redis;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.ResponseCompression;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace RealtimeStack.AspNetCore;

public static class RealtimeStackGatewayHostingExtensions
{
    internal const string DiagnosticsCorsPolicy = "RealtimeStack.DiagnosticsOrigins";
    private const string HostingDiagnosticsCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";
    private static readonly ConditionalWeakTable<IEndpointRouteBuilder, object> MappedEndpoints = new();

    public static IServiceCollection AddRealtimeStackGateway(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<RealtimeStackOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddRealtimeStackLogging();
        services.AddOptions<GatewayOptions>()
            .Bind(configuration.GetSection(GatewayOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ServiceName) && options.ServiceName.Length <= 128,
                "Gateway:ServiceName is required and must not exceed 128 characters.")
            .Validate(options => options.ShutdownDrainSeconds is >= 1 and <= 300,
                "Gateway:ShutdownDrainSeconds must be between 1 and 300.")
            .Validate(options => options.Topology is "ha" or "non-ha" or "unspecified",
                "Gateway:Topology must be 'ha', 'non-ha', or 'unspecified'.")
            .ValidateOnStart();

        services.AddOptions<RedisOptions>()
            .Bind(configuration.GetSection(RedisOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Endpoint), "Redis:Endpoint is required.")
            .Validate(options => string.IsNullOrWhiteSpace(options.User) == string.IsNullOrWhiteSpace(options.Password),
                "Redis:User and Redis:Password must be supplied together.")
            .Validate(options => string.IsNullOrWhiteSpace(options.SentinelServiceName) || !options.Ssl,
                "Redis Sentinel discovery and direct TLS cannot be enabled together.")
            .Validate(options => string.IsNullOrWhiteSpace(options.SentinelServiceName) || !string.IsNullOrWhiteSpace(options.SentinelPassword),
                "Redis:SentinelPassword is required when Sentinel discovery is enabled.")
            .Validate(options => !string.IsNullOrWhiteSpace(options.InstancePrefix), "Redis:InstancePrefix is required.")
            .Validate(options => options.ConnectRetryCount is >= 1 and <= 20, "Redis:ConnectRetryCount must be between 1 and 20.")
            .Validate(options => options.PubSubQueueCapacity is >= 1 and <= 4_096, "Redis:PubSubQueueCapacity must be between 1 and 4096.")
            .Validate(options => options.StreamMaxLength is >= 100 and <= 1_000_000, "Redis:StreamMaxLength must be between 100 and 1000000.")
            .Validate(options => options.StreamReadCount is >= 1 and <= 1_000, "Redis:StreamReadCount must be between 1 and 1000.")
            .Validate(options => options.StreamClaimIdleMilliseconds is >= 1 and <= 3_600_000, "Redis:StreamClaimIdleMilliseconds must be between 1 and 3600000.")
            .Validate(options => options.StreamIdempotencyTtlSeconds is >= 60 and <= 2_592_000, "Redis:StreamIdempotencyTtlSeconds must be between 60 and 2592000.")
            .Validate(options => options.StreamPoisonMaxLength is >= 10 and <= 100_000, "Redis:StreamPoisonMaxLength must be between 10 and 100000.")
            .ValidateOnStart();

        services.AddOptions<ProxyOptions>()
            .Bind(configuration.GetSection(ProxyOptions.SectionName))
            .Validate(options => options.TrustedNetworks.All(network => System.Net.IPNetwork.TryParse(network, out _)),
                "Proxy:TrustedNetworks must contain valid CIDR ranges.")
            .ValidateOnStart();

        services.AddOptions<DiagnosticsOptions>()
            .Bind(configuration.GetSection(DiagnosticsOptions.SectionName))
            .Validate(options => !options.Enabled || IsValidRoute(options.BasePath),
                "Diagnostics:BasePath must be an absolute route without query or fragment.")
            .Validate(options => !options.Enabled || !DiagnosticsRouteCollidesWithRealtimeStack(options.BasePath, configuration),
                "Diagnostics routes must not collide with the configured realtimestack or ticket endpoint.")
            .Validate(options => !options.Enabled || !string.IsNullOrWhiteSpace(options.AuthorizationPolicy),
                "Diagnostics:AuthorizationPolicy is required when diagnostics are enabled.")
            .Validate(options => !options.Enabled ||
                    !configuration.GetValue<bool>($"{MetricsOptions.SectionName}:Enabled") ||
                    !string.Equals(
                        options.AuthorizationPolicy,
                        configuration[$"{MetricsOptions.SectionName}:AuthorizationPolicy"],
                        StringComparison.OrdinalIgnoreCase),
                "Diagnostics and protected metrics require distinct authorization policies.")
            .Validate(options => options.AllowedOrigins.All(IsAbsoluteOrigin),
                "Diagnostics:AllowedOrigins must contain HTTP or HTTPS origins without paths, queries, or fragments.")
            .Validate(options => options.AllowedNetworks.All(network => System.Net.IPNetwork.TryParse(network, out _)),
                "Diagnostics:AllowedNetworks must contain valid CIDR ranges.")
            .Validate(options => options.LogCategoryAllowlist.Length > 0 && options.LogCategoryAllowlist.All(category =>
                    !string.IsNullOrWhiteSpace(category) && category.Length <= 128),
                "Diagnostics:LogCategoryAllowlist must contain bounded category prefixes.")
            .Validate(options => options.MaximumDetailItems is >= 1 and <= 1000,
                "Diagnostics:MaximumDetailItems must be between 1 and 1000.")
            .Validate(options => options.MaximumConcurrentRequests is >= 1 and <= 100,
                "Diagnostics:MaximumConcurrentRequests must be between 1 and 100.")
            .Validate(options => options.MaximumTailSessions is >= 1 and <= 100,
                "Diagnostics:MaximumTailSessions must be between 1 and 100.")
            .Validate(options => options.TailBufferCapacity is >= 1 and <= 10_000,
                "Diagnostics:TailBufferCapacity must be between 1 and 10000.")
            .Validate(options => options.TailEventsPerSecond is >= 1 and <= 10_000,
                "Diagnostics:TailEventsPerSecond must be between 1 and 10000.")
            .Validate(options => options.TailBytesPerSecond is >= 1024 and <= 10_485_760,
                "Diagnostics:TailBytesPerSecond must be between 1024 and 10485760.")
            .Validate(options => options.MaximumTailDurationSeconds is >= 30 and <= 3600,
                "Diagnostics:MaximumTailDurationSeconds must be between 30 and 3600.")
            .Validate(options => options.MinimumLogOverrideSeconds is >= 10 and <= 300,
                "Diagnostics:MinimumLogOverrideSeconds must be between 10 and 300.")
            .Validate(options => options.MaximumLogOverrideSeconds >= options.MinimumLogOverrideSeconds &&
                    options.MaximumLogOverrideSeconds <= 86400,
                "Diagnostics:MaximumLogOverrideSeconds must be at least the minimum and no more than 86400.")
            .Validate(options => options.AuditCapacity is >= 10 and <= 10_000,
                "Diagnostics:AuditCapacity must be between 10 and 10000.")
            .Validate(options => options.AuditRetentionDays is >= 1 and <= 365,
                "Diagnostics:AuditRetentionDays must be between 1 and 365.")
            .Validate(options => options.LogHistoryCapacity is >= 0 and <= 10_000,
                "Diagnostics:LogHistoryCapacity must be between 0 and 10000.")
            .ValidateOnStart();

        services.AddOptions<MetricsOptions>()
            .Bind(configuration.GetSection(MetricsOptions.SectionName))
            .Validate(options => !options.Enabled || IsValidRoute(options.Path),
                "Metrics:Path must be an absolute route without query or fragment.")
            .Validate(options => !options.Enabled || !MetricsRouteCollides(options.Path, configuration),
                "Metrics:Path must not collide with a realtimestack, health, or diagnostics endpoint.")
            .Validate(options => options.AllowedNetworks.All(network => System.Net.IPNetwork.TryParse(network, out _)),
                "Metrics:AllowedNetworks must contain valid CIDR ranges.")
            .ValidateOnStart();

        var realtimestack = services.AddOptions<RealtimeStackOptions>()
            .Bind(configuration.GetSection(RealtimeStackOptions.SectionName));
        if (configure is not null)
        {
            realtimestack.Configure(configure);
        }
        realtimestack
            .Validate(options => IsValidRoute(options.EndpointPath), "RealtimeStack:EndpointPath must be an absolute route without query or fragment.")
            .Validate(options => options.WebSocketSubProtocols.Length > 0 && options.WebSocketSubProtocols.All(protocol =>
                !string.IsNullOrWhiteSpace(protocol) && protocol.Length <= 128 &&
                protocol.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')),
                "RealtimeStack:WebSocketSubProtocols must contain explicit protocol tokens.")
            .Validate(options => IsValidRoute(options.TicketEndpointPath), "RealtimeStack:TicketEndpointPath must be an absolute route without query or fragment.")
            .Validate(options => !string.Equals(options.EndpointPath, options.TicketEndpointPath, StringComparison.OrdinalIgnoreCase),
                "RealtimeStack endpoint and ticket endpoint paths must be different.")
            .Validate(_ => !configuration.GetValue<bool>($"{DiagnosticsOptions.SectionName}:Enabled") ||
                    !DiagnosticsRouteCollidesWithRealtimeStack(
                        configuration[$"{DiagnosticsOptions.SectionName}:BasePath"] ?? new DiagnosticsOptions().BasePath,
                        configuration),
                "RealtimeStack and ticket endpoints must not collide with diagnostics routes.")
            .Validate(options => options.SessionSource != RealtimeStackSessionSource.Cookie || !string.IsNullOrWhiteSpace(options.SessionCookieName),
                "RealtimeStack:SessionCookieName is required for cookie session resolution.")
            .Validate(options => options.SessionSource != RealtimeStackSessionSource.AspNetCoreSession || !string.IsNullOrWhiteSpace(options.AspNetCoreSessionIdKey),
                "RealtimeStack:AspNetCoreSessionIdKey is required for ASP.NET Core session resolution.")
            .Validate(options => options.AllowedOrigins.Length > 0 && options.AllowedOrigins.All(IsAbsoluteOrigin),
                "RealtimeStack:AllowedOrigins must contain HTTP or HTTPS origins without paths, queries, or fragments.")
            .Validate(options => options.MaximumFrameBytes is >= 1024 and <= 1_048_576, "RealtimeStack:MaximumFrameBytes must be between 1024 and 1048576.")
            .Validate(options => options.MaximumMessageBytes >= options.MaximumFrameBytes, "RealtimeStack:MaximumMessageBytes must be at least MaximumFrameBytes.")
            .Validate(options => options.OutboundQueueCapacity is >= 1 and <= 10_000, "RealtimeStack:OutboundQueueCapacity must be between 1 and 10000.")
            .Validate(options => options.MaximumConnections > 0, "RealtimeStack:MaximumConnections must be positive.")
            .Validate(options => options.MaximumConnectionsPerIdentity > 0, "RealtimeStack:MaximumConnectionsPerIdentity must be positive.")
            .Validate(options => options.MaximumSubscriptions is >= 1 and <= 10_000, "RealtimeStack:MaximumSubscriptions must be between 1 and 10000.")
            .Validate(options => options.MaximumTrackedCorrelations is >= 1 and <= 100_000, "RealtimeStack:MaximumTrackedCorrelations must be between 1 and 100000.")
            .Validate(options => options.SlowConsumerStrikeLimit is >= 1 and <= 1_000, "RealtimeStack:SlowConsumerStrikeLimit must be between 1 and 1000.")
            .Validate(options => options.HeartbeatSeconds is >= 5 and <= 300, "RealtimeStack:HeartbeatSeconds must be between 5 and 300.")
            .Validate(options => options.IdleTimeoutSeconds > options.HeartbeatSeconds, "RealtimeStack:IdleTimeoutSeconds must exceed HeartbeatSeconds.")
            .Validate(options => options.TicketLifetimeSeconds is >= 1 and <= 300, "RealtimeStack:TicketLifetimeSeconds must be between 1 and 300.")
            .ValidateOnStart();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<RealtimeStackOptions>, RealtimeStackOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<DiagnosticsOptions>, DiagnosticsEnvironmentValidator>());
        services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<ProxyOptions>>((headers, proxy) =>
        {
            headers.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            headers.ForwardLimit = 1;
            headers.KnownIPNetworks.Clear();
            foreach (var network in proxy.Value.TrustedNetworks)
            {
                headers.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });
        services.AddOptions<HostOptions>().Configure<IOptions<GatewayOptions>>((host, gateway) =>
            host.ShutdownTimeout = TimeSpan.FromSeconds(gateway.Value.ShutdownDrainSeconds + 5));
        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, DiagnosticsJsonSerializerContext.Default);
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, RealtimeStackJsonSerializerContext.Default);
        });

        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(
                ["application/openmetrics-text", "text/event-stream"]);
        });
        services.AddCors(options => options.AddPolicy(DiagnosticsCorsPolicy, policy =>
        {
            var origins = configuration.GetSection($"{DiagnosticsOptions.SectionName}:AllowedOrigins").Get<string[]>() ?? [];
            if (origins.Length > 0)
            {
                policy.WithOrigins(origins.Select(NormalizeOrigin).ToArray())
                    .AllowAnyMethod()
                    .AllowAnyHeader();
            }
        }));

        if (configuration.GetValue<bool>($"{MetricsOptions.SectionName}:OtlpEnabled"))
        {
            var serviceName = configuration[$"{GatewayOptions.SectionName}:ServiceName"] ?? "realtimestack-gateway";
            services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService(serviceName))
                .WithMetrics(metrics => metrics
                    .AddMeter("RealtimeStack.Gateway", "RealtimeStack.Redis")
                    .AddView(
                        "realtimestack_connection_duration_seconds",
                        new ExplicitBucketHistogramConfiguration
                        {
                            Boundaries = GatewayMetrics.ConnectionDurationBucketBoundaries,
                        })
                    .AddView(
                        "realtimestack_handler_duration_seconds",
                        new ExplicitBucketHistogramConfiguration
                        {
                            Boundaries = GatewayMetrics.DurationBucketBoundaries,
                        })
                    .AddView(
                        "realtimestack_redis_operation_duration_seconds",
                        new ExplicitBucketHistogramConfiguration
                        {
                            Boundaries = GatewayMetrics.DurationBucketBoundaries,
                        })
                    .AddOtlpExporter());
        }

        services.TryAddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<GatewayOptions>>().Value);
        services.TryAddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<RedisOptions>>().Value);
        services.TryAddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<RealtimeStackOptions>>().Value);
        services.TryAddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<DiagnosticsOptions>>().Value);
        services.TryAddSingleton(serviceProvider => serviceProvider.GetRequiredService<IOptions<MetricsOptions>>().Value);
        services.TryAddSingleton<RedisConnectionProvider>();
        services.TryAddSingleton<IRedisReadinessProbe>(serviceProvider => serviceProvider.GetRequiredService<RedisConnectionProvider>());
        services.TryAddSingleton<IRealtimeStackSessionStore, RedisSessionStore>();
        services.TryAddSingleton<IConnectionTicketStore, RedisConnectionTicketStore>();
        services.TryAddSingleton<IRealtimeStackMessageBus, RedisRealtimeStackMessageBus>();
        services.TryAddSingleton<IDurableRealtimeStackStore, RedisDurableRealtimeStackStore>();
        services.TryAddSingleton<IRealtimeStackSessionResolver, RealtimeStackSessionResolver>();
        services.TryAddSingleton<GatewayState>();
        services.TryAddSingleton<RedisSubscriptionState>();
        services.TryAddSingleton(serviceProvider => new GatewayMetrics(
            serviceProvider.GetService<GatewayOptions>(),
            serviceProvider.GetService<DiagnosticsStreamHub>(),
            serviceProvider.GetService<DiagnosticsIdentity>(),
            configuration.GetValue<bool>($"{DiagnosticsOptions.SectionName}:Enabled")));
        services.TryAddSingleton<RealtimeStackConnectionRegistry>();
        services.TryAddSingleton<RealtimeStackAuthenticator>();
        services.TryAddSingleton<RealtimeStackDispatcher>();
        services.TryAddSingleton<RealtimeStackWebSocketHandler>();
        services.TryAddSingleton<DiagnosticsIdentity>();
        services.TryAddSingleton(_ => new DiagnosticsStreamHub(Math.Clamp(
            configuration.GetValue($"{DiagnosticsOptions.SectionName}:LogHistoryCapacity", new DiagnosticsOptions().LogHistoryCapacity),
            0,
            10_000)));
        services.TryAddSingleton<RuntimeLogLevelController>();
        services.TryAddSingleton<DiagnosticsRequestLimiter>();
        services.TryAddSingleton<DiagnosticsControlService>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, DiagnosticsLoggerProvider>());
        services.AddOptions<LoggerFilterOptions>()
            .PostConfigure<RuntimeLogLevelController>((logging, controller) =>
            {
                var baselineMinimum = logging.MinLevel;
                var baselineRules = logging.Rules.ToArray();
                logging.Rules.Clear();
                foreach (var rule in baselineRules)
                {
                    logging.Rules.Add(new LoggerFilterRule(
                        rule.ProviderName,
                        rule.CategoryName,
                        logLevel: LogLevel.Trace,
                        filter: (provider, category, level) => AllowsHostingDiagnostic(category, level) &&
                            (controller.HasOverride(category ?? string.Empty)
                            ? level >= controller.EffectiveLevel(category ?? string.Empty)
                            : level >= (rule.LogLevel ?? LogLevel.Trace) &&
                                (rule.Filter?.Invoke(provider, category, level) ?? true))));
                }
                if (!baselineRules.Any(rule => rule.ProviderName is null && rule.CategoryName is null))
                {
                    logging.Rules.Add(new LoggerFilterRule(
                        providerName: null,
                        categoryName: null,
                        logLevel: LogLevel.Trace,
                        filter: (_, category, level) => AllowsHostingDiagnostic(category, level) &&
                            (controller.HasOverride(category ?? string.Empty)
                            ? level >= controller.EffectiveLevel(category ?? string.Empty)
                            : level >= baselineMinimum)));
                }
            });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RedisSubscriberService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, GatewayDrainService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, RealtimeStackGatewayStartupService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DiagnosticsSamplerService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DiagnosticsCoordinationService>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, DiagnosticsAuditPersistenceService>());
        return services;
    }

    // ASP.NET Core logs the query string before the gateway can consume a connection ticket.
    private static bool AllowsHostingDiagnostic(string? category, LogLevel level) =>
        level >= LogLevel.Warning ||
        !string.Equals(category, HostingDiagnosticsCategory, StringComparison.OrdinalIgnoreCase);

    public static IApplicationBuilder UseRealtimeStackGateway(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.ApplicationServices.GetRequiredService<RealtimeStackOptions>();
        app.UseForwardedHeaders();
        app.UseResponseCompression();
        app.Use(HandleDiagnosticsPreflightAsync);
        app.UseCors();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(options.HeartbeatSeconds) });
        return app;
    }

    private static async Task HandleDiagnosticsPreflightAsync(HttpContext context, RequestDelegate next)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<DiagnosticsOptions>>().Value;
        var origin = context.Request.Headers.Origin.ToString();
        var requestedMethod = context.Request.Headers.AccessControlRequestMethod.ToString();
        if (options.Enabled &&
            HttpMethods.IsOptions(context.Request.Method) &&
            context.Request.Path.StartsWithSegments(options.BasePath) &&
            requestedMethod.Length > 0 &&
            options.AllowedOrigins.Select(NormalizeOrigin).Contains(NormalizeOrigin(origin), StringComparer.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            context.Response.Headers.AccessControlAllowOrigin = origin;
            context.Response.Headers.AccessControlAllowMethods = requestedMethod;
            var requestedHeaders = context.Request.Headers.AccessControlRequestHeaders.ToString();
            if (requestedHeaders.Length > 0)
            {
                context.Response.Headers.AccessControlAllowHeaders = requestedHeaders;
            }
            context.Response.Headers.Append("Vary", "Origin");
            return;
        }
        await next(context);
    }

    public static IEndpointConventionBuilder MapRealtimeStackGateway(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        lock (MappedEndpoints)
        {
            if (MappedEndpoints.TryGetValue(endpoints, out _))
            {
                throw new InvalidOperationException("MapRealtimeStackGateway may only be called once for an endpoint route builder.");
            }
            MappedEndpoints.Add(endpoints, new object());
        }

        var options = endpoints.ServiceProvider.GetRequiredService<RealtimeStackOptions>();
        EnsureRouteAvailable(endpoints, options.EndpointPath, HttpMethods.Get);
        EnsureRouteAvailable(endpoints, options.TicketEndpointPath, HttpMethods.Post);
        var socket = endpoints.MapGet(options.EndpointPath, (RequestDelegate)HandleSocketAsync);
        var tickets = endpoints.MapPost(options.TicketEndpointPath, (RequestDelegate)IssueTicketAsync);
        if (!string.IsNullOrWhiteSpace(options.AuthorizationPolicy))
        {
            socket.RequireAuthorization(options.AuthorizationPolicy);
            tickets.RequireAuthorization(options.AuthorizationPolicy);
        }
        return new CompositeEndpointConventionBuilder(socket, tickets);
    }

    private static Task HandleSocketAsync(HttpContext context) =>
        context.RequestServices.GetRequiredService<RealtimeStackWebSocketHandler>().HandleAsync(context);

    private static async Task IssueTicketAsync(HttpContext context)
    {
        var authenticator = context.RequestServices.GetRequiredService<RealtimeStackAuthenticator>();
        var options = context.RequestServices.GetRequiredService<RealtimeStackOptions>();
        var authentication = await authenticator.AuthenticateSessionAsync(context, context.RequestAborted);
        if (!authentication.Succeeded)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        var now = DateTimeOffset.UtcNow;
        var expiresAt = authentication.Identity!.ExpiresAt < now.AddSeconds(options.TicketLifetimeSeconds)
            ? authentication.Identity.ExpiresAt
            : now.AddSeconds(options.TicketLifetimeSeconds);
        if (expiresAt <= now)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        var ticket = await authenticator.IssueTicketAsync(authentication.Identity, context.Request.Host.Value ?? string.Empty,
            expiresAt - now, context.RequestAborted);
        context.Response.ContentType = "application/json; charset=utf-8";
        await System.Text.Json.JsonSerializer.SerializeAsync(
            context.Response.Body,
            new ConnectionTicketResponse(ticket, expiresAt),
            RealtimeStackJsonSerializerContext.Default.ConnectionTicketResponse,
            context.RequestAborted);
    }

    internal static void EnsureRouteAvailable(IEndpointRouteBuilder endpoints, string route, string method)
    {
        var requestedPattern = RoutePatternFactory.Parse(route);
        if (endpoints.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Any(endpoint => RoutesEquivalent(endpoint.RoutePattern, requestedPattern) &&
                (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not { } methods ||
                    methods.HttpMethods.Contains(method, StringComparer.OrdinalIgnoreCase))))
        {
            throw new InvalidOperationException($"The endpoint route '{route}' is already mapped.");
        }
    }

    private static bool RoutesEquivalent(RoutePattern left, RoutePattern right)
    {
        if (left.PathSegments.Count != right.PathSegments.Count)
        {
            return false;
        }
        for (var segmentIndex = 0; segmentIndex < left.PathSegments.Count; segmentIndex++)
        {
            var leftParts = left.PathSegments[segmentIndex].Parts;
            var rightParts = right.PathSegments[segmentIndex].Parts;
            if (leftParts.Count != rightParts.Count)
            {
                return false;
            }
            for (var partIndex = 0; partIndex < leftParts.Count; partIndex++)
            {
                var leftPart = leftParts[partIndex];
                var rightPart = rightParts[partIndex];
                if (leftPart is RoutePatternLiteralPart leftLiteral && rightPart is RoutePatternLiteralPart rightLiteral)
                {
                    if (!string.Equals(leftLiteral.Content, rightLiteral.Content, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                else if (leftPart is RoutePatternSeparatorPart leftSeparator && rightPart is RoutePatternSeparatorPart rightSeparator)
                {
                    if (!string.Equals(leftSeparator.Content, rightSeparator.Content, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                else if (leftPart is RoutePatternParameterPart leftParameter && rightPart is RoutePatternParameterPart rightParameter)
                {
                    if (leftParameter.IsCatchAll != rightParameter.IsCatchAll ||
                        leftParameter.IsOptional != rightParameter.IsOptional ||
                        !Equals(leftParameter.Default, rightParameter.Default) ||
                        !leftParameter.ParameterPolicies.Select(policy => policy.Content)
                            .SequenceEqual(rightParameter.ParameterPolicies.Select(policy => policy.Content), StringComparer.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static bool IsValidRoute(string route)
    {
        if (string.IsNullOrWhiteSpace(route) || route[0] != '/' ||
            route.Contains('?', StringComparison.Ordinal) || route.Contains('#', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            return RoutePatternFactory.Parse(route).PathSegments.Count > 0;
        }
        catch (RoutePatternException)
        {
            return false;
        }
    }

    private static bool MetricsRouteCollides(string metricsPath, IConfiguration configuration)
    {
        var realtimestackPath = configuration[$"{RealtimeStackOptions.SectionName}:EndpointPath"] ?? new RealtimeStackOptions().EndpointPath;
        var ticketPath = configuration[$"{RealtimeStackOptions.SectionName}:TicketEndpointPath"] ?? new RealtimeStackOptions().TicketEndpointPath;
        var reserved = new List<string>
        {
            realtimestackPath,
            ticketPath,
            "/health/startup",
            "/health/live",
            "/health/ready",
        };
        if (configuration.GetValue<bool>($"{DiagnosticsOptions.SectionName}:Enabled"))
        {
            var basePath = configuration[$"{DiagnosticsOptions.SectionName}:BasePath"] ?? new DiagnosticsOptions().BasePath;
            reserved.AddRange(new[]
            {
                $"{basePath}/snapshot",
                $"{basePath}/connections",
                $"{basePath}/events",
                $"{basePath}/logs",
                $"{basePath}/logs/tail",
                $"{basePath}/logging/overrides",
                $"{basePath}/logging/audit",
            });
        }
        return reserved.Contains(metricsPath, StringComparer.OrdinalIgnoreCase);
    }

    private static bool DiagnosticsRouteCollidesWithRealtimeStack(string basePath, IConfiguration configuration)
    {
        var realtimestackPath = configuration[$"{RealtimeStackOptions.SectionName}:EndpointPath"] ?? new RealtimeStackOptions().EndpointPath;
        var ticketPath = configuration[$"{RealtimeStackOptions.SectionName}:TicketEndpointPath"] ?? new RealtimeStackOptions().TicketEndpointPath;
        return DiagnosticsEndpointExtensions.ConcreteRoutes(basePath)
            .Any(route => string.Equals(route, realtimestackPath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(route, ticketPath, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAbsoluteOrigin(string value) => Uri.TryCreate(value, UriKind.Absolute, out var origin) &&
        (origin.Scheme == Uri.UriSchemeHttp || origin.Scheme == Uri.UriSchemeHttps) &&
        origin.AbsolutePath == "/" && string.IsNullOrEmpty(origin.Query) && string.IsNullOrEmpty(origin.Fragment);

    internal static string NormalizeOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var origin)
            ? origin.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped)
            : value;

    private sealed class CompositeEndpointConventionBuilder(params IEndpointConventionBuilder[] builders) : IEndpointConventionBuilder
    {
        public void Add(Action<EndpointBuilder> convention)
        {
            foreach (var builder in builders)
            {
                builder.Add(convention);
            }
        }
    }
}

internal sealed class RealtimeStackGatewayStartupService(GatewayState state) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        state.MarkStarted();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
