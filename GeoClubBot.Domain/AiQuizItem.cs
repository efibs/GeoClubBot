namespace Entities;

/// <summary>
/// What a vision model made of one indexed guide picture for the quiz (#491): the questions it can fairly
/// ask, each with its right answer, three wrong ones and a difficulty. A picture that gives its answer away
/// (a flag, a domain, a labelled map) or says too little on its own has no question of that kind; one with
/// none is kept all the same, so it is never rated twice.
/// </summary>
public class AiQuizItem : BaseEntity
{
    /// <summary>The index point the picture is.</summary>
    public Guid ChunkId { get; private set; }

    /// <summary>The rating's generation (<c>AI:Quiz:Rating:Version</c>); an older one is rated again.</summary>
    public int Version { get; private set; }

    /// <summary>
    /// The picture and words the rating was made of (<c>QuizContentHash</c>). A guide re-indexed with new
    /// words under the same chunk id rates again rather than ask a question its picture no longer fits.
    /// </summary>
    public string ContentHash { get; private set; } = string.Empty;

    /// <summary>The country the index files the picture under, as it spells it; null when none.</summary>
    public string? Country { get; private set; }

    /// <summary>The guide family, so a lesser-known quiz can leave PlonkIt out without reading the index.</summary>
    public string? SourceType { get; private set; }

    /// <summary>The model that rated it, for telling a bad batch apart later.</summary>
    public string? ModelId { get; private set; }

    public DateTimeOffset RatedAtUtc { get; private set; }

    public List<AiQuizItemQuestion> Questions { get; private set; } = [];

    /// <summary>The words the model copied off the picture, for an admin reviewing it (#585); null when none.</summary>
    public string? PictureText { get; private set; }

    /// <summary>Why questions the model judged fair were not kept ("a map", "its writing names Oslo"), for the review (#585).</summary>
    public List<string> Withheld { get; private set; } = [];

    public const int MaxPictureTextLength = 2048;

    /// <summary>What the picture is about, as the rating model tagged it (#581); null for ratings from before.</summary>
    public AiQuizTopic? Topic { get; private set; }

    public static AiQuizItem Create(
        Guid chunkId,
        int version,
        string contentHash,
        string? country,
        string? sourceType,
        string? modelId,
        DateTimeOffset ratedAtUtc,
        IEnumerable<AiQuizItemQuestion> questions,
        string? pictureText = null,
        IEnumerable<string>? withheld = null,
        AiQuizTopic? topic = null)
    {
        ArgumentNullException.ThrowIfNull(questions);

        return new AiQuizItem
        {
            ChunkId = chunkId,
            Version = version,
            ContentHash = contentHash,
            Country = country,
            SourceType = sourceType,
            ModelId = modelId,
            RatedAtUtc = ratedAtUtc,
            Questions = [.. questions.Select(question => question.For(chunkId))],
            PictureText = pictureText is { Length: > MaxPictureTextLength } ? pictureText[..MaxPictureTextLength] : pictureText,
            Withheld = [.. withheld ?? []],
            Topic = topic
        };
    }

    /// <summary>The question of one kind, or null when the picture makes none of it.</summary>
    public AiQuizItemQuestion? QuestionOf(AiQuizQuestionKind kind) =>
        Questions.FirstOrDefault(question => question.Kind == kind);

    private AiQuizItem()
    {
    }
}

/// <summary>
/// One question a picture makes: the right answer, three wrong ones, and how hard it is. The model's
/// difficulty stands until enough members have guessed; then the share who got it right decides (#538),
/// since a model rated the Monaco harbour hard.
/// </summary>
public class AiQuizItemQuestion
{
    public Guid ChunkId { get; private set; }

    public AiQuizQuestionKind Kind { get; private set; }

    public string Answer { get; private set; } = string.Empty;

    public List<string> Decoys { get; private set; } = [];

    /// <summary>How hard it is as asked and scored: the members' verdict once there is one, else the model's.</summary>
    public AiQuizDifficulty Difficulty { get; private set; }

    /// <summary>How hard the model judged it.</summary>
    public AiQuizDifficulty RatedDifficulty { get; private set; }

    /// <summary>Guesses at this picture's question of this kind, over every time it was asked.</summary>
    public int Guesses { get; private set; }

    /// <summary>Of <see cref="Guesses"/>, the right ones.</summary>
    public int RightGuesses { get; private set; }

    /// <summary>When an admin last looked at the question and kept, retired or reinstated it (#585); null when none has.</summary>
    public DateTimeOffset? ReviewedAtUtc { get; private set; }

    public ulong? ReviewedByUserId { get; private set; }

    /// <summary>An admin has looked at the question: it leaves the review queue until it is reported again.</summary>
    public void MarkReviewed(ulong userId, DateTimeOffset nowUtc)
    {
        ReviewedAtUtc = nowUtc;
        ReviewedByUserId = userId;
    }

    /// <summary>One line on how to tell the right answer from the picture, in the rating model's words (#583); null when it wrote none.</summary>
    public string? HowToTell { get; private set; }

    public const int MaxHowToTellLength = 200;

    /// <summary>
    /// Per wrong answer, in the order of <see cref="Decoys"/>, what would have pointed to it instead (#584);
    /// an empty string where the model could not back one. Empty when it wrote none.
    /// </summary>
    public List<string> DecoyNotes { get; private set; } = [];

    /// <summary>The note on one wrong answer; null when there is none.</summary>
    public string? NoteOn(string decoy)
    {
        var index = Decoys.FindIndex(candidate => string.Equals(candidate, decoy, StringComparison.Ordinal));
        return index >= 0 && index < DecoyNotes.Count && DecoyNotes[index].Length > 0 ? DecoyNotes[index] : null;
    }

    public static AiQuizItemQuestion Create(
        AiQuizQuestionKind kind,
        string answer,
        IEnumerable<string> decoys,
        AiQuizDifficulty difficulty,
        string? howToTell = null,
        IReadOnlyList<string>? decoyNotes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(answer);
        ArgumentNullException.ThrowIfNull(decoys);

        return new AiQuizItemQuestion
        {
            Kind = kind,
            Answer = answer,
            Decoys = [.. decoys],
            Difficulty = difficulty,
            RatedDifficulty = difficulty,
            HowToTell = howToTell is { Length: > MaxHowToTellLength } ? howToTell[..MaxHowToTellLength] : howToTell,
            DecoyNotes = decoyNotes is { Count: > 0 } ? [.. decoyNotes] : []
        };
    }

    /// <summary>Takes how members have done on the question so far, and judges its difficulty by it.</summary>
    /// <param name="guesses">Every guess at it so far.</param>
    /// <param name="right">Of those, the right ones.</param>
    public void Learn(int guesses, int right, AiQuizDifficultyLearning learning)
    {
        ArgumentNullException.ThrowIfNull(learning);
        ArgumentOutOfRangeException.ThrowIfNegative(guesses);
        ArgumentOutOfRangeException.ThrowIfNegative(right);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(right, guesses);

        Guesses = guesses;
        RightGuesses = right;
        Difficulty = learning.Judge(RatedDifficulty, guesses, right);
    }

    internal AiQuizItemQuestion For(Guid chunkId) =>
        new()
        {
            ChunkId = chunkId,
            Kind = Kind,
            Answer = Answer,
            Decoys = [.. Decoys],
            Difficulty = Difficulty,
            RatedDifficulty = RatedDifficulty,
            Guesses = Guesses,
            RightGuesses = RightGuesses,
            HowToTell = HowToTell,
            DecoyNotes = [.. DecoyNotes]
        };

    private AiQuizItemQuestion()
    {
    }
}

/// <summary>
/// How a quiz question's difficulty follows the members' guesses (#538): from <paramref name="MinGuesses"/>
/// on, at least <paramref name="EasyAtPercent"/> right is easy, at least <paramref name="MediumAtPercent"/>
/// medium, anything less hard. Before that the model's rating stands.
/// </summary>
/// <param name="MinGuesses">Guesses needed before the members' verdict counts; 0 never learns.</param>
public sealed record AiQuizDifficultyLearning(int MinGuesses, int EasyAtPercent, int MediumAtPercent)
{
    public AiQuizDifficulty Judge(AiQuizDifficulty rated, int guesses, int right)
    {
        if (MinGuesses <= 0 || guesses < MinGuesses)
        {
            return rated;
        }

        // In whole numbers, so 70 % of 10 is exactly 7 right.
        var percent = right * 100;
        return percent >= EasyAtPercent * guesses ? AiQuizDifficulty.Easy
            : percent >= MediumAtPercent * guesses ? AiQuizDifficulty.Medium
            : AiQuizDifficulty.Hard;
    }
}
