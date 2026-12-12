using System.Globalization;
using System.Text;
using Constants;
using Discord;
using Entities;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;

namespace GeoClubBot.Discord.InputAdapters.Interactions.AI;

/// <summary>
/// An admin's review of quiz questions (#585): one question at a time with what the rating made of its
/// picture, what members made of the question, its reports, and Keep / Retire / Reinstate / Next. Pure.
/// </summary>
public static class AiQuizReviewFormatter
{
    private const int MaxExplanationLength = 300;
    private const int MaxPictureTextLength = 200;
    private const int MaxReportsListed = 5;

    public const char KeepAction = 'k';
    public const char RetireAction = 'r';
    public const char ReinstateAction = 'i';
    public const char NextAction = 'n';

    public static string Text(QuizReview? review, QuizReviewQueue queue)
    {
        if (review is null)
        {
            return queue == QuizReviewQueue.Retired
                ? "🔍 **Quiz review** · No question is retired."
                : "🔍 **Quiz review** · Nothing to review: no question is reported, and an admin has looked at every new one.";
        }

        var question = review.Question;
        var builder = new StringBuilder();
        builder.Append("🔍 **Quiz review** · ")
            .Append((review.Position + 1).ToString(CultureInfo.InvariantCulture)).Append(" of ")
            .Append(review.Count.ToString(CultureInfo.InvariantCulture))
            .AppendLine(queue == QuizReviewQueue.Retired ? " retired" : " to review");

        builder.Append("**").Append(review.Preview is { } preview ? AiQuizFormatter.Ask(preview) : KindLabel(question.Kind)).Append("** ")
            .Append(AiQuizFormatter.DifficultyLabel(question.Difficulty));
        if (question.Difficulty != question.RatedDifficulty)
        {
            builder.Append(" (rated ").Append(AiQuizFormatter.DifficultyLabel(question.RatedDifficulty)).Append(')');
        }

        builder.AppendLine();
        builder.Append("✅ ").Append(AiQuizFormatter.Escape(question.Answer)).Append(" · ❌ ")
            .AppendJoin(", ", question.Decoys.Select(AiQuizFormatter.Escape)).AppendLine();
        foreach (var decoy in question.Decoys)
        {
            if (question.NoteOn(decoy) is { } note)
            {
                builder.Append("-# ↳ ").Append(AiQuizFormatter.Escape(decoy)).Append(": ").AppendLine(AiQuizFormatter.Escape(note));
            }
        }

        if (!string.IsNullOrWhiteSpace(question.HowToTell))
        {
            builder.Append("💡 *How to tell:* ").AppendLine(AiQuizFormatter.Escape(question.HowToTell));
        }

        if (review.Preview is { } shown)
        {
            builder.Append("-# ").Append(AiQuizFormatter.Escape(shown.Guide));
            if (!string.IsNullOrWhiteSpace(shown.Section))
            {
                builder.Append(" › ").Append(AiQuizFormatter.Escape(shown.Section));
            }

            builder.Append(" · <").Append(shown.SourceUrl).AppendLine(">");
            builder.Append("> ").AppendLine(AiQuizFormatter.Escape(AiQuizFormatter.Truncate(shown.Explanation, MaxExplanationLength)));
        }
        else
        {
            builder.AppendLine("⚠️ The picture is no longer in the index, so the question is not asked.");
        }

        if (review.Item.PictureText is { Length: > 0 } writing)
        {
            builder.Append("📝 Writing on the picture: “")
                .Append(AiQuizFormatter.Escape(AiQuizFormatter.Truncate(writing, MaxPictureTextLength))).AppendLine("”");
        }

        if (review.Item.Withheld.Count > 0)
        {
            builder.Append("🚫 Not asked of it: ").AppendJoin("; ", review.Item.Withheld.Select(AiQuizFormatter.Escape)).AppendLine();
        }

        var others = review.Item.Questions.Where(other => other.Kind != question.Kind).Select(other => KindLabel(other.Kind)).ToList();
        if (others.Count > 0)
        {
            builder.Append("🧩 Also asked of it: ").AppendJoin(", ", others).AppendLine();
        }

        builder.Append("🤖 Rated ").Append(Timestamp(review.Item.RatedAtUtc, 'D'));
        if (review.Item.Topic is { } topic)
        {
            builder.Append(" as *").Append(AiQuizTopics.NameOf(topic).ToLowerInvariant()).Append('*');
        }

        if (review.Item.ModelId is { Length: > 0 } model)
        {
            builder.Append(" by `").Append(model).Append('`');
        }

        builder.AppendLine();
        builder.Append("👥 ").AppendLine(Record(question));
        AppendReports(builder, review.Reports);

        if (review.Retired is { } retired)
        {
            builder.Append("🗑️ Retired ").Append(Timestamp(retired.RetiredAtUtc, 'R')).Append(" by <@")
                .Append(retired.RetiredByUserId.ToString(CultureInfo.InvariantCulture)).Append('>');
            if (retired.Reason is { } reason)
            {
                builder.Append(" (").Append(AiQuizFormatter.ReasonLabel(reason).ToLowerInvariant()).Append(')');
            }

            builder.AppendLine();
        }
        else if (question.ReviewedAtUtc is { } reviewedAt && question.ReviewedByUserId is { } reviewer)
        {
            builder.Append("👀 Kept ").Append(Timestamp(reviewedAt, 'R')).Append(" by <@")
                .Append(reviewer.ToString(CultureInfo.InvariantCulture)).AppendLine(">");
        }

        return builder.ToString().TrimEnd();
    }

    public static Embed? Picture(QuizReview? review) =>
        review?.Preview is { } preview ? new EmbedBuilder().WithImageUrl(preview.ImageUrl).Build() : null;

    public static MessageComponent Buttons(QuizReview? review, QuizReviewQueue queue)
    {
        var builder = new ComponentBuilder();
        if (review is null)
        {
            return builder.Build();
        }

        if (review.Retired is null)
        {
            builder.WithButton("Keep", Id(KeepAction, queue, review.Position, review.Question), ButtonStyle.Success, new Emoji("✅"));
            builder.WithButton("Retire", Id(RetireAction, queue, review.Position, review.Question), ButtonStyle.Danger, new Emoji("🗑️"));
        }
        else
        {
            builder.WithButton("Reinstate", Id(ReinstateAction, queue, review.Position, review.Question), ButtonStyle.Success, new Emoji("♻️"));
        }

        // Next only when there is another question to go to.
        if (review.Count > 1)
        {
            builder.WithButton("Next", Id(NextAction, queue, review.Position, review.Question), ButtonStyle.Secondary, new Emoji("⏭️"));
        }

        return builder.Build();
    }

    /// <summary>A review button's id: <c>ai-quiz-review:{action}:{queue}:{position}:{chunkId}:{kind}</c>.</summary>
    public static string Id(char action, QuizReviewQueue queue, int position, AiQuizItemQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);

        return string.Create(CultureInfo.InvariantCulture,
            $"{ComponentIds.AiQuizReviewButtonId}:{action}:{(int)queue}:{position}:{question.ChunkId:N}:{(int)question.Kind}");
    }

    /// <summary>Reads a review button's id after its prefix; null when it is none.</summary>
    public static (char Action, QuizReviewQueue Queue, int Position, Guid ChunkId, AiQuizQuestionKind Kind)? Read(
        string action, string queue, string position, string chunkId, string kind) =>
        action is [KeepAction or RetireAction or ReinstateAction or NextAction]
        && int.TryParse(queue, NumberStyles.None, CultureInfo.InvariantCulture, out var queueValue)
        && Enum.IsDefined((QuizReviewQueue)queueValue)
        && int.TryParse(position, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
        && AiQuizFormatter.ReadQuestionId(chunkId, kind) is { } question
            ? (action[0], (QuizReviewQueue)queueValue, at, question.ChunkId, question.Kind)
            : null;

    private static string Record(AiQuizItemQuestion question) => question.Guesses switch
    {
        0 => "Not guessed yet",
        var guesses => string.Create(CultureInfo.InvariantCulture,
            $"{guesses} {(guesses == 1 ? "guess" : "guesses")}, {question.RightGuesses * 100 / guesses} % right")
    };

    private static void AppendReports(StringBuilder builder, IReadOnlyList<AiQuizReport> reports)
    {
        if (reports.Count == 0)
        {
            builder.AppendLine("🚩 No reports");
            return;
        }

        var open = reports.Where(report => report.DismissedAtUtc is null).ToList();
        var dismissed = reports.Count - open.Count;
        builder.Append("🚩 ");
        if (open.Count == 0)
        {
            builder.Append("No open reports");
        }
        else
        {
            builder.Append(open.Count.ToString(CultureInfo.InvariantCulture)).Append(open.Count == 1 ? " report: " : " reports: ")
                .AppendJoin(", ", open.Take(MaxReportsListed).Select(report =>
                    $"{AiQuizFormatter.ReasonLabel(report.Reason).ToLowerInvariant()} (<@{report.UserId.ToString(CultureInfo.InvariantCulture)}>{(report.ByAdmin ? ", admin" : string.Empty)})"));
            if (open.Count > MaxReportsListed)
            {
                builder.Append(", …");
            }
        }

        if (dismissed > 0)
        {
            builder.Append(" · ").Append(dismissed.ToString(CultureInfo.InvariantCulture)).Append(" answered before");
        }

        builder.AppendLine();
    }

    private static string KindLabel(AiQuizQuestionKind kind) => kind switch
    {
        AiQuizQuestionKind.Region => "where in the country",
        AiQuizQuestionKind.Clue => "what is typical",
        _ => "which country"
    };

    private static string Timestamp(DateTimeOffset at, char style) =>
        string.Create(CultureInfo.InvariantCulture, $"<t:{at.ToUnixTimeSeconds()}:{style}>");
}
