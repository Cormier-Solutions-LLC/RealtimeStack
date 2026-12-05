using Microsoft.Extensions.Configuration;
using RealtimeStack.Accounts;

namespace RealtimeStack.Accounts.Tests;

public class AdminConsoleTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
    private static AdminLogEntry Entry(string id, int minutes, string level, string source, string? actor = null) =>
        new(id, At.AddMinutes(minutes), level, source, actor, $"message {id}", new() { ["subject"] = $"usr-{id}" });

    [Fact] public void LogMergeKeepsOneOrderAcrossConsoleAuditAndGatewayPages()
    {
        var local = new[] { Entry("l1", 5, "audit", "accounts.admin", "Owner"), Entry("l2", 1, "audit", "accounts.admin", "Owner") };
        var remote = new[] { Entry("r1", 4, "info", "RealtimeStack"), Entry("r2", 2, "error", "RealtimeStack") };
        Assert.Equal(["l1", "r1", "r2", "l2"], AdminLogQuery.Merge(local, remote, "", false, 10).Select(entry => entry.Id));
        Assert.Equal(["l1", "r1"], AdminLogQuery.Merge(local, remote, "", false, 2).Select(entry => entry.Id));
        var byLevel = new[] { local[0], local[1], remote[1], remote[0] }.ToList();
        byLevel.Sort((a, b) => AdminLogQuery.Compare(a, b, "level", false));
        Assert.Equal(["l1", "l2", "r2", "r1"], byLevel.Select(entry => entry.Id));
    }

    [Fact] public void LogSearchCoversMessageSourceActorLevelAndDetails()
    {
        var entry = Entry("x", 0, "warn", "RealtimeStack.Redis", "Owner");
        Assert.True(AdminLogQuery.Matches(entry, "redis"));
        Assert.True(AdminLogQuery.Matches(entry, "owner"));
        Assert.True(AdminLogQuery.Matches(entry, "warning"));
        Assert.True(AdminLogQuery.Matches(entry, "usr-x"));
        Assert.False(AdminLogQuery.Matches(entry, "absent"));
        Assert.Equal("System", AdminLogQuery.GroupKey(Entry("y", 0, "info", "s"), "actor"));
    }

    [Theory]
    [InlineData("https://gateway.example.org/diagnostics/v1", false, true)]
    [InlineData("http://gateway.internal:8080/diagnostics/v1", false, false)]
    [InlineData("http://gateway.internal:8080/diagnostics/v1", true, true)]
    [InlineData("https://user:pass@gateway.example.org/diagnostics/v1", false, false)]
    [InlineData("https://gateway.example.org/diagnostics/v1?x=1", false, false)]
    [InlineData("ftp://gateway.example.org", true, false)]
    [InlineData("", false, false)]
    public void GatewayAddressNeedsHttpsUnlessDeploymentAllowsHttp(string url, bool allowHttp, bool valid)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Admin:GatewayDiagnostics:AllowHttp"] = allowHttp ? "true" : "false" }).Build();
        var client = new GatewayDiagnosticsClient(null!, configuration, null!);
        Assert.Equal(valid, client.ValidateUrl(url) is null);
    }

    [Fact] public void OperatorTokensAreStrongAndNeverPrinted()
    {
        Assert.NotNull(GatewayDiagnosticsClient.ValidateToken("short"));
        Assert.NotNull(GatewayDiagnosticsClient.ValidateToken(new string('a', 20) + " " + new string('b', 20)));
        Assert.Null(GatewayDiagnosticsClient.ValidateToken(new string('a', 40)));
        Assert.DoesNotContain("secret-value", new GatewayLinkSettings("https://gateway.example.org", "secret-value", null, null).ToString(), StringComparison.Ordinal);
    }

    [Fact] public void ConsoleDocumentIsServedForEveryViewWithAStrictPolicy()
    {
        Assert.Contains("/account", AccountSite.Views);
        Assert.All(AccountSite.Views, view => Assert.StartsWith("/account", view, StringComparison.Ordinal));
        Assert.Contains("script-src 'self'", AccountSite.ContentSecurityPolicy, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-inline", AccountSite.ContentSecurityPolicy, StringComparison.Ordinal);
    }
}
