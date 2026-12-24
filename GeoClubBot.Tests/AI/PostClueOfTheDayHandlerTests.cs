using Configuration;
using Entities;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.ClueOfTheDay;
using UseCases.UseCases.AI.Conversations;
using UseCases.UseCases.AI.Retrieval;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>
/// The clue of the day: a clue drawn as for "a clue I don't know yet", not one posted recently, posted
/// like an answer and recorded whether or not the post went out; with the vision check on (#555), the
/// first candidate a model approves, posted with its explanation.
/// </summary>
public sealed class PostClueOfTheDayHandlerTests
{
    private const ulong Channel = 4242;

    private readonly IKnowledgeIndex _index = Substitute.For<IKnowledgeIndex>();
    private readonly IAiCluePostRepository _posts = Substitute.For<IAiCluePostRepository>();
    private readonly IAiChannelPublisher _publisher = Substitute.For<IAiChannelPublisher>();
    private const string Model = "vision/free";

    private readonly IChatModelClient _chat = Substitute.For<IChatModelClient>();
    private readonly IChatModelCatalog _catalog = Substitute.For<IChatModelCatalog>();
    private readonly IImageRelay _relay = Substitute.For<IImageRelay>();
    private readonly IAiBudgetRepository _budget = Substitute.For<IAiBudgetRepository>();
    private readonly AiClueOfTheDayConfiguration _settings = new()
    {
        Enabled = true,
        TextChannelId = Channel,
        Draws = 3,
        Check = new AiClueOfTheDayCheckConfiguration { Enabled = false }
    };
    private readonly AiConfiguration _ai = new() { Active = true };
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 11, 13, 17, 0, 0, TimeSpan.Zero));
    private readonly List<AiCluePost> _recorded = [];

    public PostClueOfTheDayHandlerTests()
    {
        _posts.ReadChunkIdsPostedSinceAsync(Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new HashSet<Guid>()));
        _posts.When(posts => posts.Add(Arg.Any<AiCluePost>())).Do(call => _recorded.Add(call.Arg<AiCluePost>()));
        _publisher.PostAsync(Arg.Any<ulong>(), Arg.Any<AiAnswer>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(777));
        _catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([Model]));
        _budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));
        _relay.ReadAsDataUrlAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<string?>("data:image/png;base64,AAAA"));
    }

    private const string Approval = """
        Picture: yes
        Words: yes
        Reason: none
        Explanation: In Lạng Sơn, look for a white band painted at eye height on the poles.
        """;

    private const string Rejection = """
        Picture: no
        Words: yes
        Reason: an arrow icon, no clue
        Explanation: none
        """;

    [Fact]
    public async Task Check_PostsTheFirstApprovedClue_WithItsExplanation_AboveTheGuidesWords()
    {
        _settings.Check.Enabled = true;
        var icon = Clue("guide-a", "Description: snowy mountain ranges both to the south and north-west + small trees.");
        var good = Clue("guide-b", "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else.");
        Draws(icon, good);
        Replies(Rejection, Approval);

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.SourceUrl.Should().Be(good.SourceUrl);
        await _publisher.Received(1).PostAsync(Channel,
            Arg.Is<AiAnswer>(answer =>
                answer.Text.Contains("In Lạng Sơn, look for a white band painted at eye height on the poles.\n\n> *The guide:*\n> In Lạng Sơn the poles")
                && answer.ModelUsed == Model
                && answer.Images[0].ImageUrl == good.ImageUrl),
            Arg.Any<CancellationToken>());

        _recorded.Should().HaveCount(2);
        _recorded[0].Should().BeEquivalentTo(new { ChunkId = icon.Id, MessageId = (ulong?)null, RejectedReason = "an arrow icon, no clue" });
        _recorded[1].Should().BeEquivalentTo(new { ChunkId = good.Id, MessageId = (ulong?)777, RejectedReason = (string?)null });
    }

    [Fact]
    public async Task Check_PostsNothing_WhenEveryCandidateLookedAtIsTurnedDown_UpToTheLimit()
    {
        _settings.Check.Enabled = true;
        _settings.Check.MaxCandidates = 2;
        Draws(
            Clue("guide-a", "A first clue drawn, long enough to count as a clue of its own in the index."),
            Clue("guide-b", "A second clue drawn, long enough to count as a clue of its own in the index."),
            Clue("guide-c", "A third clue drawn, long enough to count as a clue of its own in the index."));
        Replies(Rejection, Rejection, Approval);

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.Error.Code.Should().Be(ClueOfTheDayErrorCodes.AllRejected);
        await _chat.ReceivedWithAnyArgs(2).CompleteAsync(default!, default);
        await _publisher.DidNotReceiveWithAnyArgs().PostAsync(default, default!, default);
        _recorded.Should().HaveCount(2).And.OnlyContain(post => post.RejectedReason != null && post.MessageId == null);
    }

    [Fact]
    public async Task Check_PostsUnchecked_WhenNoVisionModelIsFree()
    {
        _settings.Check.Enabled = true;
        var clue = Clue("guide-a", "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else.");
        Draws(clue);
        _catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([]));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _publisher.Received(1).PostAsync(Channel,
            Arg.Is<AiAnswer>(answer => !answer.Text.Contains("The guide:") && answer.ModelUsed == ClueOfTheDayPost.NoModel),
            Arg.Any<CancellationToken>());
        await _budget.Received(1).ReleaseRequestsAsync(Arg.Any<DateOnly>(), 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Check_PostsUnchecked_WhenTheAllowanceIsSpent()
    {
        _settings.Check.Enabled = true;
        Draws(Clue("guide-a", "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else."));
        _budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task Check_PostsACandidateNotTurnedDown_Unchecked_WhenTheOtherLooksFailed()
    {
        _settings.Check.Enabled = true;
        _settings.Check.MaxCandidates = 2;
        var icon = Clue("guide-a", "A first clue drawn, long enough to count as a clue of its own in the index.");
        var other = Clue("guide-b", "A second clue drawn, long enough to count as a clue of its own in the index.");
        Draws(icon, other);
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>()).Returns(
            Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse(Rejection, Model, new AiTokenUsage(10, 5)))),
            Task.FromResult(Result<AiChatResponse>.Failure(Error.Unexpected("ai.request_failed", "Upstream failed."))));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.Value.SourceUrl.Should().Be(other.SourceUrl);
        _recorded.Select(post => post.ChunkId).Should().Equal(icon.Id, other.Id);
    }

    [Fact]
    public async Task PostsADrawnClue_ToTheConfiguredChannel_AndRecordsIt()
    {
        var clue = Clue("guide-a", "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else.");
        Draws(clue);

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.MessageId.Should().Be(777);
        result.Value.SourceUrl.Should().Be(clue.SourceUrl);

        await _publisher.Received(1).PostAsync(Channel,
            Arg.Is<AiAnswer>(answer => answer.Text.Contains("Clue of the day") && answer.Images.Count == 1 && answer.Images[0].ImageUrl == clue.ImageUrl),
            Arg.Any<CancellationToken>());

        var recorded = _recorded.Should().ContainSingle().Subject;
        recorded.ChunkId.Should().Be(clue.Id);
        recorded.ChannelId.Should().Be(Channel);
        recorded.MessageId.Should().Be(777);
        recorded.PostedAtUtc.Should().Be(_clock.GetUtcNow());
    }

    [Fact]
    public async Task PostsTheGuidesOtherPictureOfTheSameWords_AndRecordsBoth()
    {
        var photo = Clue("guide-a", "The Naryn river is very blue. Below is an image of the location and where it is located.");
        var map = photo with { Id = Guid.NewGuid(), ImageUrl = "https://bot.example/api/v1/ai/images/map.png", LocalKey = "3-img-2" };
        Draws(photo);
        _index.ReadSourceChunksAsync("gslides", "guide-a", Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([map, photo]));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _publisher.Received(1).PostAsync(Channel,
            Arg.Is<AiAnswer>(answer => answer.Images.Select(image => image.ImageUrl).SequenceEqual(new[] { photo.ImageUrl!, map.ImageUrl! })),
            Arg.Any<CancellationToken>());
        _recorded.Select(post => post.ChunkId).Should().Equal(photo.Id, map.Id);
    }

    [Fact]
    public async Task PostsTheClueAlone_WhenItsGuideCannotBeRead()
    {
        Draws(Clue("guide-a", "In Lạng Sơn the poles carry a white band at eye height, seen nowhere else."));
        _index.ReadSourceChunksAsync(default!, default!, default, default)
            .ReturnsForAnyArgs(Task.FromException<IReadOnlyList<KnowledgeHit>>(new InvalidOperationException("index down")));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _publisher.Received(1).PostAsync(Channel, Arg.Is<AiAnswer>(answer => answer.Images.Count == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Check_PostsTheGuidesWordsAlone_WhenTheExplanationReadsARoadNumberOffThePicture()
    {
        _settings.Check.Enabled = true;
        var clue = Clue("guide-a", "The Naryn river is very blue and it follows in between 2 huge mountains into the Toktogul reservoir.");
        Draws(clue);
        Replies("Picture: yes\nWords: yes\nReason: none\nExplanation: Look for a blue river between mountains and M41 painted on the road.");

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _publisher.Received(1).PostAsync(Channel,
            Arg.Is<AiAnswer>(answer => answer.Text.Contains(clue.Text) && !answer.Text.Contains("M41") && answer.ModelUsed == ClueOfTheDayPost.NoModel),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SkipsAClue_PostedWithinTheNoRepeatWindow()
    {
        var recent = Clue("guide-a", "A clue posted last month, long enough to count as a clue of its own in the index.");
        var fresh = Clue("guide-b", "A clue never posted before, long enough to count as a clue of its own in the index.");
        Draws(recent, fresh);
        _posts.ReadChunkIdsPostedSinceAsync(Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new HashSet<Guid> { recent.Id }));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.Value.SourceUrl.Should().Be(fresh.SourceUrl);
        await _posts.Received().ReadChunkIdsPostedSinceAsync(_clock.GetUtcNow() - TimeSpan.FromDays(180), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaysSo_WhenEveryDrawWasPostedRecently()
    {
        var clue = Clue("guide-a", "A clue posted last month, long enough to count as a clue of its own in the index.");
        Draws(clue);
        _posts.ReadChunkIdsPostedSinceAsync(Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new HashSet<Guid> { clue.Id }));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(ClueOfTheDayErrorCodes.NothingToPost);
        await _publisher.DidNotReceiveWithAnyArgs().PostAsync(default, default!, default);
        _recorded.Should().BeEmpty();
    }

    [Fact]
    public async Task RecordsTheClue_EvenWhenThePostFails_SoItIsNotDrawnAgainSoon()
    {
        Draws(Clue("guide-a", "A clue the channel refused, long enough to count as a clue of its own in the index."));
        _publisher.PostAsync(Arg.Any<ulong>(), Arg.Any<AiAnswer>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(null));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        result.Error.Code.Should().Be(ClueOfTheDayErrorCodes.NotPosted);
        _recorded.Should().ContainSingle().Which.MessageId.Should().BeNull();
    }

    [Fact]
    public async Task PostsToTheAdminsChannel_WhenAsked_EvenWhileTheScheduleIsOff()
    {
        _settings.Enabled = false;
        _settings.TextChannelId = null;
        Draws(Clue("guide-a", "A clue for the admin trying it out, long enough to count as a clue of its own."));

        var result = await Handler().Handle(new PostClueOfTheDayCommand(ChannelId: 99), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        await _publisher.Received(1).PostAsync(99, Arg.Any<AiAnswer>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RefusesTheSchedule_WhileOff_OrWithoutAChannel()
    {
        _settings.Enabled = false;
        (await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None)).Error.Code.Should().Be(ClueOfTheDayErrorCodes.Disabled);

        _settings.Enabled = true;
        _settings.TextChannelId = null;
        (await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None)).Error.Code.Should().Be(ClueOfTheDayErrorCodes.NoChannel);

        _ai.Active = false;
        _settings.TextChannelId = Channel;
        (await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None)).Error.Code.Should().Be(ClueOfTheDayErrorCodes.Disabled);

        await _index.DidNotReceiveWithAnyArgs().SampleAsync(default!, default);
    }

    [Fact]
    public async Task DrawsAsManyAsConfigured_LeavingPlonkItOut()
    {
        Draws(Clue("guide-a", "A clue long enough to count as a clue of its own, about a short white bollard."));

        await Handler().Handle(new PostClueOfTheDayCommand(), CancellationToken.None);

        await _index.Received(1).SampleAsync(
            Arg.Is<KnowledgeSample>(sample => sample.Limit == 3 * 8 && sample.Kind == KnowledgeChunkKind.Image && sample.ExcludedSourceType == MainGuideOverlap.MainGuide),
            Arg.Any<CancellationToken>());
    }

    private PostClueOfTheDayHandler Handler()
    {
        var retrieval = Options.Create(new AiRetrievalConfiguration());
        var countries = new KnowledgeCountryDirectory(_index, retrieval, TimeProvider.System, NullLogger<KnowledgeCountryDirectory>.Instance);
        var sampler = new ClueSampler(
            _index,
            new MainGuideOverlap(_index, countries, retrieval, NullLogger<MainGuideOverlap>.Instance),
            retrieval,
            NullLogger<ClueSampler>.Instance);

        var check = new ClueOfTheDayCheck(
            _chat, _catalog, _relay, _budget, Options.Create(_ai), Options.Create(_settings), _clock, NullLogger<ClueOfTheDayCheck>.Instance);

        return new PostClueOfTheDayHandler(
            sampler, _index, check, _posts, _publisher, Options.Create(_settings), Options.Create(_ai), _clock, NullLogger<PostClueOfTheDayHandler>.Instance);
    }

    private void Replies(string first, params string[] rest) =>
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>()).Returns(
            Reply(first),
            [.. rest.Select(Reply)]);

    private static Task<Result<AiChatResponse>> Reply(string text) =>
        Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse(text, Model, new AiTokenUsage(100, 50))));

    private void Draws(params KnowledgeHit[] clues) =>
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>(clues));

    private static KnowledgeHit Clue(string guide, string text) =>
        new(Guid.NewGuid(), 0f, KnowledgeChunkKind.Image, text, $"https://docs.google.com/presentation/d/{guide}/edit",
            $"https://bot.example/api/v1/ai/images/{guide}.png", "A guide", null, "A guide > Slide 3", null, 0, "gslides", guide, "3-img-1");
}
