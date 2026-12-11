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

/// <summary>Remembers the message a round was posted as, so its answer can be shown there later.</summary>
public sealed record AttachQuizMessageCommand(Guid RoundId, ulong MessageId) : ICommand<Result>;

public sealed class AttachQuizMessageHandler(IAiQuizRoundRepository rounds)
    : IRequestHandler<AttachQuizMessageCommand, Result>
{
    public async Task<Result> Handle(AttachQuizMessageCommand request, CancellationToken cancellationToken)
    {
        var round = await rounds.ReadAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        if (round is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That quiz question is gone.");
        }

        round.AttachMessage(request.MessageId);
        return Result.Success();
    }
}

/// <param name="Round">The round, with the guess among its guesses.</param>
/// <param name="Guess">The member's guess and what it scored.</param>
/// <param name="AllTime">The member's record over all time, this guess included.</param>
/// <param name="Recent">The member's record over the leaderboard's recent window, this guess included.</param>
/// <param name="StreakBefore">The member's right answers in a row before this guess (#587).</param>
/// <param name="BestStreak">The member's longest run, this guess included.</param>
/// <param name="NextMilestone">The next run that earns a bonus; null when none is left.</param>
/// <param name="DailyStreakBefore">For the daily question (#577): the days in a row answered right before this one; null for any other.</param>
public sealed record QuizGuessOutcome(
    AiQuizRound Round,
    AiQuizGuess Guess,
    QuizScoreLine AllTime,
    QuizScoreLine Recent,
    int RecentDays,
    int StreakBefore = 0,
    int BestStreak = 0,
    int? NextMilestone = null,
    int? DailyStreakBefore = null)
{
    /// <summary>The daily streak with this answer; null for a question that is not the daily one.</summary>
    public int? DailyStreak => DailyStreakBefore is { } before ? Guess.Correct ? before + 1 : 0 : null;
}

/// <summary>
/// A member's one guess at a quiz question (#491). The guess also tells how hard the picture's question
/// is: once enough members have guessed it, its difficulty follows how many got it right (#538), for the
/// next time it is asked. This round keeps the points it was posted with.
/// </summary>
public sealed record GuessQuizCommand(Guid RoundId, ulong UserId, int OptionIndex) : ICommand<Result<QuizGuessOutcome>>;

public sealed class GuessQuizHandler(
    IAiQuizRoundRepository rounds,
    IAiQuizItemRepository items,
    IAiQuizPracticeRepository practice,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider)
    : IRequestHandler<GuessQuizCommand, Result<QuizGuessOutcome>>
{
    public async Task<Result<QuizGuessOutcome>> Handle(GuessQuizCommand request, CancellationToken cancellationToken)
    {
        var round = await rounds.ReadAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        if (round is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That quiz question is gone; draw a new one.");
        }

        if (round.GuessOf(request.UserId) is { } earlier)
        {
            return Error.Conflict(QuizErrorCodes.AlreadyGuessed,
                $"You already guessed **{round.Options[earlier.OptionIndex]}** — one guess each.");
        }

        if (round.IsRevealed)
        {
            return Error.Conflict(QuizErrorCodes.AlreadyRevealed, "The answer is out already; draw a new one.");
        }

        var now = timeProvider.GetUtcNow();
        var streaks = await rounds.ReadStreaksAsync([request.UserId], cancellationToken).ConfigureAwait(false);
        var streak = streaks.GetValueOrDefault(request.UserId, QuizStreak.None);
        var bonus = StreakBonusOf(configuration.Value);
        var guess = round.Guess(request.UserId, request.OptionIndex, now, streak.Current, bonus);
        if (guess is null)
        {
            return Error.Validation(QuizErrorCodes.RoundNotFound, "That is none of the answers.");
        }

        // Read before this guess is saved, so it is added on top.
        await LearnAsync(round, guess, cancellationToken).ConfigureAwait(false);

        // A miss comes back in the member's private practice (#579).
        await QuizPractice.RecordAsync(practice, request.UserId, round, guess.Correct, now, cancellationToken).ConfigureAwait(false);
        var days = Math.Max(1, configuration.Value.LeaderboardRecentDays);
        var allTime = await ReadAsync(null, request.UserId, guess, cancellationToken).ConfigureAwait(false);
        var recent = await ReadAsync(now.AddDays(-days), request.UserId, guess, cancellationToken).ConfigureAwait(false);

        // Read from the saved guesses, this one not yet among them: today's question, still open, is skipped.
        int? dailyBefore = null;
        if (round.DailyDate is not null)
        {
            var daily = await rounds.ReadDailyStreaksAsync([request.UserId], cancellationToken).ConfigureAwait(false);
            dailyBefore = daily.GetValueOrDefault(request.UserId);
        }

        return new QuizGuessOutcome(
            round,
            guess,
            allTime,
            recent,
            days,
            streak.Current,
            Math.Max(streak.Best, guess.Streak),
            guess.Correct ? bonus.NextAfter(guess.Streak) : null,
            dailyBefore);
    }

    /// <summary>The bonus for runs of right answers (#587), as configured.</summary>
    public static AiQuizStreakBonus StreakBonusOf(AiQuizConfiguration settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var streaks = settings.Streaks ?? new AiQuizStreakConfiguration();
        return new AiQuizStreakBonus([.. streaks.EffectiveMilestones.Where(milestone => milestone > 0).Distinct().Order()], streaks.BonusPercent);
    }

    /// <summary>Judges the picture's question again with this guess counted; nothing when its rating no longer makes the question.</summary>
    private async Task LearnAsync(AiQuizRound round, AiQuizGuess guess, CancellationToken cancellationToken)
    {
        var question = await items.ReadQuestionAsync(round.ChunkId, round.Kind, cancellationToken).ConfigureAwait(false);
        if (question is null)
        {
            return;
        }

        // Counted from the guesses themselves, so two members guessing at once never lose one for good.
        var tallies = await rounds.ReadTalliesAsync(round.ChunkId, cancellationToken).ConfigureAwait(false);
        var tally = tallies.GetValueOrDefault(round.Kind, QuizTally.None);
        question.Learn(tally.Guesses + 1, tally.Right + (guess.Correct ? 1 : 0), QuizPictureRater.LearningOf(configuration.Value));
    }

    private async Task<QuizScoreLine> ReadAsync(DateTimeOffset? since, ulong userId, AiQuizGuess guess, CancellationToken cancellationToken)
    {
        var scores = await rounds.ReadScoresAsync(since, cancellationToken).ConfigureAwait(false);
        var line = scores.FirstOrDefault(score => score.UserId == userId) ?? new QuizScoreLine(userId, 0, 0, 0);
        return line with
        {
            Points = line.Points + guess.Points,
            Right = line.Right + (guess.Correct ? 1 : 0),
            Answered = line.Answered + 1
        };
    }
}

/// <summary>Shows a round's answer to everyone at the asker's or an admin's request (#491).</summary>
/// <param name="IsAdmin">Whether the member may reveal any question.</param>
public sealed record RevealQuizRoundCommand(Guid RoundId, ulong UserId, bool IsAdmin) : ICommand<Result<AiQuizRound>>;

public sealed class RevealQuizRoundHandler(IAiQuizRoundRepository rounds, TimeProvider timeProvider)
    : IRequestHandler<RevealQuizRoundCommand, Result<AiQuizRound>>
{
    public async Task<Result<AiQuizRound>> Handle(RevealQuizRoundCommand request, CancellationToken cancellationToken)
    {
        var round = await rounds.ReadAsync(request.RoundId, cancellationToken).ConfigureAwait(false);
        if (round is null)
        {
            return Error.NotFound(QuizErrorCodes.RoundNotFound, "That quiz question is gone.");
        }

        if (!request.IsAdmin && round.AskedByUserId != request.UserId)
        {
            return Error.Validation(QuizErrorCodes.NotYoursToReveal,
                "Only whoever started this question, or an admin, can reveal it early. It reveals itself soon.");
        }

        round.Reveal(timeProvider.GetUtcNow());
        return round;
    }
}

/// <summary>Shows the answer of every round whose time is up (#491); run every minute.</summary>
public sealed record RevealDueQuizRoundsCommand : ICommand<Result<int>>;

public sealed partial class RevealDueQuizRoundsHandler(
    IAiQuizRoundRepository rounds,
    IAiQuizMessages messages,
    TimeProvider timeProvider,
    ILogger<RevealDueQuizRoundsHandler> logger)
    : IRequestHandler<RevealDueQuizRoundsCommand, Result<int>>
{
    /// <summary>Rounds revealed per run; more wait a minute.</summary>
    private const int MaxPerRun = 20;

    public async Task<Result<int>> Handle(RevealDueQuizRoundsCommand request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var due = await rounds.ReadDueAsync(now, MaxPerRun, cancellationToken).ConfigureAwait(false);

        foreach (var round in due)
        {
            round.Reveal(now);

            // A round whose post failed has no message to show it in, and one whose message is gone
            // cannot be shown either: each is marked revealed all the same, so it is not tried every minute.
            if (round.MessageId is not null && !await messages.ShowAnswerAsync(round, cancellationToken).ConfigureAwait(false))
            {
                LogNotShown(logger, round.Id, round.ChannelId);
            }
        }

        return due.Count;
    }

    [LoggerMessage(LogLevel.Warning, "Quiz: the answer of round {RoundId} could not be shown in channel {ChannelId}.")]
    static partial void LogNotShown(ILogger logger, Guid roundId, ulong channelId);
}

/// <param name="AllTime">The best members over all time.</param>
/// <param name="Recent">The best members over the last <see cref="RecentDays"/> days.</param>
/// <param name="Player">The asking member's own record and rank over all time; null when they never answered.</param>
/// <param name="PlayerRecent">The same over the recent window.</param>
/// <param name="Streaks">The answer streaks (#587) of the members listed and of the asking member.</param>
/// <param name="PlayerId">The asking member.</param>
/// <param name="DailyStreaks">The daily streaks (#577) of the members listed and of the asking member.</param>
public sealed record QuizLeaderboard(
    IReadOnlyList<QuizScoreLine> AllTime,
    IReadOnlyList<QuizScoreLine> Recent,
    int RecentDays,
    (QuizScoreLine Line, int Rank)? Player,
    (QuizScoreLine Line, int Rank)? PlayerRecent,
    IReadOnlyDictionary<ulong, QuizStreak>? Streaks = null,
    ulong PlayerId = 0,
    IReadOnlyDictionary<ulong, int>? DailyStreaks = null);

/// <summary>The quiz's leaderboard: points over all time and over a recent window (#491).</summary>
public sealed record ReadQuizLeaderboardQuery(ulong UserId) : IQuery<Result<QuizLeaderboard>>;

public sealed class ReadQuizLeaderboardHandler(
    IAiQuizRoundRepository rounds,
    IOptions<AiQuizConfiguration> configuration,
    TimeProvider timeProvider)
    : IRequestHandler<ReadQuizLeaderboardQuery, Result<QuizLeaderboard>>
{
    public async Task<Result<QuizLeaderboard>> Handle(ReadQuizLeaderboardQuery request, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        var days = Math.Max(1, settings.LeaderboardRecentDays);
        var size = Math.Max(1, settings.LeaderboardSize);

        var allTime = await rounds.ReadScoresAsync(null, cancellationToken).ConfigureAwait(false);
        var recent = await rounds.ReadScoresAsync(timeProvider.GetUtcNow().AddDays(-days), cancellationToken).ConfigureAwait(false);
        var listed = allTime.Take(size).Concat(recent.Take(size)).Select(line => line.UserId).Append(request.UserId).Distinct().ToList();
        var streaks = await rounds.ReadStreaksAsync(listed, cancellationToken).ConfigureAwait(false);
        var dailyStreaks = await rounds.ReadDailyStreaksAsync(listed, cancellationToken).ConfigureAwait(false);

        return new QuizLeaderboard(
            [.. allTime.Take(size)],
            [.. recent.Take(size)],
            days,
            RankOf(allTime, request.UserId),
            RankOf(recent, request.UserId),
            streaks,
            request.UserId,
            dailyStreaks);
    }

    /// <summary>
    /// A member's line and rank, ties sharing a rank: the rank is one more than the members with more points.
    /// </summary>
    public static (QuizScoreLine Line, int Rank)? RankOf(IReadOnlyList<QuizScoreLine> scores, ulong userId)
    {
        var line = scores.FirstOrDefault(score => score.UserId == userId);
        return line is null ? null : (line, scores.Count(score => score.Points > line.Points) + 1);
    }
}
