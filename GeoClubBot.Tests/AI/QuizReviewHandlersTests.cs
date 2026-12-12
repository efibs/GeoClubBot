using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Retrieval;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>An admin's review of quiz questions (#585).</summary>
public sealed class QuizReviewHandlersTests
{
    private readonly IAiQuizItemRepository _items = Substitute.For<IAiQuizItemRepository>();
    private readonly IAiQuizReportRepository _reports = Substitute.For<IAiQuizReportRepository>();
    private readonly IKnowledgeIndex _index = Substitute.For<IKnowledgeIndex>();
    private readonly FakeTimeProvider _time = new(QuizRounds.AskedAt.AddDays(1));
    private readonly KnowledgeHit _picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.");
    private readonly AiQuizItem _item;

    public QuizReviewHandlersTests()
    {
        _item = AiQuizItem.Create(_picture.Id, 1, "hash", "estonia", "plonkit", "vendor/vision:free", QuizRounds.AskedAt,
            [AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Easy)],
            "EESTI", ["the guide's clue is country-wide"]);
        _index.ReadChunksAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([_picture]));
        _reports.ReadAsync(Arg.Any<Guid>(), Arg.Any<AiQuizQuestionKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizReport>>([]));
    }

    [Fact]
    public async Task Read_ShowsTheQuestionAsItWouldBeAsked()
    {
        _items.ReadReviewAsync(QuizReviewQueue.ToReview, Arg.Any<int>(), Arg.Is(0), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<QuizReviewEntry?>(new QuizReviewEntry(_item, _item.Questions[0], 3)));

        var review = (await Read(QuizReviewQueue.ToReview, 0)).Value!;

        review.Preview!.ImageUrl.Should().Be(_picture.ImageUrl);
        review.Preview.Options.Should().BeEquivalentTo("Estonia", "Latvia", "Lithuania", "Finland");
        review.Count.Should().Be(3);
        review.Position.Should().Be(0);
        review.Retired.Should().BeNull();
    }

    [Fact]
    public async Task Read_PastTheEnd_StartsTheListOver()
    {
        _items.ReadReviewAsync(QuizReviewQueue.ToReview, Arg.Any<int>(), Arg.Is(0), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<QuizReviewEntry?>(new QuizReviewEntry(_item, _item.Questions[0], 1)));

        var review = (await Read(QuizReviewQueue.ToReview, 4)).Value!;

        review.Position.Should().Be(0);
    }

    [Fact]
    public async Task Read_AnEmptyList_IsNoQuestion() =>
        (await Read(QuizReviewQueue.Retired, 0)).Value.Should().BeNull();

    [Fact]
    public async Task Read_APictureGoneFromTheIndex_HasNoPreview()
    {
        _index.ReadChunksAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([]));
        _items.ReadReviewAsync(QuizReviewQueue.ToReview, Arg.Any<int>(), Arg.Is(0), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<QuizReviewEntry?>(new QuizReviewEntry(_item, _item.Questions[0], 1)));

        (await Read(QuizReviewQueue.ToReview, 0)).Value!.Preview.Should().BeNull();
    }

    [Fact]
    public async Task Keep_TakesTheQuestionOffTheList_AndAnswersItsReports()
    {
        var question = _item.Questions[0];
        _items.ReadQuestionAsync(_item.ChunkId, AiQuizQuestionKind.Country, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiQuizItemQuestion?>(question));
        var report = AiQuizReport.Create(QuizRounds.Round(), 7, false, AiQuizReportReason.TooEasy, QuizRounds.AskedAt);
        _reports.ReadAsync(_item.ChunkId, AiQuizQuestionKind.Country, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizReport>>([report]));

        var kept = await new KeepQuizQuestionHandler(_items, _reports, _time)
            .Handle(new KeepQuizQuestionCommand(_item.ChunkId, AiQuizQuestionKind.Country, 9), CancellationToken.None);

        kept.Value.Should().BeTrue();
        question.ReviewedByUserId.Should().Be(9UL);
        question.ReviewedAtUtc.Should().Be(_time.GetUtcNow());
        report.DismissedAtUtc.Should().Be(_time.GetUtcNow());
    }

    [Fact]
    public async Task Keep_AQuestionRatedAgainSince_IsNotFound()
    {
        var kept = await new KeepQuizQuestionHandler(_items, _reports, _time)
            .Handle(new KeepQuizQuestionCommand(_item.ChunkId, AiQuizQuestionKind.Region, 9), CancellationToken.None);

        kept.Error.Code.Should().Be(QuizErrorCodes.RoundNotFound);
    }

    [Fact]
    public async Task Retiring_AlsoTakesTheQuestionOffTheList()
    {
        var question = _item.Questions[0];
        _items.ReadQuestionAsync(_item.ChunkId, AiQuizQuestionKind.Country, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AiQuizItemQuestion?>(question));

        await new SetQuizQuestionRetiredHandler(_items, _reports, _time)
            .Handle(new SetQuizQuestionRetiredCommand(_item.ChunkId, AiQuizQuestionKind.Country, 9, Retire: true), CancellationToken.None);

        question.ReviewedByUserId.Should().Be(9UL);
        _reports.Received(1).Retire(Arg.Is<AiQuizRetiredQuestion>(retired => retired.ChunkId == _item.ChunkId));
    }

    private Task<Result<QuizReview?>> Read(QuizReviewQueue queue, int skip) =>
        new ReadQuizReviewHandler(_items, _reports, _index, Options.Create(new AiQuizConfiguration()), _time)
            .Handle(new ReadQuizReviewQuery(queue, skip), CancellationToken.None);
}
