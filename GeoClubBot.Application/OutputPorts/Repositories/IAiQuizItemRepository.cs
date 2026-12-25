using Entities;

namespace UseCases.OutputPorts.Repositories;

/// <param name="Kinds">The kinds of question wanted, any one of them: drawn together, so a picture of each is as likely as its share.</param>
/// <param name="Difficulties">The difficulties allowed, as the question is asked now (learned from guesses, else rated).</param>
/// <param name="Version">Only ratings of this generation.</param>
/// <param name="Countries">Every spelling the index files the country under; null for any country.</param>
/// <param name="ExcludedSourceType">A guide family to leave out (PlonkIt, for a lesser-known quiz); null for none.</param>
/// <param name="Topic">Only pictures of this topic (#581); null for any.</param>
/// <param name="ExcludedChunkIds">Pictures to leave out: a series' questions drawn before (#576).</param>
public sealed record QuizItemDraw(
    IReadOnlyCollection<AiQuizQuestionKind> Kinds,
    IReadOnlyCollection<AiQuizDifficulty> Difficulties,
    int Version,
    IReadOnlyCollection<string>? Countries = null,
    string? ExcludedSourceType = null,
    AiQuizTopic? Topic = null,
    IReadOnlyCollection<Guid>? ExcludedChunkIds = null);

public interface IAiQuizItemRepository
{
    /// <summary>
    /// Rated pictures that make one of the questions asked, at one of the difficulties, with their
    /// questions: those never asked first, then those asked longest ago, at random among equals.
    /// </summary>
    Task<IReadOnlyList<AiQuizItem>> DrawAsync(QuizItemDraw draw, int count, CancellationToken cancellationToken = default);

    /// <summary>For each of the chunks rated in this generation, the content hash its rating was made of.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ReadContentHashesAsync(
        IReadOnlyCollection<Guid> chunkIds,
        int version,
        CancellationToken cancellationToken = default);

    /// <summary>A picture's question of one kind, tracked for changes; null when its rating makes none.</summary>
    /// <summary>
    /// Of <paramref name="chunkIds"/>, the pictures rated under <paramref name="version"/> with at least one
    /// fair question: no giveaway, no map, nothing their writing names (#580's look-alikes must pass as much).
    /// </summary>
    Task<IReadOnlySet<Guid>> ReadAskableAsync(IReadOnlyCollection<Guid> chunkIds, int version, CancellationToken cancellationToken = default);

    Task<AiQuizItemQuestion?> ReadQuestionAsync(Guid chunkId, AiQuizQuestionKind kind, CancellationToken cancellationToken = default);

    /// <summary>Stores a rating in place of any earlier one of the same picture.</summary>
    Task ReplaceAsync(AiQuizItem item, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the questions of these kinds from the pictures at once and for good, noting why; the rating and
    /// its other questions stay, so no picture is rated again for it.
    /// </summary>
    Task WithholdAsync(
        IReadOnlyCollection<Guid> chunkIds,
        IReadOnlyCollection<AiQuizQuestionKind> kinds,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>Forgets the ratings of pictures no longer in the index, or changed since.</summary>
    Task RemoveAsync(IReadOnlyCollection<Guid> chunkIds, CancellationToken cancellationToken = default);

    /// <summary>Pictures rated in this generation, and how many of them make at least one question.</summary>
    /// <summary>
    /// The question at <paramref name="skip"/> of an admin's review queue (#585), with how many the queue holds;
    /// null when it holds fewer. To review: reported questions first (most open reports first), then questions
    /// of the current rating no admin has looked at, newest rating first. Retired: newest retirement first.
    /// </summary>
    Task<QuizReviewEntry?> ReadReviewAsync(QuizReviewQueue queue, int version, int skip, CancellationToken cancellationToken = default);

    Task<(int Rated, int WithQuestions)> CountAsync(int version, CancellationToken cancellationToken = default);
}

/// <summary>The two lists an admin reviews quiz questions in (#585).</summary>
public enum QuizReviewQueue
{
    /// <summary>Reported questions, then new ones no admin has looked at.</summary>
    ToReview,

    /// <summary>Retired questions, to reinstate.</summary>
    Retired
}

/// <param name="Item">The picture's rating, its questions included.</param>
/// <param name="Question">The question under review.</param>
/// <param name="Count">How many questions the queue holds now, this one included.</param>
public sealed record QuizReviewEntry(AiQuizItem Item, AiQuizItemQuestion Question, int Count);
