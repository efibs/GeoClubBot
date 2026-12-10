using System.Net;
using System.Text;
using Configuration;
using FluentAssertions;
using Infrastructure.OutputAdapters.Releases;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.Releases;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Releases;

/// <summary>
/// What changed between two releases, read from GitHub's public API (#573): squash commits lead to their pull
/// request and the issues it closes; the release's merge commit is no change. Shapes as GitHub serves them
/// (checked against efibs/GeoClubBot's 0.26.1...0.26.2 on 2026-12-10).
/// </summary>
public sealed class GitHubReleaseHistoryReaderTests
{
    private const string Repo = "/repos/efibs/GeoClubBot";

    private readonly StubGitHub _github = new();
    private readonly ReleaseNotesConfiguration _settings = new() { Schedule = "0 0/30 * ? * * *" };
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());

    [Fact]
    public async Task Reads_each_pull_request_with_the_issues_it_closes_and_leaves_out_merge_commits()
    {
        _github
            .On($"{Repo}/compare/0.26.1...0.26.2?per_page=100&page=1", """
                {
                  "total_commits": 4,
                  "commits": [
                    { "commit": { "message": "Tell members why a command failed instead of only logging it (#568) (#570)\n\n* Reply privately" },
                      "author": { "login": "efibs", "type": "User" }, "parents": [ { "sha": "a" } ] },
                    { "commit": { "message": "Bump Quartz from 4.8.1 to 4.9.2 (#563)" },
                      "author": { "login": "dependabot[bot]", "type": "Bot" }, "parents": [ { "sha": "b" } ] },
                    { "commit": { "message": "Fix a typo in the manual\n\nSpotted by a member." },
                      "author": null, "parents": [ { "sha": "c" } ] },
                    { "commit": { "message": "Release 0.26.2" },
                      "author": { "login": "efibs", "type": "User" }, "parents": [ { "sha": "d" }, { "sha": "e" } ] }
                  ]
                }
                """)
            .On($"{Repo}/pulls/570", """
                { "title": "Tell members why a command failed instead of only logging it (#568)",
                  "body": "Closes #568.\n\n## Problem\nIt said nothing.",
                  "user": { "login": "efibs", "type": "User" }, "labels": [] }
                """)
            .On($"{Repo}/issues/568", """
                { "title": "Bad validation error message", "body": "It just said internal server error." }
                """)
            .On($"{Repo}/pulls/563", """
                { "title": "Bump Quartz from 4.8.1 to 4.9.2", "body": "Bumps Quartz.",
                  "user": { "login": "dependabot[bot]", "type": "Bot" }, "labels": [ { "name": "dependencies" }, { "name": ".NET" } ] }
                """);

        var changes = await Reader().ReadChangesAsync("0.26.1", "0.26.2");

        changes.IsSuccess.Should().BeTrue();
        changes.Value.Should().BeEquivalentTo(new[]
        {
            new ReleaseChange(570, "Tell members why a command failed instead of only logging it (#568)",
                "Closes #568.\n\n## Problem\nIt said nothing.", "efibs", false, [],
                [new ReleaseIssue(568, "Bad validation error message", "It just said internal server error.")]),
            new ReleaseChange(563, "Bump Quartz from 4.8.1 to 4.9.2", "Bumps Quartz.", "dependabot[bot]", true,
                ["dependencies", ".NET"], []),
            new ReleaseChange(null, "Fix a typo in the manual", "Spotted by a member.", null, false, [], [])
        }, options => options.WithStrictOrdering());
    }

    [Fact]
    public async Task A_number_in_a_title_that_is_a_pull_request_is_no_issue()
    {
        _github
            .On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=1", """
                { "total_commits": 1, "commits": [ { "commit": { "message": "Follow-up to (#12) (#14)" }, "parents": [ { "sha": "a" } ] } ] }
                """)
            .On($"{Repo}/pulls/14", """{ "title": "Follow-up to (#12)", "body": null, "user": null, "labels": null }""")
            .On($"{Repo}/issues/12", """{ "title": "The first part", "body": "", "pull_request": { "url": "x" } }""");

        var changes = await Reader().ReadChangesAsync("0.1.0", "0.2.0");

        changes.Value.Should().ContainSingle().Which.ClosedIssues.Should().BeEmpty();
    }

    [Fact]
    public async Task A_number_that_is_no_pull_request_leaves_the_commit_as_the_change()
    {
        _github
            .On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=1", """
                { "total_commits": 1, "commits": [ { "commit": { "message": "Handle size (#9)\n\nDetails." }, "parents": [ { "sha": "a" } ] } ] }
                """);

        var changes = await Reader().ReadChangesAsync("0.1.0", "0.2.0");

        changes.Value.Should().ContainSingle().Which.Should().Be(new ReleaseChange(null, "Handle size (#9)", "Details.", null, false, [], []));
    }

    [Fact]
    public async Task Reads_further_pages_of_a_long_comparison()
    {
        var firstPage = string.Join(',', Enumerable.Range(1, 100)
            .Select(i => $$"""{ "commit": { "message": "Change {{i}}" }, "parents": [ { "sha": "a" } ] }"""));
        _github
            .On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=1", $$"""{ "total_commits": 101, "commits": [ {{firstPage}} ] }""")
            .On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=2", """
                { "total_commits": 101, "commits": [ { "commit": { "message": "Change 101" }, "parents": [ { "sha": "a" } ] } ] }
                """);

        var changes = await Reader().ReadChangesAsync("0.1.0", "0.2.0");

        changes.Value.Should().HaveCount(101);
    }

    [Fact]
    public async Task Reads_a_release_once()
    {
        _github.On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=1", """
            { "total_commits": 1, "commits": [ { "commit": { "message": "Change" }, "parents": [ { "sha": "a" } ] } ] }
            """);
        var reader = Reader();

        await reader.ReadChangesAsync("0.1.0", "0.2.0");
        var again = await reader.ReadChangesAsync("0.1.0", "0.2.0");

        again.Value.Should().ContainSingle();
        _github.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Pull_requests_read_before_github_ran_out_are_not_read_again()
    {
        _github
            .On($"{Repo}/compare/0.1.0...0.2.0?per_page=100&page=1", """
                { "total_commits": 2, "commits": [
                  { "commit": { "message": "One (#1)" }, "parents": [ { "sha": "a" } ] },
                  { "commit": { "message": "Two (#2)" }, "parents": [ { "sha": "b" } ] } ] }
                """)
            .On($"{Repo}/pulls/1", """{ "title": "One", "body": "" }""")
            .On($"{Repo}/pulls/2", "{}", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"));
        var reader = Reader();

        var first = await reader.ReadChangesAsync("0.1.0", "0.2.0");
        _github.On($"{Repo}/pulls/2", """{ "title": "Two", "body": "" }""");
        var second = await reader.ReadChangesAsync("0.1.0", "0.2.0");

        first.Error.Code.Should().Be(ReleaseHistoryErrorCodes.RateLimited);
        second.Value.Select(change => change.Title).Should().Equal("One", "Two");
        _github.Requests.Count(path => path == $"{Repo}/pulls/1").Should().Be(1);
    }

    [Fact]
    public async Task A_missing_tag_is_named()
    {
        var changes = await Reader().ReadChangesAsync("0.1.0", "9.9.9");

        changes.Error.Type.Should().Be(ErrorType.NotFound);
        changes.Error.Code.Should().Be(ReleaseHistoryErrorCodes.TagNotFound);
        changes.Error.Message.Should().Be("0.1.0 or 9.9.9 is not tagged on GitHub (efibs/GeoClubBot).");
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, null, ReleaseHistoryErrorCodes.RateLimited)]
    [InlineData(HttpStatusCode.Forbidden, "0", ReleaseHistoryErrorCodes.RateLimited)]
    [InlineData(HttpStatusCode.Forbidden, "12", ReleaseHistoryErrorCodes.Unreachable)]
    [InlineData(HttpStatusCode.BadGateway, null, ReleaseHistoryErrorCodes.Unreachable)]
    public async Task Tells_a_spent_allowance_from_other_failures(HttpStatusCode status, string? remaining, string code)
    {
        _github.On($"{Repo}/tags?per_page=100&page=1", "{}", status,
            remaining is null ? null : ("x-ratelimit-remaining", remaining));

        var tags = await Reader().ReadTagsAsync();

        tags.Error.Code.Should().Be(code);
    }

    [Fact]
    public async Task Never_throws_when_github_cannot_be_reached()
    {
        _github.Failure = new HttpRequestException("No route to host");

        var tags = await Reader().ReadTagsAsync();

        tags.Error.Code.Should().Be(ReleaseHistoryErrorCodes.Unreachable);
    }

    [Fact]
    public async Task Reads_every_page_of_tags_and_sends_the_token_when_set()
    {
        _settings.GitHubToken = "secret";
        var firstPage = string.Join(',', Enumerable.Range(0, 100).Select(i => $$"""{ "name": "0.{{i}}.0" }"""));
        _github
            .On($"{Repo}/tags?per_page=100&page=1", $"[{firstPage}]")
            .On($"{Repo}/tags?per_page=100&page=2", """[ { "name": "1.0.0" } ]""");

        var tags = await Reader().ReadTagsAsync();

        tags.Value.Should().HaveCount(101).And.Contain("1.0.0");
        _github.Authorizations.Should().AllBe("Bearer secret");
    }

    [Theory]
    [InlineData("Tell members why a command failed (#568) (#570)", 570)]
    [InlineData("Bump Quartz from 4.8.1 to 4.9.2 (#563)", 563)]
    [InlineData("Release 0.26.2", null)]
    [InlineData("Mention (#12) in the middle", null)]
    public void Finds_the_pull_request_number_github_appends(string title, int? expected)
    {
        GitHubReleaseHistoryReader.PullRequestNumberOf(title).Should().Be(expected);
    }

    [Theory]
    [InlineData(570, "Tell members why (#568)", "Closes #568.", new[] { 568 })]
    [InlineData(570, "Thing", "Fixes #1, resolves #2 and closes: #3. Also closes #4", new[] { 1, 2, 3 })]
    [InlineData(570, "Thing (#570)", "See #12 for context", new int[0])]
    [InlineData(510, "Ingestion outage (#503)", "fixed #503", new[] { 503 })]
    public void Finds_the_issues_a_pull_request_closes(int number, string title, string body, int[] expected)
    {
        GitHubReleaseHistoryReader.ClosedIssueNumbersOf(number, title, body).Should().Equal(expected);
    }

    private GitHubReleaseHistoryReader Reader()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(GitHubReleaseHistoryReader.HttpClientName)
            .Returns(_ => new HttpClient(_github, disposeHandler: false) { BaseAddress = new Uri("https://api.github.com/") });
        return new GitHubReleaseHistoryReader(factory, _cache, Options.Create(_settings), NullLogger<GitHubReleaseHistoryReader>.Instance);
    }

    /// <summary>GitHub by path and query; anything not set up answers 404, as GitHub does.</summary>
    private sealed class StubGitHub : HttpMessageHandler
    {
        private readonly Dictionary<string, (string Body, HttpStatusCode Status, (string Name, string Value)? Header)> _routes =
            new(StringComparer.Ordinal);

        public List<string> Requests { get; } = [];

        public List<string?> Authorizations { get; } = [];

        public Exception? Failure { get; set; }

        public StubGitHub On(string pathAndQuery, string body, HttpStatusCode status = HttpStatusCode.OK, (string, string)? header = null)
        {
            _routes[pathAndQuery] = (body, status, header);
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests.Add(path);
            Authorizations.Add(request.Headers.Authorization?.ToString());
            if (Failure is not null)
            {
                throw Failure;
            }

            if (!_routes.TryGetValue(path, out var route))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{ "message": "Not Found" }""") });
            }

            var response = new HttpResponseMessage(route.Status) { Content = new StringContent(route.Body, Encoding.UTF8, "application/json") };
            if (route.Header is { } header)
            {
                response.Headers.Add(header.Name, header.Value);
            }

            return Task.FromResult(response);
        }
    }
}
