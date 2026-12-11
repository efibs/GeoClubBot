using System.Globalization;
using System.Text;
using Constants;
using Discord;
using Entities;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AI;

/// <summary>
/// The quiz's messages (#491): the question with four answers, the private verdict on a guess, the
/// question once its answer is out, and the leaderboard. Pure, so every shape is pinned by tests.
/// </summary>
public static partial class AiQuizFormatter
{
    /// <summary>Longest explanation shown; a slide's notes can run to pages.</summary>
    public const int MaxExplanationLength = 500;

    /// <summary>Right answers named as the fastest at the reveal.</summary>
    private const int FastestShown = 3;

    /// <summary>The most characters Discord takes in one message.</summary>
    private const int DiscordMessageLimit = 2000;

    /// <summary>Discord's limit on a button's label.</summary>
    private const int MaxLabelLength = 80;

    private static readonly string[] Letters = ["🇦", "🇧", "🇨", "🇩"];

    /// <summary>How answers score (#588), under the leaderboard.</summary>
    private static readonly string ScoringLegend =
        $"-# A right answer scores {Points(AiQuizScoring.ValueOf(AiQuizDifficulty.Easy))} when easy, "
        + $"{AiQuizScoring.ValueOf(AiQuizDifficulty.Medium).ToString(CultureInfo.InvariantCulture)} when medium, "
        + $"{AiQuizScoring.ValueOf(AiQuizDifficulty.Hard).ToString(CultureInfo.InvariantCulture)} when hard; a wrong one loses a third of that.";

    /// <summary>The question as posted, and as it stands while members guess.</summary>
    public static string Question(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        var builder = new StringBuilder();
        AppendHeading(builder, round);

        builder.Append("Pick an answer below: one guess each, and only you see whether you were right.");
        if (round.DailyDate is not null)
        {
            builder.Append(" Get it right day after day for a daily streak.");
        }

        if (round.Speed is { } speed)
        {
            builder.Append(" Full points for ").Append(Duration(speed.FullFor)).Append(", then down to ")
                .Append(speed.LowestPercent.ToString(CultureInfo.InvariantCulture)).Append(" % by the reveal.");
        }

        builder.AppendLine();
        builder.Append("-# ").Append(Tally(round)).Append(" · the answer is shown ")
            .Append(new TimestampTag(round.RevealAtUtc, TimestampTagStyles.Relative));
        if (round.SeriesId is not null)
        {
            builder.Append(round.SeriesPosition < round.SeriesSize ? ", then the next question follows" : ", then the scoreboard");
        }

        return builder.ToString();
    }

    /// <summary>The question once its answer is out: the answer, how everyone did, and what the guide says.</summary>
    public static string Revealed(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        var builder = new StringBuilder();
        AppendHeading(builder, round);

        builder.Append("✅ **").Append(Escape(round.CorrectOption)).Append("** · ");
        builder.AppendLine(round.Guesses.Count switch
        {
            0 => "nobody guessed",
            var count => $"{round.RightGuesses.ToString(CultureInfo.InvariantCulture)} of {count.ToString(CultureInfo.InvariantCulture)} got it"
        });

        AppendFastest(builder, round);
        for (var option = 0; option < round.Options.Count; option++)
        {
            if (round.NoteOn(option) is { } note)
            {
                builder.Append("❌ *").Append(Escape(round.Options[option])).Append(":* ").AppendLine(Escape(note));
            }
        }

        AppendExplanation(builder, round);
        return builder.ToString();
    }

    /// <summary>What a member is told, privately, after guessing.</summary>
    public static string Verdict(QuizGuessOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var round = outcome.Round;
        var builder = new StringBuilder();
        if (outcome.Guess.Correct)
        {
            var value = AiQuizScoring.ValueOf(round.Difficulty);
            var scored = outcome.Guess.Points - outcome.Guess.BonusPoints;
            builder.Append("✅ Right: **").Append(Escape(round.CorrectOption)).Append("**! +")
                .Append(Points(scored));
            if (scored < value)
            {
                builder.Append(" of ").Append(value.ToString(CultureInfo.InvariantCulture));
            }

            builder.Append(": answered after ").Append(Duration(outcome.Guess.AnsweredAtUtc - round.AskedAtUtc)).AppendLine(".");
            AppendStreak(builder, outcome);
        }
        else
        {
            builder.Append("❌ Not quite: you picked **").Append(Escape(round.Options[outcome.Guess.OptionIndex]))
                .Append("**, it is **").Append(Escape(round.CorrectOption)).Append("**. ")
                .Append(Points(outcome.Guess.Points)).AppendLine(".");
            if (round.NoteOn(outcome.Guess.OptionIndex) is { } note)
            {
                builder.Append("🔎 *Why not ").Append(Escape(round.Options[outcome.Guess.OptionIndex])).Append(":* ").AppendLine(Escape(note));
            }

            if (outcome.StreakBefore >= 2)
            {
                builder.Append("Your run of ").Append(outcome.StreakBefore.ToString(CultureInfo.InvariantCulture))
                    .AppendLine(" right answers in a row ends here.");
            }
        }

        AppendDailyStreak(builder, outcome);
        AppendExplanation(builder, round);
        builder.AppendLine();
        builder.Append("-# You: ").Append(Record(outcome.AllTime)).Append(" all time · ")
            .Append(Record(outcome.Recent)).Append(" in the last ")
            .Append(outcome.RecentDays.ToString(CultureInfo.InvariantCulture)).Append(" days. Keep it to yourself until the answer is out!");
        return builder.ToString();
    }

    /// <summary>The buttons under a question: the four answers, then reveal and another; once revealed, the answers disabled with the right one green.</summary>
    public static MessageComponent Buttons(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        var answers = new ActionRowBuilder();
        for (var index = 0; index < round.Options.Count; index++)
        {
            var style = round.IsRevealed && index == round.CorrectIndex ? ButtonStyle.Success : ButtonStyle.Secondary;
            answers.WithButton(new ButtonBuilder()
                .WithLabel(Label(round.Options[index]))
                .WithEmote(new Emoji(Letters[index]))
                .WithCustomId(PickId(round.Id, index))
                .WithStyle(style)
                .WithDisabled(round.IsRevealed));
        }

        var actions = new ActionRowBuilder();
        if (!round.IsRevealed)
        {
            actions.WithButton("Reveal", RevealId(round.Id), ButtonStyle.Secondary, new Emoji("🔓"));
        }

        // The daily question (#577) is the channel's one a day; "another" belongs elsewhere.
        if (round.DailyDate is not null)
        {
            actions.WithButton("Report", ReportId(round.Id), ButtonStyle.Secondary, new Emoji("🚩"));
            return new ComponentBuilder().AddRow(answers).AddRow(actions).Build();
        }

        // A series question (#576) is followed by the next on its own; its starter or an admin may stop it.
        if (round.SeriesId is { } seriesId)
        {
            if (!round.IsRevealed)
            {
                actions.WithButton("Stop series", SeriesStopId(seriesId), ButtonStyle.Danger, new Emoji("⏹️"));
            }

            actions.WithButton("Report", ReportId(round.Id), ButtonStyle.Secondary, new Emoji("🚩"));
            return new ComponentBuilder().AddRow(answers).AddRow(actions).Build();
        }

        actions.WithButton("Another", AgainId(round.AskedCountry, round.LesserKnownOnly, round.AskedDifficulty, round.AskedTopic,
            round.Kind == AiQuizQuestionKind.WhichOne), ButtonStyle.Primary, new Emoji("▶️"));
        actions.WithButton("Report", ReportId(round.Id), ButtonStyle.Secondary, new Emoji("🚩"));

        return new ComponentBuilder().AddRow(answers).AddRow(actions).Build();
    }

    /// <summary>The leaderboard: all time and the recent window, and where the member stands.</summary>
    public static string Leaderboard(QuizLeaderboard board)
    {
        ArgumentNullException.ThrowIfNull(board);

        var builder = new StringBuilder();
        builder.AppendLine("🏆 **Quiz leaderboard**");
        builder.AppendLine(ScoringLegend);
        builder.AppendLine();
        builder.AppendLine("**All time**");
        AppendBoard(builder, board.AllTime, board.Streaks, board.DailyStreaks);
        builder.AppendLine();
        builder.Append("**Last ").Append(board.RecentDays.ToString(CultureInfo.InvariantCulture)).AppendLine(" days**");
        AppendBoard(builder, board.Recent, board.Streaks, board.DailyStreaks);
        builder.AppendLine();

        builder.Append("You: ").Append(Standing(board.Player)).Append(" all time · ")
            .Append(Standing(board.PlayerRecent)).Append(" in the last ")
            .Append(board.RecentDays.ToString(CultureInfo.InvariantCulture)).Append(" days");
        if (board.Streaks?.GetValueOrDefault(board.PlayerId) is { Best: > 0 } own)
        {
            builder.AppendLine().Append("🔥 Your streak: ").Append(own.Current.ToString(CultureInfo.InvariantCulture))
                .Append(" right in a row · best ").Append(own.Best.ToString(CultureInfo.InvariantCulture));
        }

        if (board.DailyStreaks?.GetValueOrDefault(board.PlayerId) is > 0 and var daily)
        {
            builder.AppendLine().Append("📅 Your daily streak: ").Append(Days(daily));
        }

        return builder.ToString();
    }

    /// <summary>A pick button's id: <c>ai-quiz-pick:{roundId}:{option}</c>.</summary>
    public static string PickId(Guid roundId, int option) =>
        $"{ComponentIds.AiQuizPickButtonId}:{roundId:N}:{option.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The report button's id: <c>ai-quiz-report:{roundId}</c>.</summary>
    public static string ReportId(Guid roundId) => $"{ComponentIds.AiQuizReportButtonId}:{roundId:N}";

    /// <summary>The reasons a member may give for a report (#582), as buttons under a private message.</summary>
    public static MessageComponent ReportReasons(Guid roundId)
    {
        var row = new ActionRowBuilder();
        foreach (var reason in Enum.GetValues<AiQuizReportReason>())
        {
            row.WithButton(new ButtonBuilder()
                .WithLabel(ReasonLabel(reason))
                .WithCustomId($"{ComponentIds.AiQuizReportReasonButtonId}:{roundId:N}:{((int)reason).ToString(CultureInfo.InvariantCulture)}")
                .WithStyle(ButtonStyle.Secondary));
        }

        return new ComponentBuilder().AddRow(row).Build();
    }

    /// <summary>Reads a reason button's id after <c>ai-quiz-report-reason:</c>; null when it is none.</summary>
    public static (Guid RoundId, AiQuizReportReason Reason)? ReadReportReason(string roundId, string reason) =>
        Guid.TryParseExact(roundId, "N", out var id)
        && int.TryParse(reason, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && Enum.IsDefined((AiQuizReportReason)value)
            ? (id, (AiQuizReportReason)value)
            : null;

    public static string ReasonLabel(AiQuizReportReason reason) => reason switch
    {
        AiQuizReportReason.GivesAnswerAway => "Gives the answer away",
        AiQuizReportReason.WrongAnswer => "Wrong answer",
        AiQuizReportReason.TooEasy => "Too easy",
        _ => "Unclear"
    };

    /// <summary>What the reporter is told.</summary>
    public static string ReportThanks(QuizReportOutcome outcome, AiQuizReportReason reason)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var thanks = $"🚩 Thanks: reported as *{ReasonLabel(reason).ToLowerInvariant()}*.";
        return outcome.Retired
            ? $"{thanks} The question is retired and won't be asked again."
            : $"{thanks} {outcome.Reports.ToString(CultureInfo.InvariantCulture)} of {outcome.MembersToRetire.ToString(CultureInfo.InvariantCulture)} reports needed to retire it; an admin will look at it.";
    }

    /// <summary>A report as the admins see it (#582): the question, its answer, who reported it and why.</summary>
    public static string ReportNotice(QuizReportNotice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);

        var round = notice.Round;
        var builder = new StringBuilder();
        builder.Append("🚩 **Quiz report** · ").Append(ReasonLabel(notice.Report.Reason)).Append(" · by <@")
            .Append(notice.Report.UserId.ToString(CultureInfo.InvariantCulture)).Append('>')
            .AppendLine(notice.Report.ByAdmin ? " (admin)" : string.Empty);
        builder.Append("**").Append(Ask(round)).Append("** ").Append(DifficultyLabel(round.Difficulty)).AppendLine();
        builder.Append("✅ ").Append(Escape(round.CorrectOption)).Append(" · ❌ ")
            .AppendJoin(", ", round.Options.Where((_, index) => index != round.CorrectIndex).Select(Escape)).AppendLine();
        builder.Append("-# ").Append(Escape(round.Guide));
        if (!string.IsNullOrWhiteSpace(round.Section))
        {
            builder.Append(" › ").Append(Escape(round.Section));
        }

        builder.Append(" · <").Append(round.SourceUrl).AppendLine(">");
        builder.Append(notice.Retired ? "**Retired**: it won't be asked again." : "Still asked")
            .Append(" · ").Append(notice.Reports.ToString(CultureInfo.InvariantCulture))
            .Append(notice.Reports == 1 ? " report" : " reports");
        return builder.ToString();
    }

    /// <summary>The admins' button under a report or a review: retire, or reinstate a retired question.</summary>
    public static MessageComponent RetireButtons(Guid chunkId, AiQuizQuestionKind kind, bool retired) =>
        new ComponentBuilder()
            .WithButton(
                retired ? "Reinstate" : "Retire",
                $"{(retired ? ComponentIds.AiQuizReinstateButtonId : ComponentIds.AiQuizRetireButtonId)}:{chunkId:N}:{((int)kind).ToString(CultureInfo.InvariantCulture)}",
                retired ? ButtonStyle.Success : ButtonStyle.Danger,
                new Emoji(retired ? "♻️" : "🗑️"))
            .Build();

    /// <summary>Reads a retire or reinstate button's id after its prefix; null when it is none.</summary>
    public static (Guid ChunkId, AiQuizQuestionKind Kind)? ReadQuestionId(string chunkId, string kind) =>
        Guid.TryParseExact(chunkId, "N", out var id)
        && int.TryParse(kind, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
        && Enum.IsDefined((AiQuizQuestionKind)value)
            ? (id, (AiQuizQuestionKind)value)
            : null;

    /// <summary>The reveal button's id: <c>ai-quiz-reveal:{roundId}</c>.</summary>
    public static string RevealId(Guid roundId) => $"{ComponentIds.AiQuizRevealButtonId}:{roundId:N}";

    public static string SeriesStopId(Guid seriesId) => $"{ComponentIds.AiQuizSeriesStopButtonId}:{seriesId:N}";

    /// <summary>The message a series opens with (#576), above its first question.</summary>
    public static string SeriesStart(QuizSeriesStart start)
    {
        ArgumentNullException.ThrowIfNull(start);

        var series = start.Series;
        var builder = new StringBuilder();
        builder.Append("🎬 **Quiz series**: ").Append(series.QuestionCount.ToString(CultureInfo.InvariantCulture))
            .Append(" questions, ").Append(Duration(TimeSpan.FromSeconds(series.QuestionSeconds)))
            .Append(" each, started by <@").Append(series.AskedByUserId.ToString(CultureInfo.InvariantCulture)).AppendLine(">.");
        builder.AppendLine("Each answer is shown when its time is up and the next question follows at once; the scoreboard comes at the end.");
        if (start.Asked > series.QuestionCount)
        {
            builder.Append("-# Only ").Append(series.QuestionCount.ToString(CultureInfo.InvariantCulture)).Append(" of the ")
                .Append(start.Asked.ToString(CultureInfo.InvariantCulture)).AppendLine(" questions asked for fit that choice.");
        }

        return builder.ToString();
    }

    /// <summary>A series' scoreboard (#576): the series alone, best first.</summary>
    public static string SeriesEnd(QuizSeriesScoreboard scoreboard)
    {
        ArgumentNullException.ThrowIfNull(scoreboard);

        var series = scoreboard.Series;
        var builder = new StringBuilder();
        if (series.StoppedByUserId is { } stoppedBy)
        {
            builder.Append("⏹️ **Quiz series stopped** by <@").Append(stoppedBy.ToString(CultureInfo.InvariantCulture)).Append("> after ")
                .Append(scoreboard.Asked.ToString(CultureInfo.InvariantCulture)).Append(" of ")
                .Append(series.QuestionCount.ToString(CultureInfo.InvariantCulture)).AppendLine(" questions");
        }
        else
        {
            builder.Append("🏁 **Quiz series over**: ").Append(scoreboard.Asked.ToString(CultureInfo.InvariantCulture)).AppendLine(" questions");
        }

        if (scoreboard.Lines.Count == 0)
        {
            builder.AppendLine("Nobody answered.");
        }
        else
        {
            AppendBoard(builder, scoreboard.Lines, null);
        }

        builder.Append("-# Every answer also counts on the quiz leaderboard.");
        return builder.ToString();
    }

    /// <summary>Reads a stop button's id after <c>ai-quiz-series-stop:</c>; null when it is none.</summary>
    public static Guid? ReadSeriesId(string seriesId) => Guid.TryParseExact(seriesId, "N", out var id) ? id : null;

    /// <summary>
    /// The "another" button's id, carrying the filters: <c>ai-quiz-again:{lesser}:{difficulty}:{country}</c>,
    /// the difficulty 0 when left to the quiz, within Discord's 100 characters.
    /// </summary>
    public static string AgainId(string? askedCountry, bool lesserKnownOnly, AiQuizDifficulty? difficulty, AiQuizTopic? topic = null, bool whichOne = false)
    {
        // A topic (#581) goes before the country as "t{n}:", which no country name looks like.
        var topicPart = topic is { } t ? string.Create(CultureInfo.InvariantCulture, $"t{(int)t}:") : string.Empty;
        var country = (askedCountry ?? string.Empty).Trim().Replace(':', ' ');
        var room = 100 - ComponentIds.AiQuizAgainButtonId.Length - 6 - topicPart.Length;
        if (country.Length > room)
        {
            country = country[..room];
        }

        var level = difficulty is { } d ? ((int)d).ToString(CultureInfo.InvariantCulture) : "0";
        // "Which one is from X" (#580) adds 2 to the lesser-known flag, which buttons from before read as 0 or 1.
        var flags = (lesserKnownOnly ? 1 : 0) + (whichOne ? 2 : 0);
        return $"{ComponentIds.AiQuizAgainButtonId}:{flags.ToString(CultureInfo.InvariantCulture)}:{level}:{topicPart}{country}";
    }

    /// <summary>
    /// Reads back what <see cref="AgainId"/> wrote after <c>ai-quiz-again:</c>. A button from before #491
    /// carries <c>{lesser}:{country}</c> without a difficulty, and still draws; one from before #581 has no topic.
    /// </summary>
    public static (string? Country, bool LesserKnownOnly, AiQuizDifficulty? Difficulty, AiQuizTopic? Topic) ReadAgainFilters(string filters)
    {
        ArgumentNullException.ThrowIfNull(filters);

        var separator = filters.IndexOf(':', StringComparison.Ordinal);
        var lesser = separator < 0 ? filters : filters[..separator];
        var rest = separator < 0 ? string.Empty : filters[(separator + 1)..];

        AiQuizDifficulty? difficulty = null;
        if (rest.Length >= 2 && rest[1] == ':' && rest[0] is >= '0' and <= '3')
        {
            difficulty = rest[0] == '0' ? null : (AiQuizDifficulty)(rest[0] - '0');
            rest = rest[2..];
        }

        AiQuizTopic? topic = null;
        if (TopicPrefix().Match(rest) is { Success: true } prefix
            && int.TryParse(prefix.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && Enum.IsDefined((AiQuizTopic)number))
        {
            topic = (AiQuizTopic)number;
            rest = rest[prefix.Length..];
        }

        var country = rest.Trim();
        return (country.Length == 0 ? null : country, lesser is "1" or "3", difficulty, topic);
    }

    /// <summary>Whether <see cref="AgainId"/>'s filters ask "which one is from X" (#580).</summary>
    public static bool IsWhichOne(string filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        return filters.StartsWith('2') || filters.StartsWith('3');
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^t(?<n>\d{1,2}):", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex TopicPrefix();

    /// <summary>Reads a pick button's id after <c>ai-quiz-pick:</c>; null when it is no pick.</summary>
    public static (Guid RoundId, int Option)? ReadPick(string roundId, string option) =>
        Guid.TryParseExact(roundId, "N", out var id)
        && int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            ? (id, index)
            : null;

    public static string DifficultyLabel(AiQuizDifficulty difficulty) => difficulty switch
    {
        AiQuizDifficulty.Easy => "🟢 Easy",
        AiQuizDifficulty.Medium => "🟡 Medium",
        _ => "🔴 Hard"
    };

    /// <summary>What is asked, in words: the country question, or a question within the country.</summary>
    public static string Ask(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        var country = Escape(round.CountryName ?? "this country");
        return round.Kind switch
        {
            AiQuizQuestionKind.Region => $"Where in {country} was this picture taken?",
            AiQuizQuestionKind.Clue => $"What in this picture is typical of {country}?",
            AiQuizQuestionKind.WhichOne => $"Which of these four pictures is from {country}?",
            _ => "Which country is this?"
        };
    }

    private static void AppendHeading(StringBuilder builder, AiQuizRound round)
    {
        if (round.PracticeUserId is not null)
        {
            builder.Append("🎯 **Practice**");
        }
        else if (round.DailyDate is { } day)
        {
            builder.Append("📅 **Daily quiz** · ").Append(day.ToString("d MMMM", CultureInfo.InvariantCulture));
        }
        else if (round.SeriesId is not null)
        {
            builder.Append("🎬 **Quiz series ").Append(round.SeriesPosition.ToString(CultureInfo.InvariantCulture)).Append('/')
                .Append(round.SeriesSize.ToString(CultureInfo.InvariantCulture)).Append("**");
        }
        else
        {
            builder.Append("🧩 **Guide quiz**");
        }

        if (round.Kind != AiQuizQuestionKind.Country && round.CountryName is not null)
        {
            builder.Append(" · ").Append(Escape(round.CountryName));
        }

        if (round.AskedTopic is { } topic)
        {
            builder.Append(" · ").Append(AiQuizTopics.NameOf(topic));
        }

        builder.Append(" · ").Append(DifficultyLabel(round.Difficulty));
        if (round.PracticeUserId is null)
        {
            builder.Append(" (").Append(Points(AiQuizScoring.ValueOf(round.Difficulty))).Append(", wrong ")
                .Append(Points(-AiQuizScoring.CostOf(round.Difficulty))).Append(')');
        }

        builder.AppendLine();
        builder.Append("**").Append(Ask(round)).AppendLine("**");
    }

    /// <summary>A private practice question (#579): where it came from and how far the member's queue is.</summary>
    public static string PracticeQuestion(QuizPracticeQuestion practice)
    {
        ArgumentNullException.ThrowIfNull(practice);

        var builder = new StringBuilder();
        AppendHeading(builder, practice.Round);
        builder.AppendLine(practice.IsReview
            ? "🔁 Back from your practice queue: you missed it before."
            : "🆕 New to your practice. A miss comes back tomorrow, then after 3, 7 and 21 days while you get it right.");
        builder.Append("-# No points, only you see it · ").Append(Progress(practice.Progress));
        return builder.ToString();
    }

    /// <summary>The answer to a practice question (#579), and when it comes back.</summary>
    public static string PracticeVerdict(QuizPracticeOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        var round = outcome.Round;
        var builder = new StringBuilder();
        if (outcome.Right)
        {
            builder.Append("✅ Right: **").Append(Escape(round.CorrectOption)).AppendLine("**!");
        }
        else
        {
            builder.Append("❌ Not quite: you picked **").Append(Escape(round.Options[outcome.OptionIndex]))
                .Append("**, it is **").Append(Escape(round.CorrectOption)).AppendLine("**.");
            if (round.NoteOn(outcome.OptionIndex) is { } note)
            {
                builder.Append("🔎 *Why not ").Append(Escape(round.Options[outcome.OptionIndex])).Append(":* ").AppendLine(Escape(note));
            }
        }

        AppendExplanation(builder, round);
        builder.AppendLine();
        builder.Append("-# ").Append(outcome.Card switch
        {
            null => "You knew it: it stays out of your practice queue.",
            { IsLearnt: true } => "🎓 Learnt: it leaves your practice queue.",
            var card => $"🔁 It comes back {new TimestampTag(card.DueAtUtc, TimestampTagStyles.Relative)}."
        });
        return builder.ToString();
    }

    /// <summary>The answers under a practice question (#579); once answered, disabled with the right one green, and a report button.</summary>
    public static MessageComponent PracticeButtons(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        var answers = new ActionRowBuilder();
        for (var index = 0; index < round.Options.Count; index++)
        {
            answers.WithButton(new ButtonBuilder()
                .WithLabel(Label(round.Options[index]))
                .WithEmote(new Emoji(Letters[index]))
                .WithCustomId(PracticePickId(round.Id, index))
                .WithStyle(round.IsRevealed && index == round.CorrectIndex ? ButtonStyle.Success : ButtonStyle.Secondary)
                .WithDisabled(round.IsRevealed));
        }

        return new ComponentBuilder().AddRow(answers).Build();
    }

    /// <summary>Under a practice answer (#579): the next question, with the same filters, and a report button.</summary>
    public static MessageComponent PracticeNext(AiQuizRound round)
    {
        ArgumentNullException.ThrowIfNull(round);

        return new ComponentBuilder()
            .WithButton("Next", PracticeNextId(round.AskedCountry, round.LesserKnownOnly, round.AskedDifficulty, round.AskedTopic), ButtonStyle.Primary, new Emoji("▶️"))
            .WithButton("Report", ReportId(round.Id), ButtonStyle.Secondary, new Emoji("🚩"))
            .Build();
    }

    /// <summary>A practice answer's id: <c>ai-quiz-practice-pick:{roundId}:{option}</c>.</summary>
    public static string PracticePickId(Guid roundId, int option) =>
        $"{ComponentIds.AiQuizPracticePickButtonId}:{roundId:N}:{option.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The "next" practice button's id: <see cref="AgainId"/>'s filters, read back by <see cref="ReadAgainFilters"/>.</summary>
    public static string PracticeNextId(string? askedCountry, bool lesserKnownOnly, AiQuizDifficulty? difficulty, AiQuizTopic? topic = null)
    {
        var id = ComponentIds.AiQuizPracticeNextButtonId + AgainId(askedCountry, lesserKnownOnly, difficulty, topic)[ComponentIds.AiQuizAgainButtonId.Length..];
        return id.Length > 100 ? id[..100] : id;
    }

    private static string Progress(QuizPracticeProgress progress) =>
        progress.Learning + progress.Learnt == 0
            ? "your queue is empty"
            : $"your queue: {progress.Due.ToString(CultureInfo.InvariantCulture)} due · {progress.Learning.ToString(CultureInfo.InvariantCulture)} coming back · {progress.Learnt.ToString(CultureInfo.InvariantCulture)} learnt";

    /// <summary>A member's quiz stats (#586), shown only to whoever asked.</summary>
    public static string Stats(QuizStats stats, bool own)
    {
        ArgumentNullException.ThrowIfNull(stats);

        var builder = new StringBuilder();
        builder.Append("📊 **Quiz stats** · ").AppendLine(own ? "yours" : $"<@{stats.UserId.ToString(CultureInfo.InvariantCulture)}>");
        if (stats.Answers == 0)
        {
            builder.Append(own ? "You have not answered a quiz question yet: try `/ai quiz`." : "They have not answered a quiz question yet.");
            return builder.ToString();
        }

        builder.Append(Count(stats.Answers, "answer")).Append(", ").Append(stats.Right.ToString(CultureInfo.InvariantCulture))
            .Append(" right (").Append(stats.Percent.ToString(CultureInfo.InvariantCulture)).AppendLine(" %)");
        AppendAccuracy(builder, "🌍 By country", stats.Countries);
        AppendAccuracy(builder, "🗺️ Where in the country", stats.Regions);
        AppendAccuracy(builder, "🏷️ By topic", stats.Topics);

        if (stats.MostMissed.Count > 0)
        {
            builder.AppendLine().AppendLine("**❌ Missed most**");
            foreach (var country in stats.MostMissed)
            {
                builder.Append("- ").Append(country.Name).Append(": ").Append(Count(country.Answers - country.Right, "miss", "misses"))
                    .Append(" of ").Append(country.Answers.ToString(CultureInfo.InvariantCulture)).AppendLine();
            }
        }

        if (stats.Confusions.Count > 0)
        {
            builder.AppendLine().AppendLine("**🔀 Taken for another country**");
            foreach (var confusion in stats.Confusions)
            {
                builder.Append("- ").Append(confusion.Country).Append(" taken for ").Append(confusion.TakenFor);
                if (confusion.Times > 1)
                {
                    builder.Append(" ×").Append(confusion.Times.ToString(CultureInfo.InvariantCulture));
                }

                builder.AppendLine();
            }
        }

        if (own && stats.MostMissed.Count > 0)
        {
            builder.AppendLine().Append("-# Practise: `/ai quiz country:").Append(stats.MostMissed[0].Name).Append('`');
        }

        return Truncate(builder.ToString().TrimEnd(), DiscordMessageLimit);
    }

    private static void AppendAccuracy(StringBuilder builder, string title, IReadOnlyList<QuizAccuracy> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        builder.AppendLine().Append("**").Append(title).AppendLine("**");
        foreach (var line in lines)
        {
            builder.Append("- ").Append(line.Name).Append(": ").Append(line.Right.ToString(CultureInfo.InvariantCulture)).Append(" of ")
                .Append(line.Answers.ToString(CultureInfo.InvariantCulture)).Append(" (").Append(line.Percent.ToString(CultureInfo.InvariantCulture))
                .AppendLine(" %)");
        }
    }

    private static string Count(int count, string one, string? many = null) =>
        count == 1 ? $"1 {one}" : $"{count.ToString(CultureInfo.InvariantCulture)} {many ?? one + "s"}";

    /// <summary>The daily question's streak (#577): days in a row answered right, or the run a wrong answer ended.</summary>
    private static void AppendDailyStreak(StringBuilder builder, QuizGuessOutcome outcome)
    {
        if (outcome.DailyStreak is not { } streak)
        {
            return;
        }

        if (streak > 0)
        {
            builder.Append("📅 Daily streak: **").Append(Days(streak)).AppendLine("** in a row.");
        }
        else if (outcome.DailyStreakBefore >= 2)
        {
            builder.Append("📅 Your daily streak of ").Append(Days(outcome.DailyStreakBefore.Value)).AppendLine(" ends here.");
        }
    }

    private static string Days(int days) => days == 1 ? "1 day" : $"{days.ToString(CultureInfo.InvariantCulture)} days";

    /// <summary>A right answer's run (#587): the bonus when it reached a milestone, else how far the next one is.</summary>
    private static void AppendStreak(StringBuilder builder, QuizGuessOutcome outcome)
    {
        var streak = outcome.Guess.Streak;
        if (outcome.Guess.BonusPoints > 0)
        {
            builder.Append("🔥 **").Append(streak.ToString(CultureInfo.InvariantCulture)).Append(" in a row!** +")
                .Append(Points(outcome.Guess.BonusPoints)).AppendLine(" bonus.");
        }
        else if (streak >= 2)
        {
            builder.Append("🔥 ").Append(streak.ToString(CultureInfo.InvariantCulture)).Append(" in a row");
            if (outcome.NextMilestone is { } next)
            {
                builder.Append(" · bonus at ").Append(next.ToString(CultureInfo.InvariantCulture));
            }

            builder.AppendLine(".");
        }
    }

    /// <summary>The fastest right answers (#578), so speed shows at the reveal.</summary>
    private static void AppendFastest(StringBuilder builder, AiQuizRound round)
    {
        var fastest = round.Guesses
            .Where(guess => guess.Correct)
            .OrderBy(guess => guess.AnsweredAtUtc)
            .Take(FastestShown)
            .ToList();
        if (fastest.Count == 0)
        {
            return;
        }

        builder.Append("⚡ Fastest: ").AppendJoin(" · ", fastest.Select(guess =>
            $"<@{guess.UserId.ToString(CultureInfo.InvariantCulture)}> {Duration(guess.AnsweredAtUtc - round.AskedAtUtc)}")).AppendLine();
    }

    /// <summary>A short time span: "12 s", "3 min 5 s", "2 h 10 min".</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        var seconds = (long)span.TotalSeconds;
        return seconds switch
        {
            < 60 => $"{seconds.ToString(CultureInfo.InvariantCulture)} s",
            < 3_600 => seconds % 60 == 0
                ? $"{(seconds / 60).ToString(CultureInfo.InvariantCulture)} min"
                : $"{(seconds / 60).ToString(CultureInfo.InvariantCulture)} min {(seconds % 60).ToString(CultureInfo.InvariantCulture)} s",
            _ => seconds / 60 % 60 == 0
                ? $"{(seconds / 3_600).ToString(CultureInfo.InvariantCulture)} h"
                : $"{(seconds / 3_600).ToString(CultureInfo.InvariantCulture)} h {(seconds / 60 % 60).ToString(CultureInfo.InvariantCulture)} min"
        };
    }

    private static void AppendExplanation(StringBuilder builder, AiQuizRound round)
    {
        // The bot's own line first, marked as such; the guide's words and link stay under it (#583).
        if (!string.IsNullOrWhiteSpace(round.HowToTell))
        {
            builder.Append("💡 *How to tell:* ").AppendLine(Escape(round.HowToTell));
        }

        var explanation = Truncate(round.Explanation, MaxExplanationLength);
        if (explanation.Length > 0)
        {
            builder.Append("> ").AppendLine(Escape(explanation));
        }

        builder.Append("-# ").Append(Escape(round.Guide));
        if (!string.IsNullOrWhiteSpace(round.Section))
        {
            builder.Append(" › ").Append(Escape(round.Section));
        }

        builder.Append(" · <").Append(round.SourceUrl).AppendLine(">");
    }

    private static void AppendBoard(
        StringBuilder builder,
        IReadOnlyList<QuizScoreLine> lines,
        IReadOnlyDictionary<ulong, QuizStreak>? streaks,
        IReadOnlyDictionary<ulong, int>? dailyStreaks = null)
    {
        if (lines.Count == 0)
        {
            builder.AppendLine("Nobody has scored yet.");
            return;
        }

        var rank = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            // Ties share a rank: a member's rank is one more than those with more points.
            if (index == 0 || lines[index].Points != lines[index - 1].Points)
            {
                rank = index + 1;
            }

            var line = lines[index];
            var medal = rank switch { 1 => "🥇", 2 => "🥈", 3 => "🥉", _ => $"{rank.ToString(CultureInfo.InvariantCulture)}." };
            builder.Append(medal).Append(" <@").Append(line.UserId.ToString(CultureInfo.InvariantCulture)).Append("> · ")
                .Append(Record(line));
            if (streaks?.GetValueOrDefault(line.UserId) is { Current: >= 2 } streak)
            {
                builder.Append(" · 🔥 ").Append(streak.Current.ToString(CultureInfo.InvariantCulture));
            }

            if (dailyStreaks?.GetValueOrDefault(line.UserId) is >= 2 and var daily)
            {
                builder.Append(" · 📅 ").Append(daily.ToString(CultureInfo.InvariantCulture));
            }

            builder.AppendLine();
        }
    }

    private static string Standing((QuizScoreLine Line, int Rank)? standing) =>
        standing is { } s
            ? $"#{s.Rank.ToString(CultureInfo.InvariantCulture)} with {Record(s.Line)}"
            : "no answers";

    private static string Record(QuizScoreLine line) =>
        $"{Points(line.Points)} ({line.Right.ToString(CultureInfo.InvariantCulture)} of {line.Answered.ToString(CultureInfo.InvariantCulture)} right)";

    /// <summary>Points with their sign when negative ("−7 points"), as a wrong answer scores.</summary>
    private static string Points(int points) =>
        Math.Abs(points) == 1
            ? $"{(points < 0 ? "−" : string.Empty)}1 point"
            : $"{(points < 0 ? "−" : string.Empty)}{Math.Abs(points).ToString(CultureInfo.InvariantCulture)} points";

    private static string Tally(AiQuizRound round) => round.Guesses.Count switch
    {
        0 => "nobody has guessed yet",
        var count => $"{count.ToString(CultureInfo.InvariantCulture)} guessed · {round.RightGuesses.ToString(CultureInfo.InvariantCulture)} right"
    };

    private static string Label(string option) =>
        option.Length <= MaxLabelLength ? option : $"{option[..(MaxLabelLength - 1)]}…";

    internal static string Truncate(string text, int maxLength)
    {
        var flat = text.Trim();
        if (flat.Length <= maxLength)
        {
            return flat;
        }

        var cut = flat.LastIndexOf(' ', maxLength - 1);
        return $"{flat[..(cut > maxLength / 2 ? cut : maxLength - 1)].TrimEnd()}…";
    }

    internal static string Escape(string text) =>
        text.Replace("*", "\\*", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("~", "\\~", StringComparison.Ordinal)
            .Replace("`", "\\`", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal);
}
