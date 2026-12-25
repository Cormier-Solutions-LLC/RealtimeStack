using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Antiforgery;
using StackExchange.Redis;

namespace RealtimeStack.Accounts;

/// <summary>One row of the admin Logs page. Messages and details never contain secrets.</summary>
public sealed record AdminLogEntry(string Id, DateTimeOffset At, string Level, string Source, string? Actor, string Message, Dictionary<string, string?> Details);

/// <summary>Gateway diagnostics link saved from the Config page. The operator token is encrypted at rest and never returned.</summary>
public sealed record GatewayLinkSettings(string Url, string? Token, DateTimeOffset? UpdatedAt, string? UpdatedBy)
{
    public override string ToString() => $"GatewayLinkSettings {{ Url = {Url}, Token = [redacted] }}";
}

/// <summary>Search, grouping and ordering shared by the merged admin Logs page; mirrors the gateway's DiagnosticsLogQuery.</summary>
public static class AdminLogQuery
{
    public static readonly string[] GroupKeys = ["", "level", "source", "actor"];
    public static string LevelLabel(string level) => level switch { "debug" => "Debug", "info" => "Info", "warn" => "Warning", "error" => "Error", "audit" => "Audit", _ => level };
    public static string GroupKey(AdminLogEntry entry, string groupBy) => groupBy switch { "level" => LevelLabel(entry.Level), "source" => entry.Source, "actor" => entry.Actor ?? "System", _ => "" };
    public static bool Matches(AdminLogEntry entry, string filter) => filter.Length == 0 ||
        entry.Message.Contains(filter, StringComparison.OrdinalIgnoreCase) || entry.Source.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        (entry.Actor?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false) || LevelLabel(entry.Level).Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        entry.Details.Values.Any(value => value?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false);
    /// <summary>Group first, then time (newest first unless ascending), then id as the stable tie breaker.</summary>
    public static int Compare(AdminLogEntry a, AdminLogEntry b, string groupBy, bool ascending)
    {
        var group = string.Compare(GroupKey(a, groupBy), GroupKey(b, groupBy), StringComparison.OrdinalIgnoreCase);
        if (group != 0) return group;
        var time = a.At.CompareTo(b.At);
        return time != 0 ? (ascending ? time : -time) : string.CompareOrdinal(a.Id, b.Id);
    }
    /// <summary>Merges two lists that are each already ordered by <see cref="Compare"/>.</summary>
    public static List<AdminLogEntry> Merge(IReadOnlyList<AdminLogEntry> left, IReadOnlyList<AdminLogEntry> right, string groupBy, bool ascending, int take)
    {
        var merged = new List<AdminLogEntry>(Math.Min(take, left.Count + right.Count));
        int i = 0, j = 0;
        while (merged.Count < take && (i < left.Count || j < right.Count))
            merged.Add(j >= right.Count || (i < left.Count && Compare(left[i], right[j], groupBy, ascending) <= 0) ? left[i++] : right[j++]);
        return merged;
    }
}

public sealed class GatewayUnavailableException(string message, int? status = null) : Exception(message)
{
    public int? Status { get; } = status;
}

/// <summary>Server-side client for the gateway's operator diagnostics API. The browser never sees the operator token.</summary>
public sealed class GatewayDiagnosticsClient(IHttpClientFactory clients, IConfiguration configuration, IServiceProvider services)
{
    public const string HttpClientName = "gateway-diagnostics";
    public bool AllowHttp => configuration.GetValue<bool>("Admin:GatewayDiagnostics:AllowHttp");

    public async Task<(GatewayLinkSettings? Settings, string Source)> ReadAsync()
    {
        var saved = await services.GetRequiredService<RedisTicketStore>().ReadSettingAsync("gateway").ConfigureAwait(false);
        if (saved is not null)
        {
            try { if (JsonSerializer.Deserialize<GatewayLinkSettings>(saved, JsonSerializerOptions.Web) is { Url.Length: > 0 } stored) return (stored, "app"); }
            catch (JsonException) { }
        }
        var url = configuration["Admin:GatewayDiagnostics:Url"]?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(url)) return (null, "none");
        var file = configuration["Admin:GatewayDiagnostics:OperatorTokenFile"];
        var token = !string.IsNullOrWhiteSpace(file) && File.Exists(file) ? File.ReadAllText(file).Trim() : configuration["Admin:GatewayDiagnostics:OperatorToken"];
        return (new GatewayLinkSettings(url, string.IsNullOrEmpty(token) ? null : token, null, null), "deployment");
    }

    /// <summary>Absolute HTTPS base URL ending in the gateway diagnostics path; HTTP only when Admin:GatewayDiagnostics:AllowHttp is set.</summary>
    public string? ValidateUrl(string? value)
    {
        var url = value?.Trim().TrimEnd('/') ?? "";
        if (url.Length is 0 or > 400 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "Enter the gateway diagnostics address: an https URL ending in the diagnostics path.";
        if (uri.Scheme != Uri.UriSchemeHttps && !(AllowHttp && uri.Scheme == Uri.UriSchemeHttp)) return AllowHttp ? "Use an http or https address." : "Use an https address. Deployment configuration can allow http for a private network.";
        if (uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) return "Remove credentials, query and fragment from the address.";
        return null;
    }

    public static string? ValidateToken(string token) =>
        token.Length is < 32 or > 4096 || token.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) ? "The operator token must be 32 to 4096 characters without spaces." : null;

    public async Task<JsonDocument> GetAsync(string pathAndQuery, CancellationToken cancellationToken, GatewayLinkSettings? settings = null)
    {
        settings ??= (await ReadAsync().ConfigureAwait(false)).Settings;
        if (settings is null) throw new GatewayUnavailableException("Connect the gateway under Config → Gateway first.");
        if (string.IsNullOrEmpty(settings.Token)) throw new GatewayUnavailableException("Save the gateway operator token under Config → Gateway first.");
        if (ValidateUrl(settings.Url) is { } invalid) throw new GatewayUnavailableException(invalid);
        using var request = new HttpRequestMessage(HttpMethod.Get, settings.Url + pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        HttpResponseMessage response;
        try { response = await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken).ConfigureAwait(false); }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { throw new GatewayUnavailableException("The gateway did not answer. Check the address and the network policy."); }
        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized) throw new GatewayUnavailableException("The gateway rejected the operator token.");
            if (response.StatusCode is HttpStatusCode.Forbidden) throw new GatewayUnavailableException("The gateway refused this network or origin. Check Diagnostics:AllowedNetworks.");
            if (response.StatusCode is HttpStatusCode.NotFound) throw new GatewayUnavailableException("The gateway has no diagnostics API at this address, or diagnostics are disabled.");
            if (response.StatusCode is HttpStatusCode.TooManyRequests) throw new GatewayUnavailableException("The gateway is busy. Try again in a moment.");
            if (!response.IsSuccessStatusCode) throw new GatewayUnavailableException($"The gateway answered {(int)response.StatusCode}.", (int)response.StatusCode);
            try { return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false), cancellationToken: cancellationToken).ConfigureAwait(false); }
            catch (JsonException) { throw new GatewayUnavailableException("The gateway answer was not diagnostics JSON."); }
        }
    }
}

public static partial class AdminConsole
{
    public const int PageSize = 25;
    private const int AuditCapacity = 500;
    private static readonly TimeSpan AuditRetention = TimeSpan.FromDays(30);
    private static readonly string[] ConnectionSorts = ["", "createdAt", "-createdAt", "lastActivity", "-lastActivity", "subscriptions", "-subscriptions", "queuedMessages", "-queuedMessages"];
    private static readonly string[] Tests = ["gateway", "access", "redis", "registration"];

    public static bool IsAdmin(ClaimsPrincipal user, AccountsAccessOptions access) => access.Enabled && AccountsAccess.ValidIdentity(user, access.Authority) && AccountsAccess.IsGod(user);

    [LoggerMessage(7201, LogLevel.Information, "Admin config change section={Section} outcome={Outcome}")]
    private static partial void LogChange(ILogger logger, string section, string outcome);
    [LoggerMessage(7202, LogLevel.Information, "Admin connection test section={Section} ok={Ok}")]
    private static partial void LogTest(ILogger logger, string section, bool ok);

    public static void MapAdminConsole(this WebApplication app, AccountsAccessOptions access, string applicationVersion)
    {
        app.MapGet("/api/product/release", (HttpContext context, AboutPage about) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var infrastructure = app.Configuration["Release:Infrastructure"] is "public" or "internal" ? app.Configuration["Release:Infrastructure"] : null;
            var signedIn = access.Enabled && AccountsAccess.ValidIdentity(context.User, access.Authority);
            return Results.Json(new { name = "RealtimeStack", version = signedIn ? applicationVersion : null, infrastructure, aboutUrl = about.Html is null ? null : "/about" });
        });

        var admin = app.MapGroup("/api/admin").AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            if (!access.Enabled) return Results.NotFound();
            if (!AccountsAccess.ValidIdentity(context.HttpContext.User, access.Authority)) return Results.Unauthorized();
            if (!AccountsAccess.IsGod(context.HttpContext.User)) return Results.Json(new { error = "Only the installation owner can use the admin pages." }, statusCode: 403);
            if (!HttpMethods.IsGet(context.HttpContext.Request.Method))
            {
                try { await context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context.HttpContext); }
                catch (AntiforgeryValidationException) { return Results.BadRequest(new { error = "Refresh the page and try again." }); }
            }
            return await next(context);
        });

        admin.MapGet("/status", async (HttpContext context, GatewayDiagnosticsClient gateway) =>
        {
            try
            {
                using var snapshot = await gateway.GetAsync("/snapshot", context.RequestAborted);
                return Results.Json(snapshot.RootElement.Clone());
            }
            catch (GatewayUnavailableException error) { return Results.Json(new { error = error.Message }, statusCode: 503); }
        });

        admin.MapGet("/connections", async (HttpContext context, GatewayDiagnosticsClient gateway) =>
        {
            if (!TryReadGridQuery(context, ConnectionSorts, [""], out var page, out var filter, out _, out var sort)) return Results.BadRequest(new { error = "The page, search or sort is invalid." });
            try
            {
                var query = $"/connections?offset={(page - 1) * PageSize}&limit={PageSize + 1}&filter={Uri.EscapeDataString(filter)}&sort={Uri.EscapeDataString(sort)}";
                using var result = await gateway.GetAsync(query, context.RequestAborted);
                var items = result.RootElement.GetProperty("items").EnumerateArray().Select(item => new
                {
                    id = item.GetProperty("connectionReference").GetString(),
                    reference = item.GetProperty("connectionReference").GetString(),
                    createdAt = item.GetProperty("createdAt").GetDateTimeOffset(),
                    lastActivity = item.GetProperty("lastActivity").GetDateTimeOffset(),
                    subscriptions = item.GetProperty("subscriptions").GetInt32(),
                    queuedMessages = item.GetProperty("queuedMessages").GetInt32(),
                }).ToArray();
                return Results.Json(new { rows = items.Take(PageSize), hasNext = items.Length > PageSize, total = result.RootElement.GetProperty("total").GetInt32() });
            }
            catch (GatewayUnavailableException error) { return Results.Json(new { error = error.Message }, statusCode: 503); }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException) { return Results.Json(new { error = "The gateway answer was not a connections page." }, statusCode: 502); }
        });

        admin.MapGet("/logs", async (HttpContext context, GatewayDiagnosticsClient gateway) =>
        {
            var store = context.RequestServices.GetRequiredService<RedisTicketStore>();
            if (!TryReadGridQuery(context, ["", "at", "-at"], AdminLogQuery.GroupKeys, out var page, out var filter, out var groupBy, out var sort)) return Results.BadRequest(new { error = "The page, search, grouping or sort is invalid." });
            var ascending = sort == "at";
            var needed = page * PageSize + 1;
            var local = (await ReadAuditAsync(store)).Where(entry => AdminLogQuery.Matches(entry, filter)).ToList();
            local.Sort((a, b) => AdminLogQuery.Compare(a, b, groupBy, ascending));
            var remote = new List<AdminLogEntry>();
            var remoteTotal = 0;
            string? warning = null;
            try
            {
                var limit = 100;
                while (remote.Count < needed)
                {
                    var query = $"/logs?offset={remote.Count}&limit={limit}&filter={Uri.EscapeDataString(filter)}&groupBy={groupBy}&sort={sort}";
                    JsonDocument result;
                    try { result = await gateway.GetAsync(query, context.RequestAborted); }
                    catch (GatewayUnavailableException error) when (error.Status == 400 && limit > PageSize && remote.Count == 0) { limit = PageSize; continue; }
                    using (result)
                    {
                        remoteTotal = result.RootElement.GetProperty("total").GetInt32();
                        var items = result.RootElement.GetProperty("items").EnumerateArray().Select(ReadGatewayEntry).ToArray();
                        remote.AddRange(items);
                        if (items.Length == 0 || remote.Count >= remoteTotal) break;
                    }
                }
            }
            catch (GatewayUnavailableException error) { warning = "Gateway logs are not included: " + error.Message; remote.Clear(); remoteTotal = 0; }
            catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException) { warning = "Gateway logs are not included: the gateway answer was not a logs page."; remote.Clear(); remoteTotal = 0; }
            var merged = AdminLogQuery.Merge(local, remote, groupBy, ascending, needed);
            var rows = merged.Skip((page - 1) * PageSize).Take(PageSize + 1).ToArray();
            return Results.Json(new { rows = rows.Take(PageSize), hasNext = rows.Length > PageSize, total = local.Count + remoteTotal, warning });
        });

        admin.MapGet("/config", async (GatewayDiagnosticsClient gateway) =>
        {
            var (link, source) = await gateway.ReadAsync();
            var configuration = app.Configuration;
            string? redisEndpoints = null;
            if (!string.IsNullOrWhiteSpace(configuration["Sso:RedisEndpoint"]))
            {
                try { redisEndpoints = string.Join(", ", ConfigurationOptions.Parse(configuration["Sso:RedisEndpoint"]!).EndPoints.Select(endpoint => endpoint.ToString())); }
                catch (ArgumentException) { redisEndpoints = null; }
            }
            return Results.Json(new
            {
                gateway = new { url = link?.Url, tokenSet = !string.IsNullOrEmpty(link?.Token), source, updatedAt = link?.UpdatedAt, updatedBy = link?.UpdatedBy, allowHttp = gateway.AllowHttp },
                access = new { authority = access.Authority, clientId = access.ClientId, publicUrl = access.PublicUrl, clientSecretSet = access.ClientSecret.Length > 0 },
                redis = new
                {
                    endpoints = redisEndpoints, endpointFromSecret = !string.IsNullOrWhiteSpace(configuration["Sso:RedisConnection"]) || !string.IsNullOrWhiteSpace(configuration["Sso:RedisConnectionFile"]),
                    user = configuration["Sso:RedisUser"], prefix = configuration["Sso:RedisPrefix"], sentinelService = configuration["Sso:RedisSentinelServiceName"],
                    passwordSet = !string.IsNullOrWhiteSpace(configuration["Sso:RedisPassword"]) || !string.IsNullOrWhiteSpace(configuration["Sso:RedisPasswordFile"]),
                },
                registration = new
                {
                    licensingOrigin = configuration["Licensing:Origin"], installationId = configuration["Registration:InstallationId"], deploymentType = configuration["Registration:DeploymentType"],
                    requireOwner = configuration.GetValue<bool>("Registration:RequireGod"), productConfigurationUrl = configuration["ProductConfiguration:Url"],
                    serviceTokenSet = !string.IsNullOrWhiteSpace(configuration["Registration:ServiceToken"]) || !string.IsNullOrWhiteSpace(configuration["Registration:ServiceTokenFile"]),
                },
            });
        });

        admin.MapPut("/config/gateway", async (HttpContext context, GatewayDiagnosticsClient gateway, ILoggerFactory loggers) =>
        {
            var store = context.RequestServices.GetRequiredService<RedisTicketStore>();
            JsonObject? body;
            try { body = await ReadJsonAsync(context); }
            catch (Exception error) when (error is JsonException or InvalidDataException) { return Results.BadRequest(new { error = "The request body is invalid." }); }
            var url = body?["url"]?.GetValueKind() == JsonValueKind.String ? body["url"]!.GetValue<string>().Trim().TrimEnd('/') : null;
            var token = body?["token"]?.GetValueKind() == JsonValueKind.String ? body["token"]!.GetValue<string>().Trim() : "";
            if (gateway.ValidateUrl(url) is { } invalidUrl) return Results.BadRequest(new { error = invalidUrl });
            if (token.Length > 0 && GatewayDiagnosticsClient.ValidateToken(token) is { } invalidToken) return Results.BadRequest(new { error = invalidToken });
            var (current, _) = await gateway.ReadAsync();
            var keep = token.Length == 0 ? current?.Token : token;
            var (subject, name) = Actor(context.User);
            var saved = new GatewayLinkSettings(url!, keep, DateTimeOffset.UtcNow, name ?? subject);
            await store.WriteSettingAsync("gateway", JsonSerializer.Serialize(saved, JsonSerializerOptions.Web));
            var changed = new List<string>();
            if (!string.Equals(current?.Url, url, StringComparison.Ordinal)) changed.Add("address");
            if (token.Length > 0) changed.Add("operator token");
            await AuditAsync(store, context.User, "config", "Gateway link saved" + (changed.Count > 0 ? ": " + string.Join(" and ", changed) + " changed" : " without changes"),
                new() { ["section"] = "gateway", ["url"] = url, ["tokenChanged"] = token.Length > 0 ? "true" : "false" });
            LogChange(loggers.CreateLogger("RealtimeStack.Accounts.Admin"), "gateway", "saved");
            return Results.Json(new { url, tokenSet = !string.IsNullOrEmpty(keep), source = "app", updatedAt = saved.UpdatedAt, updatedBy = saved.UpdatedBy });
        });

        admin.MapPost("/config/{section}/test", async (string section, HttpContext context, GatewayDiagnosticsClient gateway, IHttpClientFactory clients, ILoggerFactory loggers) =>
        {
            var store = context.RequestServices.GetRequiredService<RedisTicketStore>();
            if (!Tests.Contains(section, StringComparer.Ordinal)) return Results.NotFound();
            var (ok, message) = section switch
            {
                "gateway" => await TestGatewayAsync(gateway, context.RequestAborted),
                "access" => await TestAccessAsync(clients, access.Authority, context.RequestAborted),
                "redis" => await TestRedisAsync(store),
                _ => await TestRegistrationAsync(clients, app.Configuration, context.RequestAborted),
            };
            await AuditAsync(store, context.User, "test", $"Test connection for {SectionLabel(section)}: {(ok ? "connected" : "failed")}", new() { ["section"] = section, ["ok"] = ok ? "true" : "false", ["result"] = message });
            LogTest(loggers.CreateLogger("RealtimeStack.Accounts.Admin"), section, ok);
            return Results.Json(new { ok, message, at = DateTimeOffset.UtcNow });
        });
    }

    private static string SectionLabel(string section) => section switch { "gateway" => "Gateway", "access" => "Universal Access Management", "redis" => "Redis", _ => "Registration" };

    private static bool TryReadGridQuery(HttpContext context, string[] sorts, string[] groups, out int page, out string filter, out string groupBy, out string sort)
    {
        var query = context.Request.Query;
        filter = query["filter"].ToString().Trim(); groupBy = query["groupBy"].ToString(); sort = query["sort"].ToString(); page = 1;
        var pageText = query["page"].ToString(); var sizeText = query["pageSize"].ToString();
        return (pageText.Length == 0 || int.TryParse(pageText, NumberStyles.None, CultureInfo.InvariantCulture, out page)) && page is >= 1 and <= 400 &&
            (sizeText.Length == 0 || sizeText == "25") && filter.Length <= 200 && groups.Contains(groupBy, StringComparer.Ordinal) && sorts.Contains(sort, StringComparer.Ordinal);
    }

    private static async Task<JsonObject?> ReadJsonAsync(HttpContext context)
    {
        if (context.Request.ContentLength is > 8192) throw new InvalidDataException();
        var buffer = new byte[8193];
        var read = 0; int count;
        while (read < buffer.Length && (count = await context.Request.Body.ReadAsync(buffer.AsMemory(read), context.RequestAborted)) > 0) read += count;
        if (read > 8192) throw new InvalidDataException();
        return read == 0 ? null : JsonSerializer.Deserialize<JsonObject>(buffer.AsSpan(0, read));
    }

    private static (string Subject, string? Name) Actor(ClaimsPrincipal user) =>
        (user.FindFirstValue("sub") ?? "", string.IsNullOrWhiteSpace(user.FindFirstValue("name")) ? user.FindFirstValue("email") : user.FindFirstValue("name"));

    private static async Task AuditAsync(RedisTicketStore store, ClaimsPrincipal user, string kind, string message, Dictionary<string, string?> details)
    {
        var (subject, name) = Actor(user);
        details["subject"] = subject; details["kind"] = kind;
        var at = DateTimeOffset.UtcNow;
        var entry = new AdminLogEntry($"admin-{at.ToUnixTimeMilliseconds()}-{Guid.NewGuid():N}", at, "audit", "accounts.admin", name ?? subject, message, details);
        await store.AppendAuditAsync(JsonSerializer.Serialize(entry, JsonSerializerOptions.Web), at, AuditCapacity, AuditRetention);
    }

    private static async Task<List<AdminLogEntry>> ReadAuditAsync(RedisTicketStore store)
    {
        var entries = new List<AdminLogEntry>();
        foreach (var value in await store.ReadAuditAsync(AuditCapacity))
        {
            try { if (JsonSerializer.Deserialize<AdminLogEntry>(value, JsonSerializerOptions.Web) is { } entry) entries.Add(entry with { Details = entry.Details ?? [] }); }
            catch (JsonException) { }
        }
        return entries;
    }

    private static AdminLogEntry ReadGatewayEntry(JsonElement item)
    {
        var details = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (item.TryGetProperty("details", out var values) && values.ValueKind == JsonValueKind.Object)
            foreach (var property in values.EnumerateObject()) details[property.Name] = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.ToString();
        return new(item.GetProperty("id").GetString()!, item.GetProperty("at").GetDateTimeOffset(), item.GetProperty("level").GetString()!, item.GetProperty("source").GetString()!,
            item.TryGetProperty("actor", out var actor) && actor.ValueKind == JsonValueKind.String ? actor.GetString() : null, item.GetProperty("message").GetString()!, details);
    }

    private static async Task<(bool, string)> TestGatewayAsync(GatewayDiagnosticsClient gateway, CancellationToken cancellationToken)
    {
        try
        {
            using var snapshot = await gateway.GetAsync("/snapshot", cancellationToken);
            var root = snapshot.RootElement;
            return (true, $"Connected to {root.GetProperty("serviceName").GetString()} v{root.GetProperty("serviceVersion").GetString()} on instance {root.GetProperty("instanceId").GetString()} ({root.GetProperty("readiness").GetString()}).");
        }
        catch (GatewayUnavailableException error) { return (false, error.Message); }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException) { return (false, "The address answered, but not with a gateway diagnostics snapshot."); }
    }

    private static async Task<(bool, string)> TestAccessAsync(IHttpClientFactory clients, string authority, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await clients.CreateClient("product-configuration").GetAsync(authority + "/.well-known/openid-configuration", cancellationToken);
            if (!response.IsSuccessStatusCode) return (false, $"Universal Access Management answered {(int)response.StatusCode}.");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var issuer = document.RootElement.TryGetProperty("issuer", out var value) ? value.GetString()?.TrimEnd('/') : null;
            return issuer == authority ? (true, "Universal Access Management answered with a matching issuer.") : (false, "Universal Access Management answered, but its issuer does not match the configured authority.");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return (false, "Universal Access Management did not answer. Check egress to the authority."); }
        catch (JsonException) { return (false, "Universal Access Management answered without OpenID configuration."); }
    }

    private static async Task<(bool, string)> TestRedisAsync(RedisTicketStore store)
    {
        if (!store.IsConnected) return (false, "Redis is not connected. Check the endpoint, ACL user and password Secret.");
        try { var latency = await store.PingAsync(); return (true, $"Redis answered in {latency.TotalMilliseconds.ToString("0.#", CultureInfo.InvariantCulture)} ms."); }
        catch (RedisException) { return (false, "Redis did not answer the ping."); }
    }

    private static async Task<(bool, string)> TestRegistrationAsync(IHttpClientFactory clients, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var url = configuration["ProductConfiguration:Url"];
        var origin = configuration["Licensing:Origin"]?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(origin)) return (false, "Registration is not configured for this installation.");
        try
        {
            using var response = await clients.CreateClient("product-configuration").GetAsync(string.IsNullOrWhiteSpace(url) ? origin + "/" : url, cancellationToken);
            if (string.IsNullOrWhiteSpace(url)) return (true, $"The licensing service answered {(int)response.StatusCode}.");
            if (!response.IsSuccessStatusCode) return (false, $"The licensing service answered {(int)response.StatusCode} for the product configuration.");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var snapshot = ProductConfigurationClient.Validate(document.RootElement, "realtime");
            return (true, $"The licensing service answered with free registration configuration version {snapshot.Version}.");
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException) { return (false, "The licensing service did not answer. Check egress to the licensing origin."); }
        catch (Exception error) when (error is JsonException or InvalidDataException) { return (false, "The licensing service answered with an invalid product configuration."); }
    }
}
