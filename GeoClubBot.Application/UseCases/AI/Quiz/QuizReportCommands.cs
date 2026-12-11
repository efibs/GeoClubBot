using Configuration;
using Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.AI.Quiz;

/// <param name="Round">The round it was reported from.</param>
/// <param name="Retired">Whether the question is retired now, by this report or before it.</param>
/// <param name="Reports">The reports that count, this one included.</param>
/// <param name="MembersToRetire">How many members' reports retire a question.</param>
public sealed record QuizReportOutcome(AiQuizRound Round, bool Retired, int Reports, int MembersToRetire);

/// <summary>
/// A member's 🚩 on a quiz question (#582). An admin's report retires the question at once; otherwise
/// enough different members' reports do. The report is kept either way, and posted for the admins.
/// </summary>
/// <param name="IsAdmin">Whether the member may retire questions.</param>
public sealed record ReportQuizQuestionCommand(Guid RoundId, ulong UserId, bool IsAdmin, AiQuizReportReason Reason)
    : ICommand<Result<QuizReportOutcome>>;

public sealed partial class ReportQuizQuestionHandler(
    IAiQuizRoundRepository rounds,
    IAiQuizReportRepository reports,
    IAiQuizMessages messages,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider,
    ILogger<ReportQuizQuestionHandler> logger)
    : IRequestHandler<ReportQuizQuestionCommand, Result<QuizReportOutcome>>
{
    public async Task<Result<QuizReportOutcome>> Handle(ReportQuizQuestionCommand request, CancellationToken cancellationToken)
    {
        var round = await rounds.ReadAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        if (round is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That quiz question is gone.");
        }

        var settings = configuration.Value.Reports ?? new AiQuizReportsConfiguration();
        var earlier = await reports.ReadAsync(round.ChunkId, round.Kind, cancellationToken).ConfigureAwait(false);
        if (earlier.Any(report => report.UserId == request.UserId))
        {
            return Error.Conflict(QuizErrorCodes.AlreadyReported, "You reported this question already; thanks!");
        }

        var now = timeProvider.GetUtcNow();
        var report = AiQuizReport.Create(round, request.UserId, request.IsAdmin, request.Reason, now);
        reports.Add(report);

        var all = earlier.Append(report).ToList();
        var counting = all.Count(candidate => candidate.DismissedAtUtc is null);
        var retired = await reports.ReadRetiredAsync(round.ChunkId, round.Kind, cancellationToken).ConfigureAwait(false) is not null;
        if (!retired && new AiQuizReportRule(settings.MembersToRetire).Retires(all))
        {
            reports.Retire(AiQuizRetiredQuestion.Create(round.ChunkId, round.Kind, request.UserId, request.Reason, now));
            retired = true;
            LogRetired(logger, round.ChunkId, round.Kind, request.Reason, counting);
        }

        if (settings.ChannelId is { } channelId
            && !await messages.PostReportAsync(new QuizReportNotice(round, report, counting, retired, channelId), cancellationToken).ConfigureAwait(false))
        {
            LogNotPosted(logger, round.Id, channelId);
        }

        return new QuizReportOutcome(round, retired, counting, settings.MembersToRetire);
    }

    [LoggerMessage(LogLevel.Information, "Quiz: retired the {Kind} question of {ChunkId} ({Reason}, {Reports} report(s)).")]
    static partial void LogRetired(ILogger logger, Guid chunkId, AiQuizQuestionKind kind, AiQuizReportReason reason, int reports);

    [LoggerMessage(LogLevel.Warning, "Quiz: the report of round {RoundId} could not be posted in channel {ChannelId}.")]
    static partial void LogNotPosted(ILogger logger, Guid roundId, ulong channelId);
}

/// <summary>
/// An admin retires a quiz question, or reinstates a retired one (#582). Reinstating dismisses the reports
/// made so far, so they never retire it again; later reports count anew.
/// </summary>
/// <param name="Retire">True retires it, false reinstates it.</param>
public sealed record SetQuizQuestionRetiredCommand(Guid ChunkId, AiQuizQuestionKind Kind, ulong UserId, bool Retire) : ICommand<Result<bool>>;

public sealed class SetQuizQuestionRetiredHandler(IAiQuizItemRepository items, IAiQuizReportRepository reports, TimeProvider timeProvider)
    : IRequestHandler<SetQuizQuestionRetiredCommand, Result<bool>>
{
    /// <returns>Whether anything changed.</returns>
    public async Task<Result<bool>> Handle(SetQuizQuestionRetiredCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        // An admin's decision takes the question out of the review queue (#585) until it is reported again.
        (await items.ReadQuestionAsync(request.ChunkId, request.Kind, cancellationToken).ConfigureAwait(false))?.MarkReviewed(request.UserId, now);

        var retired = await reports.ReadRetiredAsync(request.ChunkId, request.Kind, cancellationToken).ConfigureAwait(false);
        if (request.Retire)
        {
            if (retired is not null)
            {
                return false;
            }

            reports.Retire(AiQuizRetiredQuestion.Create(request.ChunkId, request.Kind, request.UserId, null, now));
            return true;
        }

        foreach (var report in await reports.ReadAsync(request.ChunkId, request.Kind, cancellationToken).ConfigureAwait(false))
        {
            if (report.DismissedAtUtc is null)
            {
                report.Dismiss(now);
            }
        }

        if (retired is null)
        {
            return false;
        }

        reports.Reinstate(retired);
        return true;
    }
}
