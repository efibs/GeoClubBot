namespace Entities;

/// <summary>
/// One quiz question as posted (#491): the picture, the four options in the order shown, and everyone's
/// guess. Anyone may guess once; the answer is shown to all when the asker or an admin reveals it, or
/// once <see cref="RevealAtUtc"/> has passed.
/// </summary>
public class AiQuizRound : BaseEntity
{
    public const int OptionCount = 4;

    public Guid Id { get; private set; }

    /// <summary>The index point the picture is.</summary>
    public Guid ChunkId { get; private set; }

    public AiQuizQuestionKind Kind { get; private set; }

    public AiQuizDifficulty Difficulty { get; private set; }

    /// <summary>The options in the order they are shown.</summary>
    public List<string> Options { get; private set; } = [];

    public int CorrectIndex { get; private set; }

    /// <summary>The country the question is within, as shown ("Where in Mongolia…"); null for a country question.</summary>
    public string? CountryName { get; private set; }

    /// <summary>The guide's title, cited under the answer.</summary>
    public string Guide { get; private set; } = string.Empty;

    /// <summary>The section the picture stands in, cleaned; empty when it has none worth showing.</summary>
    public string Section { get; private set; } = string.Empty;

    /// <summary>What the guide says of the picture: the explanation shown with the answer.</summary>
    public string Explanation { get; private set; } = string.Empty;

    /// <summary>One line on how to tell the answer, in the rating model's words (#583), shown above the guide's; null when none.</summary>
    public string? HowToTell { get; private set; }

    /// <summary>Per option, in the order shown, what would have pointed to it (#584); empty for the right one and where none was written.</summary>
    public List<string> OptionNotes { get; private set; } = [];

    /// <summary>The note on one option; null for the right one and where there is none.</summary>
    public string? NoteOn(int option) =>
        option >= 0 && option < OptionNotes.Count && option != CorrectIndex && OptionNotes[option].Length > 0 ? OptionNotes[option] : null;

    public string SourceUrl { get; private set; } = string.Empty;

    public string ImageUrl { get; private set; } = string.Empty;

    /// <summary>The filters it was drawn with, so "Another" draws alike: the country as the member wrote it.</summary>
    public string? AskedCountry { get; private set; }

    public bool LesserKnownOnly { get; private set; }

    /// <summary>The difficulty asked for; null when the member left it to the quiz.</summary>
    public AiQuizDifficulty? AskedDifficulty { get; private set; }

    /// <summary>The topic the member asked for (#581), so "another" draws the same; null for any.</summary>
    public AiQuizTopic? AskedTopic { get; private set; }

    public ulong ChannelId { get; private set; }

    /// <summary>The message the question was posted as; null until it is posted.</summary>
    public ulong? MessageId { get; private set; }

    public ulong AskedByUserId { get; private set; }

    public DateTimeOffset AskedAtUtc { get; private set; }

    /// <summary>When the answer is shown to everyone if nobody reveals it sooner.</summary>
    public DateTimeOffset RevealAtUtc { get; private set; }

    public DateTimeOffset? RevealedAtUtc { get; private set; }

    /// <summary>Seconds a right answer scores in full (#578); null when its points do not fall with time.</summary>
    public int? SpeedFullSeconds { get; private set; }

    /// <summary>The share of its value (in percent) a right answer scores just before the reveal.</summary>
    public int SpeedLowestPercent { get; private set; } = 100;

    /// <summary>How the round's right answers lose points with time; null when they do not.</summary>
    public AiQuizSpeedRule? Speed =>
        SpeedFullSeconds is { } seconds ? new AiQuizSpeedRule(TimeSpan.FromSeconds(seconds), SpeedLowestPercent) : null;

    public List<AiQuizGuess> Guesses { get; private set; } = [];

    /// <summary>The series it belongs to (#576); null for a question asked on its own.</summary>
    public Guid? SeriesId { get; private set; }

    /// <summary>Its place in the series, from 1; 0 for a question asked on its own.</summary>
    public int SeriesPosition { get; private set; }

    /// <summary>The questions drawn for its series; 0 for a question asked on its own.</summary>
    public int SeriesSize { get; private set; }

    /// <summary>A series question drawn ahead and not yet posted: nobody can see or guess it.</summary>
    public bool IsQueued { get; private set; }

    /// <summary>The day it is the daily question of (#577), in the schedule's time zone; null for any other.</summary>
    public DateOnly? DailyDate { get; private set; }

    /// <summary>
    /// For a practice question (#579): the only member who sees and answers it. It is never posted in the
    /// channel, scores nothing and stores no guess; the answer reveals it.
    /// </summary>
    public ulong? PracticeUserId { get; private set; }

    /// <summary>A "which country" question's country is its answer; the others name the one they are within.</summary>
    public string? QuestionCountry => Kind == AiQuizQuestionKind.Country ? CorrectOption : CountryName;

    public bool IsRevealed => RevealedAtUtc is not null;

    public string CorrectOption => Options[CorrectIndex];

    public int RightGuesses => Guesses.Count(guess => guess.Correct);

    /// <param name="options">The options in the order to show them, the right one among them.</param>
    /// <param name="speed">How right answers lose points with time (#578); null scores them in full whenever they came.</param>
    public static AiQuizRound Create(
        Guid chunkId,
        AiQuizQuestionKind kind,
        AiQuizDifficulty difficulty,
        IReadOnlyList<string> options,
        int correctIndex,
        string? countryName,
        string guide,
        string section,
        string explanation,
        string sourceUrl,
        string imageUrl,
        string? askedCountry,
        bool lesserKnownOnly,
        AiQuizDifficulty? askedDifficulty,
        ulong channelId,
        ulong askedByUserId,
        DateTimeOffset askedAtUtc,
        TimeSpan revealAfter,
        AiQuizSpeedRule? speed = null,
        string? howToTell = null,
        IReadOnlyList<string>? optionNotes = null,
        AiQuizTopic? askedTopic = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Count != OptionCount)
        {
            throw new ArgumentException($"A quiz question has {OptionCount} options.", nameof(options));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(correctIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(correctIndex, OptionCount);

        return new AiQuizRound
        {
            Id = Guid.NewGuid(),
            ChunkId = chunkId,
            Kind = kind,
            Difficulty = difficulty,
            Options = [.. options],
            CorrectIndex = correctIndex,
            CountryName = countryName,
            Guide = guide,
            Section = section,
            Explanation = explanation,
            SourceUrl = sourceUrl,
            ImageUrl = imageUrl,
            AskedCountry = askedCountry,
            LesserKnownOnly = lesserKnownOnly,
            AskedDifficulty = askedDifficulty,
            ChannelId = channelId,
            AskedByUserId = askedByUserId,
            AskedAtUtc = askedAtUtc,
            RevealAtUtc = askedAtUtc + revealAfter,
            SpeedFullSeconds = speed is null ? null : (int)speed.FullFor.TotalSeconds,
            SpeedLowestPercent = speed?.LowestPercent ?? 100,
            HowToTell = howToTell,
            OptionNotes = optionNotes is { Count: OptionCount } ? [.. optionNotes] : [],
            AskedTopic = askedTopic
        };
    }

    public void AttachMessage(ulong messageId) => MessageId = messageId;

    /// <summary>
    /// Makes the round a question of a series (#576), queued: nobody sees it until <see cref="Open"/> asks it.
    /// </summary>
    public void JoinSeries(Guid seriesId, int position, int size)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, position);
        SeriesId = seriesId;
        SeriesPosition = position;
        SeriesSize = size;
        IsQueued = true;
    }

    /// <summary>
    /// Makes the round the daily question of <paramref name="date"/> (#577): open until the next one is
    /// posted, and scored in full however late it is answered, since everyone gets the day.
    /// </summary>
    public void MakeDaily(DateOnly date, DateTimeOffset revealAtUtc)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(revealAtUtc, AskedAtUtc);
        DailyDate = date;
        RevealAtUtc = revealAtUtc;
        SpeedFullSeconds = null;
        SpeedLowestPercent = 100;
    }

    /// <summary>
    /// Asks a series question now: it stays open for <paramref name="openFor"/>, and speed points (#578)
    /// fall over that time. False when it is no queued question.
    /// </summary>
    public bool Open(DateTimeOffset nowUtc, TimeSpan openFor, AiQuizSpeedRule? speed)
    {
        if (!IsQueued)
        {
            return false;
        }

        IsQueued = false;
        AskedAtUtc = nowUtc;
        RevealAtUtc = nowUtc + openFor;
        SpeedFullSeconds = speed is null ? null : (int)speed.FullFor.TotalSeconds;
        SpeedLowestPercent = speed?.LowestPercent ?? 100;
        return true;
    }

    /// <summary>The member's guess, or null when they have not guessed.</summary>
    /// <summary>Makes this a practice question of <paramref name="userId"/>'s (#579).</summary>
    public void ForPractice(ulong userId)
    {
        PracticeUserId = userId;
        SpeedFullSeconds = null;
        SpeedLowestPercent = 100;
    }

    /// <summary>
    /// The practising member's answer: whether it was right, or null when it is no practice of theirs, is
    /// answered already or is no option. Nothing is scored; the round is revealed.
    /// </summary>
    public bool? AnswerPractice(ulong userId, int optionIndex, DateTimeOffset nowUtc)
    {
        if (PracticeUserId != userId || IsRevealed || optionIndex < 0 || optionIndex >= Options.Count)
        {
            return null;
        }

        RevealedAtUtc = nowUtc;
        return optionIndex == CorrectIndex;
    }

    public AiQuizGuess? GuessOf(ulong userId) => Guesses.FirstOrDefault(guess => guess.UserId == userId);

    /// <summary>
    /// Records a member's one guess, scored by the question's difficulty: its value when right, a third of
    /// it lost when wrong (#588). Null when they have
    /// guessed already, the answer is out, or the option is none of the four.
    /// </summary>
    /// <param name="streakBefore">The member's right answers in a row before this one (#587).</param>
    /// <param name="streaks">The bonus for reaching a run of right answers; null pays none.</param>
    public AiQuizGuess? Guess(ulong userId, int optionIndex, DateTimeOffset nowUtc, int streakBefore = 0, AiQuizStreakBonus? streaks = null)
    {
        if (IsRevealed || IsQueued || PracticeUserId is not null || optionIndex < 0 || optionIndex >= Options.Count || GuessOf(userId) is not null)
        {
            return null;
        }

        var correct = optionIndex == CorrectIndex;
        var points = correct && Speed is { } speed
            ? speed.PointsFor(AiQuizScoring.ValueOf(Difficulty), nowUtc - AskedAtUtc, RevealAtUtc - AskedAtUtc)
            : AiQuizScoring.PointsFor(Difficulty, correct);
        var streak = correct ? Math.Max(0, streakBefore) + 1 : 0;
        var bonus = correct && streaks is not null ? streaks.BonusFor(points, streak) : 0;
        var guess = AiQuizGuess.Create(Id, userId, optionIndex, correct, points + bonus, nowUtc, streak, bonus);
        Guesses.Add(guess);
        return guess;
    }

    /// <summary>Shows the answer to everyone; false when it already was.</summary>
    public bool Reveal(DateTimeOffset nowUtc)
    {
        if (IsRevealed || IsQueued)
        {
            return false;
        }

        RevealedAtUtc = nowUtc;
        return true;
    }

    private AiQuizRound()
    {
    }
}

/// <summary>One member's guess at a quiz question, and what it scored.</summary>
public class AiQuizGuess
{
    public Guid RoundId { get; private set; }

    public ulong UserId { get; private set; }

    public int OptionIndex { get; private set; }

    public bool Correct { get; private set; }

    /// <summary>
    /// What the guess scored: the question's value when right (less for a slow answer, #578, plus any
    /// streak bonus), minus a third of it when wrong (#588).
    /// </summary>
    public int Points { get; private set; }

    public DateTimeOffset AnsweredAtUtc { get; private set; }

    /// <summary>The member's right answers in a row with this one (#587); 0 for a wrong answer.</summary>
    public int Streak { get; private set; }

    /// <summary>Of <see cref="Points"/>, the bonus for reaching a streak milestone.</summary>
    public int BonusPoints { get; private set; }

    internal static AiQuizGuess Create(
        Guid roundId,
        ulong userId,
        int optionIndex,
        bool correct,
        int points,
        DateTimeOffset answeredAtUtc,
        int streak,
        int bonusPoints) =>
        new()
        {
            RoundId = roundId,
            UserId = userId,
            OptionIndex = optionIndex,
            Correct = correct,
            Points = points,
            AnsweredAtUtc = answeredAtUtc,
            Streak = streak,
            BonusPoints = bonusPoints
        };

    private AiQuizGuess()
    {
    }
}

/// <summary>
/// What a quiz answer scores (#588): 10, 20 or 30 for a right easy, medium or hard one, and a third of that
/// lost for a wrong one (3, 7, 10), so guessing blindly among four no longer earns points on average.
/// </summary>
public static class AiQuizScoring
{
    /// <summary>Points per step of difficulty.</summary>
    public const int PointsPerLevel = 10;

    /// <summary>What a right answer to a question of this difficulty is worth.</summary>
    public static int ValueOf(AiQuizDifficulty difficulty) => (int)difficulty * PointsPerLevel;

    /// <summary>What a wrong answer loses: a third of the value, rounded to the nearest point.</summary>
    public static int CostOf(AiQuizDifficulty difficulty) =>
        (int)Math.Round(ValueOf(difficulty) / 3.0, MidpointRounding.AwayFromZero);

    /// <summary>The points an answer scores, negative when wrong.</summary>
    public static int PointsFor(AiQuizDifficulty difficulty, bool correct) =>
        correct ? ValueOf(difficulty) : -CostOf(difficulty);
}

/// <summary>
/// Speed points (#578): a right answer scores in full for <paramref name="FullFor"/> after the question is
/// posted, then less, evenly, down to <paramref name="LowestPercent"/> of its value at the reveal. A wrong
/// answer's cost does not change with time.
/// </summary>
public sealed record AiQuizSpeedRule(TimeSpan FullFor, int LowestPercent)
{
    /// <param name="value">What the right answer is worth in full.</param>
    /// <param name="answeredAfter">How long after the question was posted the answer came.</param>
    /// <param name="openFor">How long the question is open: from posting to its reveal.</param>
    public int PointsFor(int value, TimeSpan answeredAfter, TimeSpan openFor)
    {
        var falling = openFor - FullFor;
        if (answeredAfter <= FullFor || falling <= TimeSpan.Zero)
        {
            return value;
        }

        var share = Math.Min(1.0, (answeredAfter - FullFor) / falling);
        var lowest = Math.Clamp(LowestPercent, 0, 100) / 100.0;
        return (int)Math.Round(value * (1.0 - (share * (1.0 - lowest))), MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// The bonus for right answers in a row (#587): the answer that makes a run reach one of
/// <paramref name="Milestones"/> scores <paramref name="BonusPercent"/> more. A run passes each milestone
/// once, so each pays once per run.
/// </summary>
public sealed record AiQuizStreakBonus(IReadOnlyList<int> Milestones, int BonusPercent)
{
    /// <param name="points">What the answer scored before the bonus.</param>
    /// <param name="streak">The run with this answer.</param>
    public int BonusFor(int points, int streak) =>
        points > 0 && Milestones.Contains(streak)
            ? (int)Math.Round(points * Math.Max(0, BonusPercent) / 100.0, MidpointRounding.AwayFromZero)
            : 0;

    /// <summary>The next milestone after a run of <paramref name="streak"/>; null when none is left.</summary>
    public int? NextAfter(int streak) =>
        Milestones.Where(milestone => milestone > streak).Order().Cast<int?>().FirstOrDefault();
}
