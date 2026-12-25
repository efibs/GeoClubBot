using System.Globalization;

namespace Infrastructure.OutputAdapters.Http;

/// <summary>
/// Reads each response to its end before handing it on, and gives up on one whose body does not arrive
/// within <paramref name="bodyTimeout"/> of its headers.
///
/// Refit asks for a response as soon as its headers are in, and reads the body afterwards. Everything
/// that bounds a request — the client's timeout, the resilience pipeline's attempt timeout — stops
/// counting at the headers, so nothing bounded the body. OpenRouter opens a chat completion's response
/// at once and keeps it open with blank padding while the model works: on 2026-11-11 nemotron-3-ultra
/// stopped answering mid-request and the response stayed open for 57 minutes, then ended empty. In the
/// bot that is a member watching "is typing" for an hour and one of the answer slots held all that time.
///
/// Registered outside the resilience pipeline, on purpose twice over: the body is read while the
/// client's overall timeout still counts, which that timeout's description always promised; and the
/// pipeline's retry never sees the failure, because sending the same request to the same stalled model
/// would spend the provider's daily requests on waiting again. The caller is told with
/// <see cref="ResponseBodyTimeoutException"/> and decides: the chat client reports it as the model's
/// failure, so the answer asks other models.
///
/// A request may bring a limit of its own (<see cref="TimeoutProperty"/>, #693), which replaces
/// <paramref name="bodyTimeout"/> and counts from the moment it is sent, waiting for the headers included.
/// </summary>
/// <param name="bodyTimeout">Longest a body may take once its headers have arrived (<c>AI:ResponseTimeoutSeconds</c>).</param>
/// <param name="clock">Times the deadline; the system clock when null.</param>
public sealed class ResponseBodyDeadlineHandler(TimeSpan bodyTimeout, TimeProvider? clock = null) : DelegatingHandler
{
    /// <summary>The request option (a <see cref="TimeSpan"/>) holding a request's own limit.</summary>
    public const string TimeoutProperty = "GeoClubBot.RequestTimeout";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var ownTimeout = ReadOwnTimeout(request);

        using var deadline = new CancellationTokenSource(ownTimeout ?? Timeout.InfiniteTimeSpan, clock ?? TimeProvider.System);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, either.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDeadline(exception, deadline, cancellationToken))
        {
            throw new ResponseBodyTimeoutException(
                $"{request.RequestUri?.Host} had not begun to answer after {ownTimeout?.TotalSeconds:0} s.", exception);
        }

        if (ownTimeout is null)
        {
            deadline.CancelAfter(bodyTimeout);
        }

        // Copied into a buffer of our own rather than the content's, whose fill cannot be seen when the
        // read is cut off: how much had arrived tells a model still working from one that is stuck.
        var received = new MemoryStream();
        try
        {
            await response.Content.CopyToAsync(received, either.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsDeadline(exception, deadline, cancellationToken))
        {
            // Disposing it closes the connection: nothing is left reading a body nobody waits for.
            response.Dispose();
            throw new ResponseBodyTimeoutException(
                $"{request.RequestUri?.Host} began to answer and had not finished after {(ownTimeout ?? bodyTimeout).TotalSeconds:0} s. {Describe(received)}",
                exception);
        }
        catch
        {
            response.Dispose();
            throw;
        }

        var streamed = response.Content;
        var whole = new ByteArrayContent(received.GetBuffer(), 0, (int)received.Length);
        foreach (var header in streamed.Headers)
        {
            whole.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        response.Content = whole;
        streamed.Dispose();
        return response;
    }

    private static TimeSpan? ReadOwnTimeout(HttpRequestMessage request) =>
        ((IDictionary<string, object?>)request.Options).TryGetValue(TimeoutProperty, out var value) ? value as TimeSpan? : null;

    /// <summary>What had arrived, blank padding told apart: the provider sends it while the model works.</summary>
    private static string Describe(MemoryStream received)
    {
        var bytes = received.GetBuffer().AsSpan(0, (int)received.Length);
        var padding = 0;
        foreach (var value in bytes)
        {
            if (value is (byte)' ' or (byte)'\n' or (byte)'\r' or (byte)'\t')
            {
                padding++;
            }
        }

        return padding == bytes.Length
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes.Length} bytes had arrived, all of them blank padding.")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes.Length} bytes had arrived, {padding} of them blank.");
    }

    /// <summary>
    /// Whether the read ended because this handler's deadline passed, and not because the caller gave up
    /// or the client's own timeout fired — those stay what they were. A cancelled read can surface as
    /// the connection it closed, so a transport error after the deadline is the deadline too.
    /// </summary>
    private static bool IsDeadline(Exception exception, CancellationTokenSource deadline, CancellationToken cancellationToken) =>
        deadline.IsCancellationRequested
        && !cancellationToken.IsCancellationRequested
        && exception is OperationCanceledException or HttpRequestException or IOException;
}
