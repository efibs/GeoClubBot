using Configuration;
using Entities;
using FluentAssertions;
using GeoClubBot.Tests.TestBuilders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Quiz;
using UseCases.UseCases.AI.Retrieval;
using UseCases.UseCases.AI.Tools;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.AI;

/// <summary>
/// Which question a quiz asks (#491): a rated picture that makes the question wanted; "which country" or
/// "where in" by what the picture's clue tells when no country is named (#538); "where in" or "what is
/// typical" when the member named the country; a few pictures rated on the spot when none fits.
/// </summary>
public sealed class StartQuizRoundHandlerTests
{
    private const string Model = "vendor/vision:free";

    private const string Rating = """
        Country shown: no
        Region shown: no
        Country: easy
        Country wrong: Latvia; Lithuania; Finland
        Region: no
        Clue: no
        """;

    private readonly IKnowledgeIndex _index = Substitute.For<IKnowledgeIndex>();
    private readonly IAiQuizItemRepository _items = Substitute.For<IAiQuizItemRepository>();
    private readonly IAiQuizRoundRepository _rounds = Substitute.For<IAiQuizRoundRepository>();
    private readonly IAiQuizReportRepository _reports = Substitute.For<IAiQuizReportRepository>();
    private readonly IChatModelClient _chat = Substitute.For<IChatModelClient>();
    private readonly IChatModelCatalog _catalog = Substitute.For<IChatModelCatalog>();
    private readonly IImageRelay _relay = Substitute.For<IImageRelay>();
    private readonly IInsetMapDetector _insetMaps = Substitute.For<IInsetMapDetector>();
    private readonly IAiBudgetRepository _budget = Substitute.For<IAiBudgetRepository>();
    private readonly IPlaceDirectory _places = Substitute.For<IPlaceDirectory>();
    private readonly IQuizPictureComposer _composer = Substitute.For<IQuizPictureComposer>();
    private readonly AiQuizConfiguration _settings = new() { Draws = 10, OnTheSpotRatings = 2 };
    private readonly AiConfiguration _ai = new() { Active = true };
    private readonly List<KnowledgeHit> _chunks = [];

    public StartQuizRoundHandlerTests()
    {
        _index.ListCountriesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>(["estonia", "mongolia", "japan", "usa", "united states", "sweden", "norway", "denmark"]));
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([]));
        _index.ReadChunksAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<KnowledgeHit>>(
                [.. _chunks.Where(chunk => call.ArgAt<IReadOnlyList<Guid>>(0).Contains(chunk.Id))]));

        _items.DrawAsync(Arg.Any<QuizItemDraw>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizItem>>([]));
        _items.ReadContentHashesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _rounds.ReadTalliesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>>(new Dictionary<AiQuizQuestionKind, QuizTally>()));
        _places.ReadAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KnownPlace>>([]));
        _reports.ReadRetiredAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<(Guid ChunkId, AiQuizQuestionKind Kind)>>([]));

        _catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([Model]));
        _budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        _relay.ReadAsDataUrlAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<string?>("data:image/png;base64,AAAA"));
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse(Rating, Model, new AiTokenUsage(100, 50)))));
    }

    [Fact]
    public async Task WhichOne_ShowsThePictureWithThreeLookAlikesOfOtherCountries_OnceAModelSaysTheyFit()
    {
        var (_, latvia, finland, lithuania) = WhichOneScene();

        var result = await Handler().Handle(Command() with { WhichOne = true }, CancellationToken.None);

        var round = result.Value;
        round.Kind.Should().Be(AiQuizQuestionKind.WhichOne);
        round.Options.Should().Equal("A", "B", "C", "D");
        round.CountryName.Should().Be("Estonia");
        round.ImageUrl.Should().Be("https://bot.example/composed.jpg");
        round.Explanation.Should().StartWith("Estonian bollards");
        round.NoteOn(round.CorrectIndex).Should().BeNull();
        Enumerable.Range(0, 4).Where(index => index != round.CorrectIndex).Select(index => round.NoteOn(index)!.Split(':')[0])
            .Should().BeEquivalentTo("Latvia", "Finland", "Lithuania");
        _composer.Received(1).Compose(Arg.Is<IReadOnlyList<byte[]>>(pictures => pictures.Count == 4));
        await _chat.Received(1).CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>());
        _rounds.Received(1).Add(round);
        _ = (latvia, finland, lithuania);
    }

    [Theory]
    [InlineData("Same kind: no\nGiven away: no")]
    [InlineData("Same kind: yes\nGiven away: yes")]
    [InlineData("I cannot tell.")]
    public async Task WhichOne_IsNotAsked_WhenTheModelSaysTheyDoNotFit(string reply)
    {
        WhichOneScene();
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse(reply, Model, new AiTokenUsage(100, 10)))));

        var result = await Handler().Handle(Command() with { WhichOne = true }, CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _relay.DidNotReceiveWithAnyArgs().StoreAsync(default!, default);
    }

    [Fact]
    public async Task WhichOne_IsNotAsked_Unchecked_WhenNoAllowanceIsLeft()
    {
        WhichOneScene();
        _budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var result = await Handler().Handle(Command() with { WhichOne = true }, CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    /// <summary>A rated Estonian picture whose look-alikes are two from Latvia, an unrated Swedish one, one from Finland and one from Lithuania.</summary>
    private (KnowledgeHit Estonia, KnowledgeHit Latvia, KnowledgeHit Finland, KnowledgeHit Lithuania) WhichOneScene()
    {
        Rated(AiQuizQuestionKind.Country, "Estonia", AiQuizDifficulty.Easy);
        var estonia = _chunks.Single();
        var latvia = QuizRounds.Picture("Latvian bollards are white with a red band.", "latvia");
        var latviaAgain = QuizRounds.Picture("Latvian bollards again.", "latvia");
        var sweden = QuizRounds.Picture("Swedish bollards.", "sweden");
        var finland = QuizRounds.Picture("Finnish bollards are black with a yellow reflector.", "finland");
        var lithuania = QuizRounds.Picture("Lithuanian bollards have a red reflector.", "lithuania");
        _index.ReadLookAlikesAsync(estonia, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([latvia, latviaAgain, sweden, finland, lithuania]));
        _items.ReadAskableAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid> { latvia.Id, latviaAgain.Id, finland.Id, lithuania.Id }));

        var relayed = $"https://bot.example/api/v1/ai/images/{new string('a', 64)}.jpg";
        _relay.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(relayed));
        _relay.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<RelayedImageContent?>(new RelayedImageContent(new MemoryStream([1, 2, 3]), "image/jpeg")));
        _relay.StoreAsync(Arg.Any<byte[]>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<string>.Success("https://bot.example/composed.jpg")));
        _composer.Compose(Arg.Any<IReadOnlyList<byte[]>>()).Returns([9, 9, 9]);
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse("Same kind: yes\nGiven away: no", Model, new AiTokenUsage(100, 10)))));
        return (estonia, latvia, finland, lithuania);
    }

    [Fact]
    public async Task ARatedPhotoWithAMapOverItsEdge_LosesItsCountryAndRegionQuestions_AndAnotherIsDrawn()
    {
        var withMap = QuizRounds.Picture("Volcanoes can be seen in the northwest of the country.");
        var plain = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.");
        _chunks.AddRange([withMap, plain]);
        _items.DrawAsync(Arg.Any<QuizItemDraw>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<IReadOnlyList<AiQuizItem>>([Item(withMap, AiQuizQuestionKind.Region, "Saaremaa")]),
                Task.FromResult<IReadOnlyList<AiQuizItem>>([Item(plain, AiQuizQuestionKind.Country, "Estonia")]));
        _insetMaps.HasInsetMapAsync(withMap.ImageUrl!, Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Value.ChunkId.Should().Be(plain.Id);
        await _items.Received(1).WithholdAsync(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == withMap.Id),
            Arg.Is<IReadOnlyCollection<AiQuizQuestionKind>>(kinds => kinds.SequenceEqual(new[] { AiQuizQuestionKind.Country, AiQuizQuestionKind.Region })),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task AClueQuestion_IsStillAsked_OfAPhotoWithAMapOverItsEdge()
    {
        Rated(AiQuizQuestionKind.Clue, "The red reflector", AiQuizDifficulty.Easy);
        _insetMaps.HasInsetMapAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var result = await Handler().Handle(Command("Estonia"), CancellationToken.None);

        result.Value.Kind.Should().Be(AiQuizQuestionKind.Clue);
    }

    [Fact]
    public async Task NothingIsRatedOnTheSpot_OfAPhotoWithAMapOverItsEdge_WhenNoClueQuestionIsWanted()
    {
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));
        _insetMaps.HasInsetMapAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        (await Handler().Handle(Command(), CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.NotReady);

        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task WhichOne_NeverShowsAPhotoWithAMapOverItsEdge()
    {
        var (_, _, finland, _) = WhichOneScene();
        _insetMaps.HasInsetMapAsync(finland.ImageUrl!, Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        (await Handler().Handle(Command() with { WhichOne = true }, CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.NotReady);

        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task ARetiredQuestion_IsNeverAsked_EvenWhenThePictureIsDrawn()
    {
        Rated(AiQuizQuestionKind.Country, "Estonia", AiQuizDifficulty.Easy);
        var picture = _chunks.Single();
        _reports.ReadRetiredAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyCollection<(Guid ChunkId, AiQuizQuestionKind Kind)>>([(picture.Id, AiQuizQuestionKind.Country)]));
        _settings.OnTheSpotRatings = 0;

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
    }

    [Fact]
    public async Task ATopic_DrawsOnlyItsPictures_AndIsKeptForAnother()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.");
        _chunks.Add(picture);
        var item = AiQuizItem.Create(picture.Id, 1, QuizPictureRater.ContentHashOf(picture), picture.Country, picture.SourceType, Model, QuizRounds.AskedAt,
            [AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Decoy 1", "Decoy 2", "Decoy 3"], AiQuizDifficulty.Easy)],
            topic: AiQuizTopic.Bollards);
        _items.DrawAsync(Arg.Is<QuizItemDraw>(draw => draw.Topic == AiQuizTopic.Bollards), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizItem>>([item]));

        var result = await Handler().Handle(Command() with { Topic = AiQuizTopic.Bollards }, CancellationToken.None);

        result.Value.AskedTopic.Should().Be(AiQuizTopic.Bollards);
    }

    [Fact]
    public async Task ATopic_IsNeverAskedOfAPictureRatedOnTheSpotAsAnotherTopic()
    {
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse("Topic: vegetation\n" + Rating, Model, new AiTokenUsage(100, 50)))));

        var result = await Handler().Handle(Command() with { Topic = AiQuizTopic.Bollards }, CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _items.Received(1).ReplaceAsync(Arg.Is<AiQuizItem>(rated => rated.Topic == AiQuizTopic.Vegetation), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutACountry_AsksWhichCountry_FromARatedPicture()
    {
        Rated(AiQuizQuestionKind.Country, "Estonia", AiQuizDifficulty.Easy);

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        var round = result.Value;
        round.Kind.Should().Be(AiQuizQuestionKind.Country);
        round.CorrectOption.Should().Be("Estonia");
        round.Options.Should().BeEquivalentTo("Estonia", "Decoy 1", "Decoy 2", "Decoy 3");
        round.CountryName.Should().BeNull("naming the country would answer the question");
        round.Explanation.Should().StartWith("Estonian bollards");
        round.HowToTell.Should().Be("How to tell Estonia.");
        round.OptionNotes.Should().HaveCount(4);
        round.NoteOn(round.Options.IndexOf("Decoy 1")).Should().Be("Why 1.", "each note follows its answer through the shuffle");
        round.NoteOn(round.Options.IndexOf("Decoy 2")).Should().BeNull();
        round.NoteOn(round.Options.IndexOf("Decoy 3")).Should().Be("Why 3.");
        round.NoteOn(round.CorrectIndex).Should().BeNull();
        round.RevealAtUtc.Should().Be(round.AskedAtUtc.AddMinutes(10));
        _rounds.Received(1).Add(round);

        await _items.Received(1).DrawAsync(
            Arg.Is<QuizItemDraw>(draw => draw.Kinds.SequenceEqual(new[] { AiQuizQuestionKind.Country, AiQuizQuestionKind.Region })
                                         && draw.Countries == null
                                         && draw.Difficulties.SequenceEqual(new[] { AiQuizDifficulty.Easy, AiQuizDifficulty.Medium })),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutACountry_AsksWhereInTheCountry_OfAPictureWhoseClueIsRegional()
    {
        Rated(AiQuizQuestionKind.Region, "Northern Honshu", AiQuizDifficulty.Medium, "japan");

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.Kind.Should().Be(AiQuizQuestionKind.Region, "a guy-wire the guide places in northern Honshu teaches where in Japan, not Japan");
        result.Value.CountryName.Should().Be("Japan");
        result.Value.CorrectOption.Should().Be("Northern Honshu");
        result.Value.AskedCountry.Should().BeNull("Another draws from every country again");
    }

    [Fact]
    public async Task AsksAQuestionAtTheDifficultyWanted_WhenThePictureMakesSeveral()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.");
        _chunks.Add(picture);
        var item = AiQuizItem.Create(picture.Id, 1, QuizPictureRater.ContentHashOf(picture), picture.Country, picture.SourceType, Model, QuizRounds.AskedAt,
        [
            AiQuizItemQuestion.Create(AiQuizQuestionKind.Country, "Estonia", ["Latvia", "Lithuania", "Finland"], AiQuizDifficulty.Hard),
            AiQuizItemQuestion.Create(AiQuizQuestionKind.Region, "Saaremaa", ["Harju", "Tartu", "Ida-Viru"], AiQuizDifficulty.Easy)
        ]);
        _items.DrawAsync(Arg.Any<QuizItemDraw>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizItem>>([item]));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Value.Kind.Should().Be(AiQuizQuestionKind.Region);
        result.Value.Difficulty.Should().Be(AiQuizDifficulty.Easy);
    }

    [Fact]
    public async Task WithACountry_AsksWhereInIt()
    {
        Rated(AiQuizQuestionKind.Region, "Khovd", AiQuizDifficulty.Medium, "mongolia");
        Rated(AiQuizQuestionKind.Clue, "The roof rack", AiQuizDifficulty.Medium, "mongolia");

        var result = await Handler().Handle(Command("Mongolia"), CancellationToken.None);

        result.Value.Kind.Should().Be(AiQuizQuestionKind.Region);
        result.Value.CountryName.Should().Be("Mongolia");
        result.Value.CorrectOption.Should().Be("Khovd");
        await _items.DidNotReceive().DrawAsync(Arg.Is<QuizItemDraw>(draw => draw.Kinds.Contains(AiQuizQuestionKind.Country)), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithACountry_AsksWhatIsTypical_WhenNoRegionalClueIsRated()
    {
        Rated(AiQuizQuestionKind.Clue, "The roof rack", AiQuizDifficulty.Medium, "mongolia");

        var result = await Handler().Handle(Command("Mongolia"), CancellationToken.None);

        result.Value.Kind.Should().Be(AiQuizQuestionKind.Clue);
        result.Value.CorrectOption.Should().Be("The roof rack");
    }

    [Fact]
    public async Task DrawsOnlyTheDifficultyAsked()
    {
        Rated(AiQuizQuestionKind.Country, "Estonia", AiQuizDifficulty.Hard);

        await Handler().Handle(Command(difficulty: AiQuizDifficulty.Hard), CancellationToken.None);

        await _items.Received().DrawAsync(
            Arg.Is<QuizItemDraw>(draw => draw.Difficulties.SequenceEqual(new[] { AiQuizDifficulty.Hard })),
            Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ForgetsARatingWhosePictureChanged_AndAsksTheNext()
    {
        var changed = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.");
        var kept = QuizRounds.Picture("Estonian bollards have a red reflector.");
        _chunks.Add(changed with { Text = "Since re-indexed with other words." });
        _chunks.Add(kept);
        _items.DrawAsync(Arg.Is<QuizItemDraw>(draw => draw.Kinds.Contains(AiQuizQuestionKind.Country)), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizItem>>([Item(changed, AiQuizQuestionKind.Country, "Estonia"), Item(kept, AiQuizQuestionKind.Country, "Estonia")]));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Value.ChunkId.Should().Be(kept.Id);
        await _items.Received(1).RemoveAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { changed.Id })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RatesAPictureOnTheSpot_WhenNoRatedOneFits_FromTheWholeAllowance()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.");
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([picture]));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : null);
        result.Value.CorrectOption.Should().Be("Estonia");
        result.Value.Options.Should().BeEquivalentTo("Estonia", "Latvia", "Lithuania", "Finland");
        await _items.Received(1).ReplaceAsync(Arg.Is<AiQuizItem>(item => item.ChunkId == picture.Id && item.ModelId == Model), Arg.Any<CancellationToken>());
        await _budget.Received(1).TryReserveRequestsAsync(Arg.Any<DateOnly>(), 1, _ai.OpenRouter.DailyRequestBudget, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RatesAPictureOnTheSpot_WithTheDifficultyItsEarlierGuessesTaught()
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.");
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([picture]));
        _rounds.ReadTalliesAsync(picture.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<AiQuizQuestionKind, QuizTally>>(
                new Dictionary<AiQuizQuestionKind, QuizTally> { [AiQuizQuestionKind.Country] = new(10, 9) }));
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse(Rating.Replace("Country: easy", "Country: hard"), Model, new AiTokenUsage(100, 50)))));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Value.Difficulty.Should().Be(AiQuizDifficulty.Easy, "9 of 10 members got this picture right when it was asked before");
        await _items.Received(1).ReplaceAsync(
            Arg.Is<AiQuizItem>(item => item.Questions.Single().RatedDifficulty == AiQuizDifficulty.Hard && item.Questions.Single().Guesses == 10),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LeavesAPictureForLater_WhenItsWritingCannotBeCheckedAgainstTheTowns()
    {
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse("Map: no\nText: Nittedal\n" + Rating, Model, new AiTokenUsage(100, 50)))));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _places.Received().ReadAsync(Arg.Any<CancellationToken>());
        await _items.DidNotReceiveWithAnyArgs().ReplaceAsync(default!, default);
    }

    [Fact]
    public async Task AsksNothingOfAPicture_WhoseWritingNamesATownOfItsCountry()
    {
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));
        _places.ReadAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KnownPlace>>(
            [new KnownPlace(KnownPlaceKind.Town, "Tallinn", [], "EE", null, null, [], 59.4, 24.7, 430_000, null)]));
        _chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Success(new AiChatResponse("Map: no\nText: Tallinn 12\n" + Rating, Model, new AiTokenUsage(100, 50)))));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _items.Received(1).ReplaceAsync(
            Arg.Is<AiQuizItem>(item => item.Questions.Count == 0
                                       && item.PictureText == "Tallinn 12"
                                       && item.Withheld.SequenceEqual(new[] { "its writing names Tallinn" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaysItIsNotReady_WhenTheAllowanceIsSpent()
    {
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));
        _budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));

        var result = await Handler().Handle(Command(), CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
        _rounds.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task RatesNothingOnTheSpot_WhenTurnedOff()
    {
        _settings.OnTheSpotRatings = 0;
        _index.SampleAsync(Arg.Any<KnowledgeSample>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<KnowledgeHit>>([QuizRounds.Picture("Estonian bollards carry a red reflector on a black band, unlike Latvian ones.")]));

        (await Handler().Handle(Command(), CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.NotReady);
        await _chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Theory]
    [InlineData("Atlantis", "No indexed guide covers")]
    [InlineData("Scandinavia", "is several countries")]
    public async Task RefusesACountryItCannotPlace(string country, string reason)
    {
        var result = await Handler().Handle(Command(country), CancellationToken.None);

        result.Error.Code.Should().Be(QuizErrorCodes.UnknownCountry);
        result.Error.Message.Should().Contain(reason);
    }

    [Fact]
    public async Task IsOff_WhenTurnedOff()
    {
        _settings.Enabled = false;

        (await Handler().Handle(Command(), CancellationToken.None)).Error.Code.Should().Be(QuizErrorCodes.Disabled);
    }

    private static StartQuizRoundCommand Command(string? country = null, AiQuizDifficulty? difficulty = null) =>
        new(100, 1, country, false, difficulty);

    /// <summary>A rated picture that makes one question, drawn for its kind.</summary>
    private void Rated(AiQuizQuestionKind kind, string answer, AiQuizDifficulty difficulty, string country = "estonia")
    {
        var picture = QuizRounds.Picture("Estonian bollards carry a red reflector on a black band.", country);
        _chunks.Add(picture);
        _items.DrawAsync(Arg.Is<QuizItemDraw>(draw => draw.Kinds.Contains(kind)), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiQuizItem>>([Item(picture, kind, answer, difficulty)]));
    }

    private static AiQuizItem Item(KnowledgeHit picture, AiQuizQuestionKind kind, string answer, AiQuizDifficulty difficulty = AiQuizDifficulty.Easy) =>
        AiQuizItem.Create(picture.Id, 1, QuizPictureRater.ContentHashOf(picture), picture.Country, picture.SourceType, Model, QuizRounds.AskedAt,
            [AiQuizItemQuestion.Create(kind, answer, ["Decoy 1", "Decoy 2", "Decoy 3"], difficulty, $"How to tell {answer}.", ["Why 1.", "", "Why 3."])]);

    private StartQuizRoundHandler Handler()
    {
        var retrieval = Options.Create(new AiRetrievalConfiguration());
        var countries = new KnowledgeCountryDirectory(_index, retrieval, TimeProvider.System, NullLogger<KnowledgeCountryDirectory>.Instance);
        var overlap = new MainGuideOverlap(_index, countries, retrieval, NullLogger<MainGuideOverlap>.Instance);
        var rater = new QuizPictureRater(_chat, _catalog, _relay, _insetMaps, _budget, _items, _rounds, new KnownPlaceDirectory(_places), Options.Create(_ai),
            Options.Create(_settings), TimeProvider.System, NullLogger<QuizPictureRater>.Instance);

        var lookAlikes = new QuizLookAlikeQuestion(_index, _items, _reports, _relay, _composer, rater, _chat, _catalog, _budget, TimeProvider.System,
            NullLogger<QuizLookAlikeQuestion>.Instance);

        return new StartQuizRoundHandler(_index, _items, _rounds, _reports, rater, new QuizPictureDraw(_index, _items, countries, rater), overlap, countries,
            lookAlikes, Options.Create(_settings), Options.Create(_ai), TimeProvider.System, NullLogger<StartQuizRoundHandler>.Instance);
    }
}
