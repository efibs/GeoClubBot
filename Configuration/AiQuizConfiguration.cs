using System.ComponentModel.DataAnnotations;

namespace Configuration;

/// <summary>
/// <c>/ai quiz</c> (#491): a guide picture with four answers to pick from. A free vision model rates each
/// picture once (<see cref="Rating"/>): whether it gives its answer away or says too little on its own,
/// how hard it is, and three plausible wrong answers. Members guess once each; a right answer scores the
/// question's difficulty (1–3), kept for the leaderboard. Once enough members have guessed a question,
/// its difficulty follows how many got it right (<see cref="Learning"/>, #538).
/// </summary>
public class AiQuizConfiguration : IValidatableObject
{
    public const string SectionName = "AI:Quiz";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Pictures drawn from the index when no rated one fits, to find unrated ones to rate on the spot. Most
    /// of a draw is pictures under a bare heading, which make no question.
    /// </summary>
    [Range(1, 200)]
    public int Draws { get; set; } = 24;

    /// <summary>
    /// Whether the quiz keeps to the channels the assistant answers in (<c>AI:AllowedChannelIds</c>).
    /// Off, or with no such list, it works anywhere the command is visible.
    /// </summary>
    public bool OnlyInAllowedChannels { get; set; } = true;

    /// <summary>How long after posting the answer is shown to everyone, unless the asker or an admin reveals it sooner.</summary>
    [Range(1, 1_440)]
    public int RevealAfterMinutes { get; set; } = 10;

    /// <summary>
    /// Unrated pictures a member's quiz may have rated while they wait, when no rated one fits their
    /// choice. Each is one request from the day's whole allowance and about 30 s of waiting; none left,
    /// the quiz says it is not ready.
    /// </summary>
    [Range(0, 10)]
    public int OnTheSpotRatings { get; set; } = 1;

    /// <summary>Members listed on each board of <c>/ai quiz-scores</c>.</summary>
    [Range(1, 25)]
    public int LeaderboardSize { get; set; } = 10;

    /// <summary>The rolling window of the leaderboard's second board, beside all time.</summary>
    [Range(1, 365)]
    public int LeaderboardRecentDays { get; set; } = 7;

    [Required]
    public AiQuizRatingConfiguration Rating { get; set; } = new();

    [Required]
    public AiQuizLearningConfiguration Learning { get; set; } = new();

    [Required]
    public AiQuizSpeedConfiguration Speed { get; set; } = new();

    [Required]
    public AiQuizStreakConfiguration Streaks { get; set; } = new();

    [Required]
    public AiQuizReportsConfiguration Reports { get; set; } = new();

    /// <summary>Series of questions, <c>/ai quiz count:</c> (#576).</summary>
    public AiQuizSeriesConfiguration Series { get; set; } = new();

    /// <summary>The daily question (#577), posted on <c>AI:QuizDailySchedule</c>.</summary>
    public AiQuizDailyConfiguration Daily { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Data annotations stop at the section; the nested sections' own ranges are read here.
        foreach (var (name, section) in new (string, object?)[] { (nameof(Rating), Rating), (nameof(Learning), Learning), (nameof(Speed), Speed), (nameof(Streaks), Streaks), (nameof(Reports), Reports), (nameof(Series), Series) })
        {
            var results = new List<ValidationResult>();
            if (section is not null && !Validator.TryValidateObject(section, new ValidationContext(section), results, validateAllProperties: true))
            {
                foreach (var result in results)
                {
                    yield return new ValidationResult($"{name}: {result.ErrorMessage}", [.. result.MemberNames.Select(member => $"{name}.{member}")]);
                }
            }
        }

        if (Learning is not null && Learning.EasyAtPercent <= Learning.MediumAtPercent)
        {
            yield return new ValidationResult(
                $"{nameof(Learning)}.{nameof(AiQuizLearningConfiguration.EasyAtPercent)} must be above {nameof(AiQuizLearningConfiguration.MediumAtPercent)}.",
                [$"{nameof(Learning)}.{nameof(AiQuizLearningConfiguration.EasyAtPercent)}"]);
        }
    }
}

/// <summary>
/// How a question's difficulty, and so its points, follows the members' guesses (#538): a model rated
/// the Monaco harbour hard. Until <see cref="MinGuesses"/> guesses the model's rating stands; from then on
/// the share of right guesses decides, judged again after every guess, over every time the picture's
/// question was asked.
/// </summary>
public class AiQuizLearningConfiguration
{
    /// <summary>Guesses before the members' verdict replaces the model's; 0 keeps the model's for good.</summary>
    [Range(0, 1_000)]
    public int MinGuesses { get; set; } = 5;

    /// <summary>At least this share right (in percent) makes a question easy.</summary>
    [Range(1, 100)]
    public int EasyAtPercent { get; set; } = 70;

    /// <summary>At least this share right makes a question medium; anything less is hard.</summary>
    [Range(0, 99)]
    public int MediumAtPercent { get; set; } = 40;
}

/// <summary>
/// Speed points (#578): a right answer scores in full for <see cref="FullPointsSeconds"/> after the question
/// is posted, then less, evenly, down to <see cref="LowestPercent"/> of its value when the answer is shown.
/// </summary>
public class AiQuizSpeedConfiguration
{
    /// <summary>Off, a right answer scores in full whenever it came.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long after posting a right answer still scores in full.</summary>
    [Range(0, 86_400)]
    public int FullPointsSeconds { get; set; } = 30;

    /// <summary>The share of its value (in percent) a right answer scores just before the reveal.</summary>
    [Range(0, 100)]
    public int LowestPercent { get; set; } = 50;
}

/// <summary>
/// Answer streaks (#587): right answers in a row over the public questions, a wrong one ending the run.
/// The answer that brings a run to one of <see cref="Milestones"/> scores <see cref="BonusPercent"/> more.
/// </summary>
public class AiQuizStreakConfiguration
{
    /// <summary>
    /// Runs that earn the bonus; empty pays none (streaks are still shown). Null until configured: the
    /// configuration binder adds a list's items to any it finds, so a default list here could never shrink.
    /// </summary>
    public List<int>? Milestones { get; set; }

    /// <summary>The milestones in effect: the configured ones, else 5, 10 and 20.</summary>
    public IReadOnlyList<int> EffectiveMilestones => Milestones ?? [5, 10, 20];

    /// <summary>The bonus, as a share (in percent) of what the milestone answer scored.</summary>
    [Range(0, 1_000)]
    public int BonusPercent { get; set; } = 50;
}

/// <summary>
/// The 🚩 under each quiz question (#582): an admin's report retires the question at once, otherwise
/// <see cref="MembersToRetire"/> different members' reports do. Reports are always stored.
/// </summary>
/// <summary>
/// A series of questions posted one after another in a channel (#576): each stays open
/// <see cref="QuestionSeconds"/>, then its answer is shown and the next is posted.
/// </summary>
public class AiQuizSeriesConfiguration
{
    /// <summary>How long each question of a series stays open. Speed points fall to their lowest by then.</summary>
    [Range(15, 600)]
    public int QuestionSeconds { get; set; } = 60;

    /// <summary>The most questions one series asks.</summary>
    [Range(2, 20)]
    public int MaxQuestions { get; set; } = 20;
}

/// <summary>
/// One question a day in a channel of its own (#577), open until the next is posted, with a streak of
/// days answered right. Off until a channel is set.
/// </summary>
public class AiQuizDailyConfiguration
{
    /// <summary>The channel the daily question is posted in; null leaves it off.</summary>
    public ulong? ChannelId { get; set; }
}

public class AiQuizReportsConfiguration
{
    /// <summary>Where each report is posted for the admins, with the picture and Retire/Reinstate; null posts nowhere.</summary>
    public ulong? ChannelId { get; set; }

    /// <summary>Different members whose reports retire a question.</summary>
    [Range(1, 100)]
    public int MembersToRetire { get; set; } = 2;
}

/// <summary>
/// The vision model's look at each quiz picture: which questions it can fairly ask, how hard each is, and
/// the wrong answers. Run by <c>AiQuizRatingJob</c> after the caption job, within its own share of the day.
/// </summary>
public class AiQuizRatingConfiguration
{
    /// <summary>Whether the background job rates pictures. Off, pictures are only rated when a quiz needs one.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Share of the daily allowance the background job may spend, as a ceiling on the day's shared counter.</summary>
    [Range(1, 100)]
    public int MaxDailyBudgetPercent { get; set; } = 20;

    /// <summary>Pictures rated per run, whatever the allowance.</summary>
    [Range(1, 10_000)]
    public int MaxPicturesPerRun { get; set; } = 60;

    /// <summary>
    /// Which generation of ratings is current. Raise it after a prompt change: every picture is rated again
    /// over the following runs, and only current ratings are asked meanwhile.
    /// </summary>
    [Range(1, int.MaxValue)]
    public int Version { get; set; } = 5;

    /// <summary>How long one picture may take the model before the next is asked.</summary>
    [Range(5, 600)]
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// How much a reasoning model may think before rating: <c>off</c>, <c>low</c>, <c>medium</c>, <c>high</c>, or
    /// <c>default</c> for the model's own. Free vision models reason by default, and one with no bound
    /// spent a whole reply budget thinking and wrote nothing (#491).
    /// </summary>
    [RegularExpression("^(?i)(off|low|medium|high|default)$")]
    public string Reasoning { get; set; } = "low";

    /// <summary>
    /// The reply budget in tokens, thinking included. The rating itself is about 80; on <c>low</c> the free
    /// vision model thought for 2,300–4,000+ tokens (about 30 s), so 4,000 lost some replies.
    /// </summary>
    [Range(100, 32_000)]
    public int MaxReplyTokens { get; set; } = 8_000;

    /// <summary>Unusable or failed replies in a row before a run stops for the day.</summary>
    [Range(1, 100)]
    public int MaxConsecutiveFailures { get; set; } = 3;
}
