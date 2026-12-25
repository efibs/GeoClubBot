using System.Text;
using GeoClubBot.Discord.InputAdapters.Interactions.CountryChallenges;
using UseCases.UseCases.GeoGuessrAccountLinking;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;

/// <summary>The reply to <c>/gg-account-link-admin unlink-departed</c> (#543).</summary>
public static class DepartedMembersSweepFormatter
{
    public static IReadOnlyList<string> Report(DepartedMembersSweepReport report)
    {
        var builder = new StringBuilder(report switch
        {
            { StoppedByLimit: true } => "## Members who left the server — stopped, nothing was changed\n",
            { DryRun: true } => "## Members who left the server — dry run (nothing was changed)\n",
            _ => "## Members who left the server\n",
        });

        builder.AppendLine($"Checked {Members(report.CheckedCount)} with a link or a pending request.");

        if (report.Departed.Count == 0)
        {
            builder.AppendLine("Everyone is still on the server.");
        }
        else
        {
            if (report.StoppedByLimit)
            {
                builder.AppendLine(
                    $":warning: {Members(report.Departed.Count)} look gone, more than the limit of {report.Limit}. " +
                    "Check that Discord is working and the bot watches the right server, then run this again " +
                    "with `ignore-limit: True` to go ahead.");
            }

            builder.AppendLine(report.Applied
                ? "Unlinked, and their pending requests canceled:"
                : report.StoppedByLimit ? "Look gone:" : "Would unlink, and cancel their pending requests:");

            foreach (var member in report.Departed)
            {
                builder.AppendLine($"- {Describe(member)}");
            }
        }

        if (report.Failed.Count > 0)
        {
            builder.AppendLine($":x: Failed for {Mentions(report.Failed)}; see the logs. The next sweep tries again.");
        }

        if (report.Unverifiable.Count > 0)
        {
            builder.AppendLine(
                $":grey_question: Discord could not be asked about {Mentions(report.Unverifiable)}; left alone.");
        }

        return CountryChallengesFormatter.Split([builder.ToString()]);
    }

    /// <summary>Asks before the members of a preview are unlinked (#657). Kept to one message, which a question must be.</summary>
    public static string Question(DepartedMembersSweepReport preview)
    {
        var builder = new StringBuilder(preview.Departed.Count == 1
            ? "Unlink 1 member who left the server, and cancel their pending request?"
            : $"Unlink {preview.Departed.Count} members who left the server, and cancel their pending requests?");
        builder.AppendLine(" This can't be undone.");

        foreach (var member in preview.Departed.Take(MaxNamedInQuestion))
        {
            builder.AppendLine($"- {Describe(member)}");
        }

        if (preview.Departed.Count > MaxNamedInQuestion)
        {
            builder.AppendLine($"- and {preview.Departed.Count - MaxNamedInQuestion} more; use `dry-run: True` to see them all");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>At most about 180 characters each, so the question stays below Discord's 2000.</summary>
    private const int MaxNamedInQuestion = 10;

    private static string Describe(DepartedMember member)
    {
        var parts = new List<string>();
        if (member.LinkedGeoGuessrUserId is not null)
        {
            parts.Add($"linked to **{member.LinkedNickname}** (`{member.LinkedGeoGuessrUserId}`)");
        }

        if (member.PendingGeoGuessrUserId is not null)
        {
            parts.Add($"pending request for `{member.PendingGeoGuessrUserId}`");
        }

        return $"<@{member.DiscordUserId}> ({member.DiscordUserId}): {string.Join(", ", parts)}";
    }

    private static string Mentions(IEnumerable<ulong> ids) => string.Join(", ", ids.Select(id => $"<@{id}>"));

    private static string Members(int count) => count == 1 ? "1 member" : $"{count} members";
}
