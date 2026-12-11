using Utilities;

namespace UseCases.OutputPorts.Releases;

/// <summary>
/// Reads what changed between two releases from where they are tagged (GitHub, #573). Never throws for a
/// failed read: the release notes try again on their next run.
/// </summary>
public interface IReleaseHistoryReader
{
    /// <summary>Every tag of the repository, in no particular order.</summary>
    Task<Result<IReadOnlyList<string>>> ReadTagsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The changes after <paramref name="fromTag"/> up to and including <paramref name="toTag"/>, oldest
    /// first: one per pull request merged, with the issues it closes, or one per commit made without one.
    /// Merge commits are left out.
    /// </summary>
    Task<Result<IReadOnlyList<ReleaseChange>>> ReadChangesAsync(string fromTag, string toTag, CancellationToken cancellationToken = default);
}

/// <summary>One change between two releases.</summary>
/// <param name="PullRequestNumber">The pull request it was merged with; null for a commit made without one.</param>
/// <param name="Title">The pull request's title, or the commit's first line.</param>
/// <param name="Body">The pull request's description, or the rest of the commit message.</param>
/// <param name="AuthorIsBot">Whether a bot opened it (Dependabot, Renovate).</param>
/// <param name="ClosedIssues">The issues it says it closes, as their authors wrote them: what members asked for.</param>
public sealed record ReleaseChange(
    int? PullRequestNumber,
    string Title,
    string? Body,
    string? AuthorLogin,
    bool AuthorIsBot,
    IReadOnlyList<string> Labels,
    IReadOnlyList<ReleaseIssue> ClosedIssues);

public sealed record ReleaseIssue(int Number, string Title, string? Body);

public static class ReleaseHistoryErrorCodes
{
    /// <summary>GitHub could not be reached, or answered with a server error.</summary>
    public const string Unreachable = "release_history.unreachable";

    /// <summary>A version has no tag on GitHub: built locally, or tagged after the image was built and deleted.</summary>
    public const string TagNotFound = "release_history.tag_not_found";

    /// <summary>GitHub's hourly allowance of reads is spent; a token raises it.</summary>
    public const string RateLimited = "release_history.rate_limited";
}
