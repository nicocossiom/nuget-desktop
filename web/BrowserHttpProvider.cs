using NuGet.Protocol;
using NuGet.Protocol.Core.Types;

namespace NuGetDesktop;

// The browser manages cookies, redirects and compression through Fetch.
sealed class BrowserHttpProvider() : ResourceProvider(typeof(HttpHandlerResource), nameof(BrowserHttpProvider))
{
    // NuGet's telemetry headers trigger a CORS preflight rejected by the search service.
    sealed class PublicGetHandler(HttpClientHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.Method != HttpMethod.Get || request.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new NotSupportedException("The web explorer only reads public HTTPS resources.");
            request.Headers.Clear();
            var response = await base.SendAsync(request, token);
            try
            {
                // NuGet.Protocol reads JSON synchronously. Browser Fetch streams are async only.
                // Archive downloads use the separate bounded streaming path in Catalog.
                await response.Content.LoadIntoBufferAsync(32 << 20, token);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }

    public override Task<Tuple<bool, INuGetResource>> TryCreate(SourceRepository source, CancellationToken token)
    {
        var handler = new HttpClientHandler();
        return Task.FromResult(Tuple.Create<bool, INuGetResource>(true, new HttpHandlerResourceV3(handler, new PublicGetHandler(handler))));
    }
}
