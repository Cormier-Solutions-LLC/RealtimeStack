namespace RealtimeStack.Accounts;

/// <summary>Serves the console document and its same-origin assets, including the vendored Common.UI stylesheet.</summary>
public static class AccountSite
{
    /// <summary>Addressable console views. Each returns the same document; admin data is authorized by /api/admin.</summary>
    public static readonly string[] Views = ["/account", "/account/status", "/account/connections", "/account/config/gateway", "/account/config/services", "/account/logs"];

    private static readonly Dictionary<string, (string Path, string ContentType)> Assets = new(StringComparer.Ordinal)
    {
        ["favicon.ico"] = ("wwwroot/favicon.ico", "image/x-icon"),
        ["password.js"] = ("wwwroot/assets/password.js", "text/javascript; charset=utf-8"),
        ["password.css"] = ("wwwroot/assets/password.css", "text/css; charset=utf-8"),
        ["account.js"] = ("wwwroot/account.js", "text/javascript; charset=utf-8"),
        ["legacy-account.css"] = ("wwwroot/account.css", "text/css; charset=utf-8"),
        ["legacy-common-ui-tokens.css"] = ("wwwroot/common-ui-tokens.css", "text/css; charset=utf-8"),
        ["legacy-display-mode.js"] = ("wwwroot/display-mode.js", "text/javascript; charset=utf-8"),
        ["cui.js"] = ("wwwroot/assets/cui.js", "text/javascript; charset=utf-8"),
        ["display-mode.js"] = ("wwwroot/assets/display-mode.js", "text/javascript; charset=utf-8"),
        ["common-ui.css"] = ("wwwroot/assets/common-ui.css", "text/css; charset=utf-8"),
        ["theme.css"] = ("wwwroot/assets/theme.css", "text/css; charset=utf-8"),
        ["about.css"] = ("wwwroot/assets/about.css", "text/css; charset=utf-8"),
        ["account.css"] = ("wwwroot/assets/account.css", "text/css; charset=utf-8"),
    };

    public const string ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static IResult Page(HttpContext context, IWebHostEnvironment environment)
    {
        Harden(context);
        context.Response.Headers.CacheControl = "no-store";
        return Results.File(Path.Combine(environment.ContentRootPath, "wwwroot/account.html"), "text/html; charset=utf-8");
    }

    public static IResult Asset(HttpContext context, IWebHostEnvironment environment, string file)
    {
        if (!Assets.TryGetValue(file, out var asset)) return Results.NotFound();
        Harden(context);
        context.Response.Headers.CacheControl = "no-cache";
        return Results.File(Path.Combine(environment.ContentRootPath, asset.Path), asset.ContentType);
    }

    private static void Harden(HttpContext context)
    {
        context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
    }
}
