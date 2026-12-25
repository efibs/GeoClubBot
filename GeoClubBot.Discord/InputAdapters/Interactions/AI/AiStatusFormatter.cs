using System.Globalization;
using Discord;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AI;

/// <summary>
/// Renders <c>/ai status</c>: what a member needs to know, and the technical part below it for
/// administrators. Pure and static, so both can be snapshot-tested without a Discord connection.
/// </summary>
public static class AiStatusFormatter
{
    private const string Unavailable = "unavailable";

    /// <summary>Models listed as excluded; keeps the field well inside Discord's 1024 characters.</summary>
    private const int MaxListedModels = 8;

    /// <summary>The reply while the feature is switched off, when there is nothing else to show.</summary>
    public static Embed BuildSwitchedOffEmbed(bool isAdmin) => new EmbedBuilder()
        .WithTitle("🤖 AI status")
        .WithDescription(isAdmin
            ? "⚪ The AI assistant is switched off (`AI:Active`)."
            : "⚪ The AI assistant is switched off.")
        .Build();

    /// <param name="guidesReadable">Whether the guide index answered; without it every question is refused.</param>
    public static Embed BuildMemberEmbed(AiAllowance allowance, bool guidesReadable)
    {
        ArgumentNullException.ThrowIfNull(allowance);

        var builder = new EmbedBuilder()
            .WithTitle("🤖 AI status")
            .WithDescription(DescribeState(allowance, guidesReadable))
            .AddField("Left today", DescribeToday(allowance));

        if (allowance.AnswersPerHour > 0)
        {
            builder.AddField("Your hourly limit", allowance.MemberAnswersLastHour is { } answered
                ? $"You got **{answered}** of at most **{allowance.AnswersPerHour}** answers in the last hour."
                : $"At most **{allowance.AnswersPerHour}** answers an hour. I can't read how many you got right now.");
        }

        return builder.Build();
    }

    /// <param name="chain">The models a question would be sent to; null when they could not be read.</param>
    /// <param name="indexedChunks">Null when the index could not be read.</param>
    /// <param name="sources">Null when the counts could not be read.</param>
    public static Embed BuildTechnicalEmbed(
        AiCatalogStatus catalog,
        IReadOnlyList<string>? chain,
        long? indexedChunks,
        KnowledgeSourceCounts? sources,
        ImageRelayReachability? pictureLinks)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        var builder = new EmbedBuilder()
            .WithTitle("🔧 Technical details")
            .AddField("Free models known", $"{catalog.ModelCount} ({catalog.VisionModelCount} accept images)", inline: true)
            .AddField("Catalog", catalog.Source.ToString(), inline: true)
            .AddField("Refreshed", catalog.LastRefreshedAtUtc is { } at
                ? TimestampTag.FormatFromDateTimeOffset(at, TimestampTagStyles.Relative)
                : "never", inline: true)
            .AddField("Model chain", chain switch
            {
                null => Unavailable,
                [] => "none",
                _ => $"`{string.Join("` → `", chain)}`"
            });

        // Shown so a runtime exclusion is noticed without reading logs: it is forgotten on restart,
        // and each one is a candidate for the configured block list. A longer list is in the logs.
        if (catalog.LearnedUnfitModelIds.Count > 0)
        {
            var listed = string.Join("`, `", catalog.LearnedUnfitModelIds.Take(MaxListedModels));
            var more = catalog.LearnedUnfitModelIds.Count > MaxListedModels
                ? $" and {catalog.LearnedUnfitModelIds.Count - MaxListedModels} more"
                : string.Empty;

            builder.AddField("Excluded until restart",
                $"`{listed}`{more} — add to `AI:OpenRouter:BlockedModelIds` to keep them out");
        }

        return builder
            .AddField("Indexed chunks", indexedChunks?.ToString(CultureInfo.InvariantCulture) ?? Unavailable, inline: true)
            .AddField("Sources", sources switch
            {
                null => Unavailable,
                { Total: 0 } => "none catalogued — run `/ai sync-sources`",
                _ => AiSourcesFormatter.DescribeCounts(sources)
            })
            .AddField(AiImageRelayStatusFormatter.FieldName, AiImageRelayStatusFormatter.Describe(pictureLinks))
            .Build();
    }

    /// <summary>The first thing that would stop the member's next question, or that nothing known does.</summary>
    private static string DescribeState(AiAllowance allowance, bool guidesReadable)
    {
        if (!guidesReadable)
        {
            return "🔴 I can't reach my guides right now, so I can't answer questions. Please try again later.";
        }

        if (allowance.IsSpent)
        {
            return $"🟠 I'm out of free AI requests for today. Ask again {Relative(allowance.ResetsAtUtc)}.";
        }

        return allowance.IsMemberLimitReached
            ? "🟠 The assistant is on, but you've reached your hourly limit. Please try again later."
            : "🟢 The assistant is on. @-mention me with your question.";
    }

    private static string DescribeToday(AiAllowance allowance)
    {
        var left = allowance.LeftToday is { } requests
            ? $"**{requests}** of **{allowance.DailyRequests}** AI requests, shared by everyone."
            : "I can't read today's allowance right now.";

        // "At least": the tool rounds, a retry and the query planner each claim more when they happen.
        return $"{left} Resets {TimestampTag.FormatFromDateTimeOffset(allowance.ResetsAtUtc, TimestampTagStyles.ShortDateTime)} "
               + $"({Relative(allowance.ResetsAtUtc)}).\n"
               + $"An answer takes at least {AskAiHandler.RequestsPerQuestion} requests, a hard question more. "
               + "Other AI features and my own background work use the same requests.";
    }

    private static string Relative(DateTimeOffset at) =>
        TimestampTag.FormatFromDateTimeOffset(at, TimestampTagStyles.Relative);
}
