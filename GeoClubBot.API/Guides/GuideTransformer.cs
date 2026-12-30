using Microsoft.Net.Http.Headers;
using Yarp.ReverseProxy.Forwarder;

namespace GeoClubBot.Guides;

/// <summary>
/// What changes between the browser and a guide: the guide learns who is asking and nothing it could use
/// against them (their Discord token, the ticket), and its answers stay out of shared caches.
/// </summary>
public sealed class GuideTransformer(ulong discordUserId, PathString path) : HttpTransformer
{
    public const string UserIdHeader = "X-Guide-User-Id";

    private const string GuideHeaderPrefix = "X-Guide-";

    public override async ValueTask TransformRequestAsync(
        HttpContext httpContext,
        HttpRequestMessage proxyRequest,
        string destinationPrefix,
        CancellationToken cancellationToken)
    {
        await base.TransformRequestAsync(httpContext, proxyRequest, destinationPrefix, cancellationToken).ConfigureAwait(false);

        proxyRequest.RequestUri = RequestUtilities.MakeDestinationAddress(destinationPrefix, path, httpContext.Request.QueryString);

        var headers = proxyRequest.Headers;
        headers.Host = null;
        headers.Remove(HeaderNames.Authorization);
        headers.Remove(HeaderNames.Cookie);
        headers.Remove(HeaderNames.Referer);
        foreach (var name in headers.Select(h => h.Key)
                     .Where(name => name.StartsWith(GuideHeaderPrefix, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            headers.Remove(name);
        }

        headers.Add(UserIdHeader, discordUserId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public override async ValueTask<bool> TransformResponseAsync(
        HttpContext httpContext,
        HttpResponseMessage? proxyResponse,
        CancellationToken cancellationToken)
    {
        var hasBody = await base.TransformResponseAsync(httpContext, proxyResponse, cancellationToken).ConfigureAwait(false);

        // Discord's proxy runs on a CDN, which would keep a picture for everyone who knows its address.
        var response = httpContext.Response;
        var caching = response.GetTypedHeaders().CacheControl ?? new CacheControlHeaderValue();
        caching.Public = false;
        caching.Private = true;
        caching.SharedMaxAge = null;
        response.GetTypedHeaders().CacheControl = caching;

        // A guide's cookies would be the whole dashboard's.
        response.Headers.Remove(HeaderNames.SetCookie);
        GuideEndpoints.AllowFraming(response);

        return hasBody;
    }
}
