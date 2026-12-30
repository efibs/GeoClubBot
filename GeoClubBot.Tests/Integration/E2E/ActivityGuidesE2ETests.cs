using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using GeoClubBot.DTOs;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using OpenTelemetry;
using OpenTelemetry.Trace;
using UseCases.OutputPorts.Discord;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Integration.E2E;

/// <summary>
/// Guides through the real host against a small guide on a real port: who gets in, what the guide
/// learns of its reader, and what the browser gets back.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ActivityGuidesE2ETests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Token = "reader-token";
    private const ulong ReaderId = 4242UL;
    private const ulong RoleId = 7UL;

    private readonly IDiscordMemberPermissionAccess _permissions = Substitute.For<IDiscordMemberPermissionAccess>();
    private readonly SpanCollector _spans = new();
    private readonly List<string> _seenByGuide = [];
    private WebApplication _guide = null!;
    private GeoClubBotApiFactory _baseFactory = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _guide = builder.Build();
        _guide.MapGet("/health", () => "ok");
        _guide.Map("/{**path}", async context =>
        {
            _seenByGuide.Add(string.Join('\n', context.Request.Headers.Select(h => $"{h.Key}: {h.Value}")));
            context.Response.Headers.CacheControl = "public, max-age=600, s-maxage=900";
            context.Response.Headers.SetCookie = "guide=1";
            context.Response.Headers.XFrameOptions = "DENY";
            using var body = new StreamReader(context.Request.Body);
            await context.Response.WriteAsync(
                $"{context.Request.Method} {context.Request.Path}{context.Request.QueryString} {await body.ReadToEndAsync()}");
        });
        await _guide.StartAsync();

        _baseFactory = new GeoClubBotApiFactory(fixture.ConnectionString, Guid.NewGuid());
        _factory = _baseFactory.WithWebHostBuilder(host =>
        {
            // UseSetting: Program reads this one while building, before the factory's configuration is added.
            host.UseSetting("DiscordActivity:Enabled", "true");
            host.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DiscordActivity:Enabled"] = "true",
                ["DiscordActivity:Guides:0:Key"] = "example",
                ["DiscordActivity:Guides:0:Name"] = "Example guide",
                ["DiscordActivity:Guides:0:BaseUrl"] = _guide.Urls.Single(),
                ["DiscordActivity:Guides:0:RoleIds:0"] = RoleId.ToString()
            }));
            host.ConfigureTestServices(services =>
            {
                var oauth = Substitute.For<IDiscordOAuthService>();
                oauth.GetUserIdAsync(Token, Arg.Any<CancellationToken>()).Returns(Result<ulong>.Success(ReaderId));
                services.RemoveAll<IDiscordOAuthService>();
                services.AddSingleton(oauth);
                services.RemoveAll<IDiscordMemberPermissionAccess>();
                services.AddSingleton(_permissions);
                services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(_spans));
            });
        });
        _client = _factory.CreateClient();
        SetRole(true);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _baseFactory.DisposeAsync();
        await _guide.DisposeAsync();
    }

    private void SetRole(bool held) => _permissions
        .IsAdministratorOrHasAnyRoleAsync(ReaderId, Arg.Is<IReadOnlyCollection<ulong>>(roles => roles.Contains(RoleId)), Arg.Any<CancellationToken>())
        .Returns(held);

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, $"/api/v1/activity{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return await _client.SendAsync(request);
    }

    private async Task<string> OpenAsync()
    {
        using var response = await SendAsync(HttpMethod.Post, "/guides/example/session");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return $"/api/v1/activity{(await response.Content.ReadFromJsonAsync<GuideSessionDto>())!.Path}";
    }

    [Fact]
    public async Task Me_lists_the_guide_only_for_its_readers()
    {
        using var asReader = await SendAsync(HttpMethod.Get, "/me");
        (await asReader.Content.ReadFromJsonAsync<MeDto>())!.Guides.Should().Equal(new GuideDto("example", "Example guide"));

        SetRole(false);
        using var asStranger = await SendAsync(HttpMethod.Get, "/me");
        (await asStranger.Content.ReadAsStringAsync()).Should().Contain("\"guides\":[]").And.NotContain("Example guide");
    }

    [Fact]
    public async Task Opening_needs_a_login_and_the_role()
    {
        (await _client.PostAsync("/api/v1/activity/guides/example/session", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendAsync(HttpMethod.Post, "/guides/unknown/session")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        SetRole(false);
        (await SendAsync(HttpMethod.Post, "/guides/example/session")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Requests_reach_the_guide_unchanged_but_without_the_readers_secrets()
    {
        var address = await OpenAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{address}api/a%20b?q=x%26y&n=1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        request.Headers.Add("Cookie", "session=secret");
        request.Headers.Add("X-Guide-User-Id", "1");
        request.Headers.Add("x-guide-admin", "yes");
        request.Headers.Referrer = new Uri($"http://localhost{address}");
        request.Content = new FormUrlEncodedContent([new("note", "hello")]);

        using var response = await _client.SendAsync(request);

        (await response.Content.ReadAsStringAsync()).Should().Be("POST /api/a%20b?q=x%26y&n=1 note=hello");
        var seen = _seenByGuide.Should().ContainSingle().Which;
        seen.Should().Contain($"X-Guide-User-Id: {ReaderId}");
        seen.Should().NotContainAny(Token, "secret", "x-guide-admin", address.Split('/')[^2]);
    }

    [Fact]
    public async Task Answers_can_be_framed_and_stay_out_of_shared_caches()
    {
        using var response = await _client.GetAsync($"{await OpenAsync()}photos/a.jpg");

        response.Headers.CacheControl!.Private.Should().BeTrue();
        response.Headers.CacheControl.Public.Should().BeFalse();
        response.Headers.CacheControl.SharedMaxAge.Should().BeNull();
        response.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromMinutes(10));
        response.Headers.Contains("X-Frame-Options").Should().BeFalse();
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
        response.Headers.GetValues("Content-Security-Policy").Should().ContainSingle().Which.Should().StartWith("frame-ancestors 'self' https://discord.com");
    }

    [Fact]
    public async Task Losing_the_role_closes_an_open_guide_at_once()
    {
        var address = await OpenAsync();
        (await _client.GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.OK);

        SetRole(false);

        (await _client.GetAsync(address)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        _seenByGuide.Should().ContainSingle();
    }

    [Fact]
    public async Task A_made_up_ticket_is_refused()
    {
        (await _client.GetAsync("/api/v1/activity/guides/example/s/made-up/")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        _seenByGuide.Should().BeEmpty();
    }

    [Fact]
    public async Task A_guide_that_is_down_is_reported_when_opening_it()
    {
        await _guide.StopAsync();

        using var response = await SendAsync(HttpMethod.Post, "/guides/example/session");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Example guide is not available right now");
    }

    [Fact]
    public async Task Traces_do_not_show_the_ticket()
    {
        var address = await OpenAsync();
        await _client.GetAsync($"{address}page");

        await Task.Delay(200); // the server's span ends after the answer has been read
        var tags = _spans.Tags();
        tags.Should().Contain("/guides/example/s/-/page");
        tags.Should().NotContain(address.Split('/')[^2]);
    }

    private sealed class SpanCollector : BaseProcessor<Activity>
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _tags = [];

        public override void OnEnd(Activity data) =>
            _tags.Enqueue($"{data.DisplayName} {string.Join(' ', data.TagObjects.Select(t => $"{t.Key}={t.Value}"))}");

        public string Tags() => string.Join('\n', _tags);
    }
}
