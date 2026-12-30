using System.Diagnostics;
using System.Net;
using Yarp.ReverseProxy.Forwarder;

namespace GeoClubBot.Guides;

/// <summary>The connections to the guides' containers, shared by all forwarded requests.</summary>
public sealed class GuideHttpClient : HttpMessageInvoker
{
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromSeconds(5);

    // Forwarded answers go back as they are: no redirects followed, no cookies kept, nothing unpacked.
    public GuideHttpClient() : base(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None,
        UseCookies = false,
        ActivityHeadersPropagator = new ReverseProxyPropagator(DistributedContextPropagator.Current),
        ConnectTimeout = HealthTimeout
    })
    {
    }

    /// <summary>Whether the guide answers its <c>/health</c> with a success.</summary>
    public async Task<bool> IsUpAsync(string baseUrl, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HealthTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/health");
            using var response = await SendAsync(request, timeout.Token).ConfigureAwait(false);

            return response.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException
                                  || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }
}
