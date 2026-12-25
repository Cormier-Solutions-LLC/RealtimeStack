using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace RealtimeStack.Accounts.Tests;

public class AboutPageTests
{
    private static IConfiguration Configured(string? url) => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["About:Url"] = url }).Build();

    [Fact] public void TheAddressIsOptionalButMustBeHttps()
    {
        Assert.Null(AboutPage.Source(Configured(null)));
        Assert.Equal("https://ui.example.org/v1/public/about/realtimestack?style=/assets/common-ui.css&style=/assets/theme.css&style=/assets/about.css", AboutPage.Source(Configured("https://ui.example.org/v1/public/about/realtimestack"))!.ToString());
        Assert.Throws<InvalidOperationException>(() => AboutPage.Source(Configured("http://ui.example.org/about")));
        Assert.Throws<InvalidOperationException>(() => AboutPage.Source(Configured("https://ui.example.org/about?style=/x.css")));
    }

    [Fact] public async Task TheLastGoodCopyStaysAndScriptsAreDropped()
    {
        var source = new Uri("https://ui.example.org/about");
        using var service = new Service();
        using var about = new AboutPage(service, Configured(null), NullLogger<AboutPage>.Instance);
        service.Answer = (HttpStatusCode.ServiceUnavailable, "text/html", "down");
        await about.RefreshAsync(source, CancellationToken.None);
        Assert.Null(about.Html);
        service.Answer = (HttpStatusCode.OK, "text/html", "<head></head><h1>RealtimeStack</h1><script>added()</script>");
        await about.RefreshAsync(source, CancellationToken.None);
        Assert.Equal("<head><script src=\"/assets/display-mode.js\"></script></head><h1>RealtimeStack</h1>", about.Html);
        service.Answer = (HttpStatusCode.OK, "application/json", "{}");
        await about.RefreshAsync(source, CancellationToken.None);
        Assert.Equal("<head><script src=\"/assets/display-mode.js\"></script></head><h1>RealtimeStack</h1>", about.Html);
    }

    private sealed class Service : HttpMessageHandler, IHttpClientFactory
    {
        public (HttpStatusCode Status, string Type, string Body) Answer;
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(Answer.Status) { Content = new StringContent(Answer.Body, Encoding.UTF8, Answer.Type) });
    }
}
