using Configuration;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.AI.Conversations;

/// <summary>
/// What is left of today's AI requests, and of the member's own hourly limit, read from the same
/// counters <see cref="AskAiCommand"/> is refused by.
/// </summary>
public sealed record ReadAiAllowanceQuery(ulong DiscordUserId) : IQuery<AiAllowance>;

/// <param name="DailyRequests">Requests the bot may make per UTC day, shared by everyone and everything it does.</param>
/// <param name="UsedToday">Requests claimed today; null when the counter could not be read.</param>
/// <param name="ResetsAtUtc">The next UTC midnight, when the day's counter starts again.</param>
/// <param name="AnswersPerHour">Answers one member may get within an hour; 0 or less means no limit.</param>
/// <param name="MemberAnswersLastHour">Answers the member got in the last hour; null without a limit or when unreadable.</param>
public sealed record AiAllowance(
    int DailyRequests,
    int? UsedToday,
    DateTimeOffset ResetsAtUtc,
    int AnswersPerHour,
    int? MemberAnswersLastHour)
{
    /// <summary>Never below zero: a lowered setting can leave the day's count above it.</summary>
    public int? LeftToday => UsedToday is { } used ? Math.Max(0, DailyRequests - used) : null;

    /// <summary>Whether the next question would be refused because the day's requests cannot pay for it.</summary>
    public bool IsSpent => LeftToday < AskAiHandler.RequestsPerQuestion;

    /// <summary>Whether the member's next question would be refused for their hourly limit.</summary>
    public bool IsMemberLimitReached => AnswersPerHour > 0 && MemberAnswersLastHour >= AnswersPerHour;
}

public sealed partial class ReadAiAllowanceHandler(
    IAiBudgetRepository budget,
    IAiConversationRepository conversations,
    IOptions<AiConfiguration> aiConfiguration,
    TimeProvider timeProvider,
    ILogger<ReadAiAllowanceHandler> logger)
    : IRequestHandler<ReadAiAllowanceQuery, AiAllowance>
{
    public async Task<AiAllowance> Handle(ReadAiAllowanceQuery request, CancellationToken cancellationToken)
    {
        var config = aiConfiguration.Value;
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var used = await TryReadAsync(
            async () => (await budget.ReadAsync(today, cancellationToken).ConfigureAwait(false)).RequestCount,
            cancellationToken).ConfigureAwait(false);

        var answered = config.MaxRequestsPerUserPerHour > 0
            ? await TryReadAsync(
                () => conversations.CountUserTurnsSinceAsync(request.DiscordUserId, now.AddHours(-1), cancellationToken),
                cancellationToken).ConfigureAwait(false)
            : null;

        return new AiAllowance(
            config.OpenRouter.DailyRequestBudget,
            used,
            new DateTimeOffset(today.AddDays(1), TimeOnly.MinValue, TimeSpan.Zero),
            config.MaxRequestsPerUserPerHour,
            answered);
    }

    /// <summary>A status has to say what it can, so a number that cannot be read is left out, not a failure.</summary>
    private async Task<int?> TryReadAsync(Func<Task<int>> read, CancellationToken cancellationToken)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogReadFailed(logger, exception);
            return null;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Could not read part of the AI allowance.")]
    static partial void LogReadFailed(ILogger logger, Exception exception);
}
