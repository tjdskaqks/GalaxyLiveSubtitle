using System.Net;

namespace GalaxyLiveSubtitle.Tests.TestSupport;

internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
    : HttpMessageHandler
{
    public static StubHttpMessageHandler FromResponder(Func<HttpRequestMessage, HttpResponseMessage> responder)
        => new((request, _) => Task.FromResult(responder(request)));

    public static StubHttpMessageHandler FromRoutes(IReadOnlyDictionary<string, byte[]> routes)
        => FromResponder(request =>
        {
            var url = request.RequestUri?.ToString() ?? string.Empty;
            return routes.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => handler(request, cancellationToken);
}
