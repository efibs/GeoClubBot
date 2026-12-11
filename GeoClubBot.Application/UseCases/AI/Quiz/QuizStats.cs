using Entities;
using UseCases.OutputPorts.Repositories;

namespace UseCases.UseCases.AI.Quiz;

/// <summary>How a member did at one country, region or topic: answers given and how many were right.</summary>
public sealed record QuizAccuracy(string Name, int Answers, int Right)
{
    public int Percent => Answers == 0 ? 0 : (int)Math.Round(100.0 * Right / Answers, MidpointRounding.AwayFromZero);
}

/// <summary>A country a member took for another in "which country" questions: how often.</summary>
public sealed record QuizConfusion(string Country, string TakenFor, int Times);

/// <summary>A member's quiz stats (#586): their accuracy by country, region and topic, and what they miss most.</summary>
/// <param name="Countries">By country, most answered first.</param>
/// <param name="Regions">"Where in X" questions by the right region, most answered first.</param>
/// <param name="Topics">By topic, most answered first.</param>
/// <param name="MostMissed">Countries by wrong answers, most first.</param>
/// <param name="Confusions">The countries most taken for another.</param>
public sealed record QuizStats(
    ulong UserId,
    int Answers,
    int Right,
    IReadOnlyList<QuizAccuracy> Countries,
    IReadOnlyList<QuizAccuracy> Regions,
    IReadOnlyList<QuizAccuracy> Topics,
    IReadOnlyList<QuizAccuracy> MostMissed,
    IReadOnlyList<QuizConfusion> Confusions)
{
    /// <summary>The most lines each list shows.</summary>
    public const int ListLength = 8;

    /// <summary>The most confusions shown.</summary>
    public const int ConfusionCount = 5;

    public int Percent => Answers == 0 ? 0 : (int)Math.Round(100.0 * Right / Answers, MidpointRounding.AwayFromZero);

    /// <summary>Folds a member's answers into their stats. Pure.</summary>
    public static QuizStats Of(ulong userId, IReadOnlyCollection<QuizAnswerRecord> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        var countries = Accuracy(answers.Where(answer => answer.Country is not null), answer => answer.Country!);
        var regions = Accuracy(
            answers.Where(answer => answer is { Kind: AiQuizQuestionKind.Region, Region: not null }),
            answer => answer.Country is null ? answer.Region! : $"{answer.Region} ({answer.Country})");
        var topics = Accuracy(answers.Where(answer => answer.Topic is not null), answer => AiQuizTopics.NameOf(answer.Topic!.Value));
        var mostMissed = countries
            .Where(country => country.Right < country.Answers)
            .OrderByDescending(country => country.Answers - country.Right)
            .ThenBy(country => country.Percent)
            .ThenBy(country => country.Name, StringComparer.Ordinal)
            .Take(ListLength)
            .ToList();
        var confusions = answers
            .Where(answer => answer is { Kind: AiQuizQuestionKind.Country, Correct: false, Country: not null })
            .GroupBy(answer => (answer.Country!, answer.Chosen))
            .Select(group => new QuizConfusion(group.Key.Item1, group.Key.Chosen, group.Count()))
            .OrderByDescending(confusion => confusion.Times)
            .ThenBy(confusion => confusion.Country, StringComparer.Ordinal)
            .ThenBy(confusion => confusion.TakenFor, StringComparer.Ordinal)
            .Take(ConfusionCount)
            .ToList();

        return new QuizStats(
            userId,
            answers.Count,
            answers.Count(answer => answer.Correct),
            countries.Take(ListLength).ToList(),
            regions.Take(ListLength).ToList(),
            topics.Take(ListLength).ToList(),
            mostMissed,
            confusions);
    }

    private static List<QuizAccuracy> Accuracy(IEnumerable<QuizAnswerRecord> answers, Func<QuizAnswerRecord, string> nameOf) =>
        answers
            .GroupBy(nameOf, StringComparer.OrdinalIgnoreCase)
            .Select(group => new QuizAccuracy(group.First() is var first ? nameOf(first) : group.Key, group.Count(), group.Count(answer => answer.Correct)))
            .OrderByDescending(accuracy => accuracy.Answers)
            .ThenBy(accuracy => accuracy.Name, StringComparer.Ordinal)
            .ToList();
}
