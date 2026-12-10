using System.ComponentModel.DataAnnotations;

namespace Configuration;

/// <summary>
/// One lesser-known clue with its picture, posted to a channel on a schedule. The clues in the indexed
/// guides are otherwise seen only when someone happens to ask the right question; this puts one in
/// front of everyone. Drawn at random from the guides other than PlonkIt, the guide every player has
/// read, leaving out what PlonkIt has a tip like, and never one posted recently. With <see cref="Check"/>
/// on, a free vision model looks at each candidate first (#555).
/// </summary>
public class AiClueOfTheDayConfiguration : IValidatableObject
{
    public const string SectionName = "AI:ClueOfTheDay";

    /// <summary>Off by default: a channel has to be chosen first.</summary>
    public bool Enabled { get; set; }

    /// <summary>The channel the clue is posted to.</summary>
    public ulong? TextChannelId { get; set; }

    /// <summary>Days before a clue may be posted again. The index holds thousands of picture clues, so a season is no strain.</summary>
    [Range(1, 3650)]
    public int NoRepeatDays { get; set; } = 180;

    /// <summary>
    /// Leave out clues PlonkIt has a tip like, as a question for "a clue I don't know" does. Off, a
    /// clue of the other guides is posted whether or not PlonkIt carries it too; PlonkIt's own tips are
    /// never drawn either way, since they are what every player has read.
    /// </summary>
    public bool ExcludeMainGuideClues { get; set; } = true;

    /// <summary>
    /// Clues drawn per post to choose from, in case the first were posted recently. Each draw is one
    /// random sample of the index, costing nothing but a moment.
    /// </summary>
    [Range(1, 50)]
    public int Draws { get; set; } = 8;

    /// <summary>What the post opens with. <c>{{guide}}</c> is the guide's title.</summary>
    [MinLength(1)]
    public string Heading { get; set; } = "🧭 **Clue of the day** — from *{{guide}}*";

    /// <summary>The vision model's look at each candidate before it is posted.</summary>
    [Required]
    public AiClueOfTheDayCheckConfiguration Check { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Enabled && TextChannelId is null)
        {
            yield return new ValidationResult($"{nameof(TextChannelId)} is required while the clue of the day is enabled.");
        }

        // Data annotations stop at the section; the check's own ranges are read here.
        var checkResults = new List<ValidationResult>();
        if (Check is not null && !Validator.TryValidateObject(Check, new ValidationContext(Check), checkResults, validateAllProperties: true))
        {
            foreach (var result in checkResults)
            {
                yield return new ValidationResult($"{nameof(Check)}: {result.ErrorMessage}", [.. result.MemberNames.Select(name => $"{nameof(Check)}.{name}")]);
            }
        }
    }
}

/// <summary>
/// A free vision model looks at a candidate clue before it is posted (#555): it turns down a picture that
/// is no clue (an icon, a shape, a badge, a map alone) or words that tell nothing on their own, and for
/// a good one writes a few sentences that stand alone, posted above the guide's own words. One request
/// per candidate looked at, from the day's whole allowance. When no vision model is free or the
/// allowance is spent, the clue is posted unchecked, as before.
/// </summary>
public class AiClueOfTheDayCheckConfiguration
{
    public bool Enabled { get; set; } = true;

    /// <summary>Candidates looked at per post, each one request; when every one is turned down, nothing is posted that day.</summary>
    [Range(1, 50)]
    public int MaxCandidates { get; set; } = 5;

    /// <summary>How long one candidate may take the model before the next is looked at.</summary>
    [Range(5, 600)]
    public int TimeoutSeconds { get; set; } = 90;

    /// <summary>
    /// The free vision models reason before answering; as for the quiz's ratings, "low" follows the rules
    /// in reasonable time. off | low | medium | high | default.
    /// </summary>
    public string Reasoning { get; set; } = "low";

    /// <summary>The reply's budget, thinking included.</summary>
    [Range(100, 32_000)]
    public int MaxReplyTokens { get; set; } = 8_000;
}
