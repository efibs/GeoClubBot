using System.Text.RegularExpressions;
using UseCases.OutputPorts.Releases;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>
/// The changes of a release as the notes see them (#573): those members might notice, and how many
/// dependency updates there were. Dependency updates are never shown one by one, so they never reach the
/// AI either; the notes give them one line. Release pull requests (dev into master) are no change at all.
/// </summary>
public sealed partial record ReleaseChangeSet(IReadOnlyList<ReleaseChange> Changes, int DependencyUpdates)
{
    public bool IsEmpty => Changes.Count == 0 && DependencyUpdates == 0;

    public static ReleaseChangeSet From(IEnumerable<ReleaseChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var kept = new List<ReleaseChange>();
        var dependencyUpdates = 0;
        foreach (var change in changes)
        {
            if (IsRelease(change))
            {
                continue;
            }

            if (IsDependencyUpdate(change))
            {
                dependencyUpdates++;
                continue;
            }

            kept.Add(change);
        }

        return new ReleaseChangeSet(kept, dependencyUpdates);
    }

    /// <summary>
    /// Opened by Dependabot or Renovate, labelled <c>dependencies</c>, or titled as Dependabot titles its
    /// pull requests ("Bump Quartz from 4.8.1 to 4.9.2"), which covers one merged by hand.
    /// </summary>
    public static bool IsDependencyUpdate(ReleaseChange change)
    {
        ArgumentNullException.ThrowIfNull(change);

        if (change.AuthorIsBot && change.AuthorLogin is { } login
            && (login.Contains("dependabot", StringComparison.OrdinalIgnoreCase)
                || login.Contains("renovate", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return change.Labels.Any(label => label.Equals("dependencies", StringComparison.OrdinalIgnoreCase))
               || BumpTitle().IsMatch(change.Title);
    }

    /// <summary>The pull request that took <c>dev</c> into <c>master</c> for a release: "Release 0.26.2".</summary>
    public static bool IsRelease(ReleaseChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return ReleaseTitle().IsMatch(change.Title);
    }

    [GeneratedRegex(@"^\s*(?:\[[^\]]*\]\s*)?(?:chore\(deps[^)]*\):\s*)?Bump\s", RegexOptions.IgnoreCase)]
    private static partial Regex BumpTitle();

    [GeneratedRegex(@"^\s*Release\s+v?\d+\.\d+\.\d+\S*\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ReleaseTitle();
}
