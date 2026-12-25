using System.Text;
using System.Text.RegularExpressions;

namespace RealtimeStack.Accounts;

/// <summary>
/// The public About page (what RealtimeStack is, who it is for, why use it, pricing and Request access).
/// A Common.UI service writes it; this host reads it every hour, keeps the last good copy and serves it
/// from its own origin. Without About:Url there is no page and the console shows no link to it.
/// </summary>
public sealed partial class AboutPage(IHttpClientFactory factory, IConfiguration configuration, ILogger<AboutPage> logger) : BackgroundService
{
    public const string HttpClientName = "about-page";
    public const string ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
    /// <summary>The stylesheets the page links to, all served by <see cref="AccountSite"/>.</summary>
    private static readonly string[] Styles = ["/assets/common-ui.css", "/assets/theme.css", "/assets/about.css"];
    private static readonly Action<ILogger, string, Exception?> RefreshFailed = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(4202, "AboutPageRefreshFailed"), "About page refresh failed ({Reason}); keeping the last good copy.");
    private string? html;

    public string? Html => Volatile.Read(ref html);

    /// <summary>Reads About:Url and names this origin's stylesheets; null when it isn't set.</summary>
    public static Uri? Source(IConfiguration configuration)
    {
        var url = configuration["About:Url"];
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("About:Url must be an absolute HTTPS URL without a query.");
        return new UriBuilder(uri) { Query = string.Join('&', Styles.Select(style => "style=" + style)) }.Uri;
    }

    public async Task RefreshAsync(Uri source, CancellationToken cancellationToken)
    {
        try
        {
            using var client = factory.CreateClient(HttpClientName);
            using var response = await client.GetAsync(source, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "text/html") throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
            // The page has no scripts; a proxy on the way may add one, which the policy above would block.
            // The only one it gets is this origin's display-mode script (System / Light / Dark).
            var page = Script().Replace(await response.Content.ReadAsStringAsync(cancellationToken), "");
            Volatile.Write(ref html, page.Replace("</head>", "<script src=\"/assets/display-mode.js\"></script></head>", StringComparison.Ordinal));
        }
        catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        { RefreshFailed(logger, error is HttpRequestException ? error.Message : "timeout", null); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (Source(configuration) is not { } source) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            await RefreshAsync(source, stoppingToken);
            // Until a first copy arrives, try again every minute instead of every hour.
            await Task.Delay(Html is null ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(1), stoppingToken);
        }
    }

    public static IResult Page(HttpContext context, AboutPage about)
    {
        if (about.Html is not { } page) return Results.NotFound();
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Results.Text(page, "text/html; charset=utf-8", Encoding.UTF8);
    }

    [GeneratedRegex("<script\\b.*?</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Script();
}
