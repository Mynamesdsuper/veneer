using System.Net.Http;

namespace Veneer.App;

/// <summary>The one way Veneer builds an HTTP client: a timeout, a response size limit and its own User-Agent.</summary>
static class VeneerHttp
{
    public static HttpClient Create(TimeSpan? timeout = null, long buffer = 1 << 20)
    {
        var http = new HttpClient { Timeout = timeout ?? TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = buffer };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Veneer/{UpdateChecker.Current}"); // GitHub refuses requests without one
        return http;
    }
}
