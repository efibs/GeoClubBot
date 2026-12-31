using GeoClubBot.Authentication;
using GeoClubBot.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Net.Http.Headers;
using Yarp.ReverseProxy.Forwarder;

namespace GeoClubBot.Guides;

/// <summary>
/// Opens guides and forwards their requests. Minimal endpoints rather than a controller: MVC would read
/// a form's body before it could be forwarded.
/// </summary>
public static class GuideEndpoints
{
    public const string Prefix = "/api/v1/activity/guides";

    public static void MapActivityGuides(this IEndpointRouteBuilder app)
    {
        app.MapPost($"{Prefix}/{{key}}/session", OpenAsync)
            .RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = DiscordActivityAuthenticationHandler.SchemeName });

        // Anonymous for ASP.NET: the ticket in the address says who is asking.
        app.Map($"{Prefix}/{{key}}/s/{{ticket}}/{{**path}}", ForwardAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    /// <summary>Lets Discord, and the dashboard within it, show the answer in a frame.</summary>
    public static void AllowFraming(HttpResponse response)
    {
        response.Headers.Remove(HeaderNames.XFrameOptions);
        response.Headers.ContentSecurityPolicy = $"frame-ancestors 'self' {ActivityFraming.DiscordOrigins}";
    }

    /// <summary>
    /// Splits the address of an opened guide into the guide's key and the guide's own path, which starts
    /// with a slash (empty when the address ends at the ticket).
    /// </summary>
    public static bool TryReadGuidePath(PathString path, out string key, out PathString rest)
    {
        key = string.Empty;
        rest = PathString.Empty;
        if (!path.StartsWithSegments(Prefix, out var inner) || inner.Value?.Split('/', 5) is not ["", var guide, "s", _, ..] parts)
        {
            return false;
        }

        key = guide;
        rest = parts.Length == 5 ? new PathString($"/{parts[4]}") : PathString.Empty;
        return true;
    }

    private static async Task<IResult> OpenAsync(
        string key,
        HttpContext context,
        GuideAccess access,
        GuideTickets tickets,
        GuideHttpClient client,
        CancellationToken cancellationToken)
    {
        if (context.User.GetDiscordUserId() is not { } discordUserId)
        {
            return Results.Unauthorized();
        }

        var guide = await access.FindReadableAsync(key, discordUserId, cancellationToken).ConfigureAwait(false);
        if (guide is null)
        {
            return NotFound();
        }

        // Asked here, where the dashboard can show a message: in the frame the member would see raw JSON.
        if (!await client.IsUpAsync(guide.BaseUrl, cancellationToken).ConfigureAwait(false))
        {
            return Results.Problem(
                $"{guide.Name} is not available right now. Please try again later.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new GuideSessionDto($"/guides/{guide.Key}/s/{tickets.Issue(guide.Key, discordUserId)}/"));
    }

    private static async Task ForwardAsync(
        string key,
        string ticket,
        HttpContext context,
        GuideAccess access,
        GuideTickets tickets,
        GuideHttpClient client,
        IHttpForwarder forwarder)
    {
        AllowFraming(context.Response);
        context.Response.Headers.CacheControl = "private, no-store";

        if (tickets.Read(ticket, key) is not { } discordUserId)
        {
            await Results.Problem("This guide was open for too long. Please open it again.", statusCode: StatusCodes.Status401Unauthorized)
                .ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        var guide = await access.FindReadableAsync(key, discordUserId, context.RequestAborted).ConfigureAwait(false);
        if (guide is null || !TryReadGuidePath(context.Request.Path, out _, out var path))
        {
            await NotFound().ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await forwarder
            .SendAsync(context, guide.BaseUrl, client, ForwarderRequestConfig.Empty, new GuideTransformer(discordUserId, path))
            .ConfigureAwait(false);
    }

    /// <summary>The same answer for a missing guide and a forbidden one, so that nobody learns which it is.</summary>
    private static IResult NotFound() => Results.Problem(statusCode: StatusCodes.Status404NotFound);
}
