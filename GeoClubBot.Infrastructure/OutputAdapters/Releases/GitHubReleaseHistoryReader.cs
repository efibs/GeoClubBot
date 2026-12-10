using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Releases;
using Utilities;

namespace Infrastructure.OutputAdapters.Releases;

/// <summary>
/// Reads what changed between two releases from GitHub's public REST API (#573): the commits between the two
/// tags (<c>/compare</c>), the pull request each was merged with, found by the <c>(#123)</c> GitHub puts at the
/// end of a squash commit's title, and the issues that pull request says it closes. Merge commits, such as the
/// release's own merge into <c>master</c>, are left out.
///
/// The repository is public, so no token is needed: GitHub allows 60 reads an hour without one and a release
/// takes about two per change. A release's changes, and each pull request read, are kept for
/// <see cref="CacheDuration"/>, so a retry or a Regenerate reads nothing again, and a release too big for one
/// hour's allowance is read over several. Never throws for a failed read.
/// </summary>
public sealed partial class GitHubReleaseHistoryReader(
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    IOptions<ReleaseNotesConfiguration> configuration,
    ILogger<GitHubReleaseHistoryReader> logger) : IReleaseHistoryReader
{
    public const string HttpClientName = "GitHub";

    /// <summary>A release's changes stay as they were; hours spare GitHub's allowance across retries.</summary>
    public static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);

    /// <summary>GitHub's largest page.</summary>
    private const int PageSize = 100;

    /// <summary>Pages read at most: a thousand commits or tags, far beyond any release here.</summary>
    private const int MaxPages = 10;

    /// <summary>Issues read per pull request at most; more are noise.</summary>
    private const int MaxIssuesPerPullRequest = 3;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Result<IReadOnlyList<string>>> ReadTagsAsync(CancellationToken cancellationToken = default)
    {
        var tags = new List<string>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var read = await GetAsync<List<TagDto>>(
                    string.Create(CultureInfo.InvariantCulture, $"{RepositoryPath}/tags?per_page={PageSize}&page={page}"),
                    cancellationToken)
                .ConfigureAwait(false);
            if (read.IsFailure)
            {
                return read.Error;
            }

            tags.AddRange(read.Value.Select(tag => tag.Name).Where(name => !string.IsNullOrWhiteSpace(name))!);
            if (read.Value.Count < PageSize)
            {
                break;
            }
        }

        return tags;
    }

    public async Task<Result<IReadOnlyList<ReleaseChange>>> ReadChangesAsync(string fromTag, string toTag, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fromTag);
        ArgumentException.ThrowIfNullOrWhiteSpace(toTag);

        var key = $"release-changes:{configuration.Value.GitHubRepository}:{fromTag}...{toTag}";
        if (cache.TryGetValue(key, out IReadOnlyList<ReleaseChange>? cached) && cached is not null)
        {
            return Result<IReadOnlyList<ReleaseChange>>.Success(cached);
        }

        var commits = await ReadCommitsAsync(fromTag, toTag, cancellationToken).ConfigureAwait(false);
        if (commits.IsFailure)
        {
            return commits.Error;
        }

        var changes = new List<ReleaseChange>();
        var seenPullRequests = new HashSet<int>();
        foreach (var commit in commits.Value)
        {
            if (commit.Parents is { Count: > 1 })
            {
                continue;
            }

            var message = commit.Commit?.Message ?? string.Empty;
            var title = FirstLine(message);
            if (PullRequestNumberOf(title) is not { } number)
            {
                changes.Add(new ReleaseChange(null, title, RestOf(message), commit.Author?.Login,
                    IsBot(commit.Author), [], []));
                continue;
            }

            if (!seenPullRequests.Add(number))
            {
                continue;
            }

            var pullRequest = await ReadPullRequestAsync(number, title, commit, cancellationToken).ConfigureAwait(false);
            if (pullRequest.IsFailure)
            {
                return pullRequest.Error;
            }

            changes.Add(pullRequest.Value);
        }

        cache.Set(key, (IReadOnlyList<ReleaseChange>)changes, CacheDuration);
        LogRead(logger, fromTag, toTag, changes.Count);
        return changes;
    }

    /// <summary>The number GitHub appends to a squash commit's title: the last <c>(#n)</c> of it.</summary>
    public static int? PullRequestNumberOf(string title)
    {
        var match = TrailingNumber().Match(title);
        return match.Success ? int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// The issues a pull request closes: those its description names with a closing keyword ("Closes #568"), and
    /// those its title names ("… (#568)"), as the titles here carry the issue they implement. Its own number is
    /// no issue.
    /// </summary>
    public static IReadOnlyList<int> ClosedIssueNumbersOf(int pullRequestNumber, string title, string? body)
    {
        var numbers = new List<int>();
        foreach (Match match in ClosingKeyword().Matches(body ?? string.Empty))
        {
            numbers.Add(int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture));
        }

        foreach (Match match in TitleNumber().Matches(title))
        {
            numbers.Add(int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture));
        }

        return numbers.Where(number => number != pullRequestNumber).Distinct().Take(MaxIssuesPerPullRequest).ToList();
    }

    private string RepositoryPath => $"repos/{configuration.Value.GitHubRepository}";

    private async Task<Result<List<CommitDto>>> ReadCommitsAsync(string fromTag, string toTag, CancellationToken cancellationToken)
    {
        var commits = new List<CommitDto>();
        for (var page = 1; page <= MaxPages; page++)
        {
            var read = await GetAsync<CompareDto>(
                    string.Create(CultureInfo.InvariantCulture,
                        $"{RepositoryPath}/compare/{Uri.EscapeDataString(fromTag)}...{Uri.EscapeDataString(toTag)}?per_page={PageSize}&page={page}"),
                    cancellationToken)
                .ConfigureAwait(false);
            if (read.IsFailure)
            {
                return read.Error.Code == ReleaseHistoryErrorCodes.TagNotFound
                    ? Error.NotFound(ReleaseHistoryErrorCodes.TagNotFound,
                        $"{fromTag} or {toTag} is not tagged on GitHub ({configuration.Value.GitHubRepository}).")
                    : read.Error;
            }

            var pageCommits = read.Value.Commits ?? [];
            commits.AddRange(pageCommits);
            if (pageCommits.Count < PageSize || commits.Count >= read.Value.TotalCommits)
            {
                break;
            }
        }

        return commits;
    }

    /// <summary>
    /// Each pull request is kept on its own too: a release whose reads exceed GitHub's hourly allowance is read a
    /// part per hour instead of starting over every time.
    /// </summary>
    private async Task<Result<ReleaseChange>> ReadPullRequestAsync(int number, string commitTitle, CommitDto commit, CancellationToken cancellationToken)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"release-pull-request:{configuration.Value.GitHubRepository}:{number}");
        if (cache.TryGetValue(key, out ReleaseChange? cached) && cached is not null)
        {
            return cached;
        }

        var read = await ReadPullRequestUncachedAsync(number, commitTitle, commit, cancellationToken).ConfigureAwait(false);
        if (read.IsSuccess)
        {
            cache.Set(key, read.Value, CacheDuration);
        }

        return read;
    }

    private async Task<Result<ReleaseChange>> ReadPullRequestUncachedAsync(int number, string commitTitle, CommitDto commit, CancellationToken cancellationToken)
    {
        var read = await GetAsync<PullRequestDto>(
                string.Create(CultureInfo.InvariantCulture, $"{RepositoryPath}/pulls/{number}"),
                cancellationToken)
            .ConfigureAwait(false);
        if (read.IsFailure)
        {
            if (read.Error.Code != ReleaseHistoryErrorCodes.TagNotFound)
            {
                return read.Error;
            }

            // Not a pull request after all (a number typed into a commit title): the commit is the change.
            var message = commit.Commit?.Message ?? string.Empty;
            return new ReleaseChange(null, commitTitle, RestOf(message), commit.Author?.Login, IsBot(commit.Author), [], []);
        }

        var pullRequest = read.Value;
        var issues = new List<ReleaseIssue>();
        foreach (var issueNumber in ClosedIssueNumbersOf(number, pullRequest.Title ?? commitTitle, pullRequest.Body))
        {
            var issue = await GetAsync<IssueDto>(
                    string.Create(CultureInfo.InvariantCulture, $"{RepositoryPath}/issues/{issueNumber}"),
                    cancellationToken)
                .ConfigureAwait(false);
            if (issue.IsFailure)
            {
                if (issue.Error.Code == ReleaseHistoryErrorCodes.TagNotFound)
                {
                    continue;
                }

                return issue.Error;
            }

            // The issues endpoint serves pull requests too; one named in a title is no issue a member wrote.
            if (issue.Value.PullRequest is null && !string.IsNullOrWhiteSpace(issue.Value.Title))
            {
                issues.Add(new ReleaseIssue(issueNumber, issue.Value.Title!, issue.Value.Body));
            }
        }

        return new ReleaseChange(
            number,
            pullRequest.Title ?? commitTitle,
            pullRequest.Body,
            pullRequest.User?.Login,
            IsBot(pullRequest.User),
            pullRequest.Labels?.Select(label => label.Name).OfType<string>().ToList() ?? [],
            issues);
    }

    /// <summary>
    /// One GET. A 404 comes back as <see cref="ReleaseHistoryErrorCodes.TagNotFound"/>, for the caller to name what
    /// was missing; an exhausted allowance as <see cref="ReleaseHistoryErrorCodes.RateLimited"/>.
    /// </summary>
    private async Task<Result<T>> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (!string.IsNullOrWhiteSpace(configuration.Value.GitHubToken))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", configuration.Value.GitHubToken);
            }

            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return Error.NotFound(ReleaseHistoryErrorCodes.TagNotFound, $"GitHub has no {path}.");
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests
                || (response.StatusCode == HttpStatusCode.Forbidden
                    && response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining)
                    && remaining.FirstOrDefault() == "0"))
            {
                LogRateLimited(logger);
                return Error.Unexpected(ReleaseHistoryErrorCodes.RateLimited,
                    "GitHub's hourly allowance of reads is spent; the next run tries again.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Error.Unexpected(ReleaseHistoryErrorCodes.Unreachable,
                    string.Create(CultureInfo.InvariantCulture, $"GitHub answered {(int)response.StatusCode} for {path}."));
            }

            var value = await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false);
            return value is null
                ? Error.Unexpected(ReleaseHistoryErrorCodes.Unreachable, $"GitHub answered nothing for {path}.")
                : value;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogUnreachable(logger, exception, path);
            return Error.Unexpected(ReleaseHistoryErrorCodes.Unreachable, "GitHub could not be reached.");
        }
    }

    private static bool IsBot(UserDto? user) =>
        user is not null
        && (string.Equals(user.Type, "Bot", StringComparison.OrdinalIgnoreCase)
            || (user.Login?.EndsWith("[bot]", StringComparison.OrdinalIgnoreCase) ?? false));

    private static string FirstLine(string message)
    {
        var end = message.IndexOf('\n', StringComparison.Ordinal);
        return (end < 0 ? message : message[..end]).Trim();
    }

    private static string? RestOf(string message)
    {
        var end = message.IndexOf('\n', StringComparison.Ordinal);
        var rest = end < 0 ? string.Empty : message[(end + 1)..].Trim();
        return rest.Length == 0 ? null : rest;
    }

    [GeneratedRegex(@"\(#(?<number>\d+)\)\s*$")]
    private static partial Regex TrailingNumber();

    [GeneratedRegex(@"\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\s*:?\s+#(?<number>\d+)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ClosingKeyword();

    [GeneratedRegex(@"\(#(?<number>\d+)\)")]
    private static partial Regex TitleNumber();

    [LoggerMessage(LogLevel.Information, "Release notes: read {Count} changes from {From} to {To} on GitHub.")]
    static partial void LogRead(ILogger logger, string from, string to, int count);

    [LoggerMessage(LogLevel.Warning, "Release notes: GitHub's hourly allowance of reads is spent.")]
    static partial void LogRateLimited(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "Release notes: GitHub could not be reached for {Path}.")]
    static partial void LogUnreachable(ILogger logger, Exception exception, string path);

    private sealed record TagDto(string? Name);

    private sealed record CompareDto(
        [property: JsonPropertyName("total_commits")] int TotalCommits,
        List<CommitDto>? Commits);

    private sealed record CommitDto(CommitDetailsDto? Commit, UserDto? Author, List<ParentDto>? Parents);

    private sealed record CommitDetailsDto(string? Message);

    private sealed record ParentDto(string? Sha);

    private sealed record UserDto(string? Login, string? Type);

    private sealed record LabelDto(string? Name);

    private sealed record PullRequestDto(string? Title, string? Body, UserDto? User, List<LabelDto>? Labels);

    private sealed record IssueDto(
        string? Title,
        string? Body,
        [property: JsonPropertyName("pull_request")] JsonElement? PullRequest);
}
