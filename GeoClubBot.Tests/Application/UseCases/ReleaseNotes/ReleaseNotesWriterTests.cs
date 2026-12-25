using FluentAssertions;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>
/// The AI writes a release's notes with requests from the day's allowance (#573): given back when no model is
/// free, never thrown for, and only a reply in the form asked for becomes notes. A model that fails is followed
/// by another (#693).
/// </summary>
public sealed class ReleaseNotesWriterTests
{
    private readonly ReleaseNotesHarness _harness = new();

    private static readonly ReleaseNotesRequest Request = new("0.26.1", "0.26.2",
        ReleaseChangeSet.From(
        [
            new ReleaseChange(570, "Tell members why a command failed (#568)", null, "efibs", false, [], []),
            new ReleaseChange(563, "Bump Quartz", null, "dependabot[bot]", true, [], [])
        ]),
        BotFeatureOverview.Empty);

    [Fact]
    public async Task Writes_the_notes_from_a_reply_in_the_form_asked_for()
    {
        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Written);
        outcome.Model.Should().Be(ReleaseNotesHarness.Model);
        outcome.Text.Should().StartWith("This update brings random draws for game nights!")
            .And.Contain("### ✨ New\n- /random country draws a country.")
            .And.Contain("### 🐛 Fixed\n- Commands now tell you why they failed.")
            .And.NotContain("Improved");
        await _harness.Budget.Received(1).TryReserveRequestsAsync(Arg.Any<DateOnly>(), 1, Arg.Any<int>(), Arg.Any<CancellationToken>());
        await _harness.Budget.Received(1).RecordTokenUsageAsync(Arg.Any<DateOnly>(), 1000, 200, Arg.Any<CancellationToken>());
        _harness.Catalog.Received(1).ReportChainOutcome(Arg.Any<IReadOnlyList<string>>(), ReleaseNotesHarness.Model);
    }

    [Fact]
    public async Task Asks_for_a_model_that_takes_the_whole_prompt_and_reply()
    {
        _harness.Settings.Ai.MaxReplyTokens = 8000;

        await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        await _harness.Catalog.Received(1).ReadChainAsync(
            Arg.Is<ChatModelRequirements>(needs => !needs.NeedsImageInput && needs.MinContextLength > 8000),
            Arg.Any<CancellationToken>());
        await _harness.Chat.Received(1).CompleteAsync(
            Arg.Is<AiChatRequest>(request => request.MaxTokens == 8000 && request.Reasoning == AiReasoning.Low && request.Tools == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Makes_no_request_with_the_ai_off()
    {
        _harness.Ai.Active = false;

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Should().Be(new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the AI is turned off"));
        await _harness.Budget.DidNotReceiveWithAnyArgs().TryReserveRequestsAsync(default, default, default, default);
    }

    [Fact]
    public async Task Makes_no_request_once_the_allowance_is_spent()
    {
        _harness.Budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Unavailable);
        await _harness.Chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task Gives_the_request_back_when_no_model_is_free()
    {
        _harness.Catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([]));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Unavailable);
        await _harness.Budget.Received(1).ReleaseRequestsAsync(Arg.Any<DateOnly>(), 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fails_when_the_request_fails_and_blames_the_chain()
    {
        _harness.ChatFails();

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Should().BeEquivalentTo(new ReleaseNotesWriteOutcome(
            ReleaseNotesWriteKind.Failed, Reason: "the AI request failed", FailedModels: [ReleaseNotesHarness.Model]));
        _harness.Catalog.Received().ReportChainOutcome(Arg.Any<IReadOnlyList<string>>(), null);
    }

    [Theory]
    [InlineData("I'm sorry, I can't write release notes.")]
    [InlineData("INTRO: Nothing.\nNEW:\n- none")]
    public async Task Fails_for_a_reply_not_in_the_form_asked_for(string reply)
    {
        _harness.Replies(reply);

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
        outcome.Reason.Should().Be("the AI model's reply was not in the form asked for");
    }

    [Fact]
    public async Task Fails_for_a_model_that_must_not_answer()
    {
        _harness.Catalog.IsUnfitToAnswer(ReleaseNotesHarness.Model).Returns(true);

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
    }

    [Fact]
    public async Task A_model_that_times_out_is_followed_by_another()
    {
        Rank("slow/model", "good/model");
        _harness.Answers(model => model == "slow/model" ? ReleaseNotesHarness.TimedOut() : ReleaseNotesHarness.Reply(model));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Written);
        outcome.Model.Should().Be("good/model");
        outcome.FailedModels.Should().Equal("slow/model");
        _harness.Asked.Should().Equal("slow/model", "good/model");
        await _harness.Budget.Received(2).TryReserveRequestsAsync(Arg.Any<DateOnly>(), 1, Arg.Any<int>(), Arg.Any<CancellationToken>());
        _harness.Catalog.Received(1).ReportFailure("slow/model");
    }

    [Fact]
    public async Task Only_the_model_that_timed_out_is_passed_over_not_the_rest_of_its_chain()
    {
        Rank("slow/model", "second/model", "third/model");
        _harness.ChainLength = 3;
        _harness.Answers(model => model == "slow/model" ? ReleaseNotesHarness.TimedOut() : ReleaseNotesHarness.Reply(model));

        await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        _harness.Asked.Should().Equal("slow/model", "second/model");
    }

    [Fact]
    public async Task A_reply_that_is_no_notes_is_followed_by_another_model()
    {
        Rank("chatty/model", "good/model");
        _harness.Answers(model => ReleaseNotesHarness.Reply(model, model == "chatty/model" ? "Sorry, no." : ReleaseNotesHarness.GoodReply));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Model.Should().Be("good/model");
        outcome.FailedModels.Should().Equal("chatty/model");
    }

    [Fact]
    public async Task Stops_at_the_most_requests_an_attempt_may_make()
    {
        Rank("a/model", "b/model", "c/model", "d/model");
        _harness.Answers(_ => ReleaseNotesHarness.TimedOut());

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        _harness.Asked.Should().Equal("a/model", "b/model", "c/model");
        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
        outcome.Reason.Should().Be("the AI model took too long (the last of 3 requests)");
        outcome.FailedModels.Should().Equal("a/model", "b/model", "c/model");
    }

    [Theory]
    [InlineData(ChatErrorCodes.Unreachable)]
    [InlineData(ChatErrorCodes.RateLimited)]
    [InlineData(ChatErrorCodes.Rejected)]
    public async Task A_failure_that_is_not_the_models_asks_no_other_and_blames_none(string code)
    {
        Rank("a/model", "b/model");
        _harness.Answers(_ => Error.Unexpected(code, "no"));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        _harness.Asked.Should().Equal("a/model");
        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
        outcome.FailedModels.Should().BeEmpty();
    }

    [Fact]
    public async Task The_failure_stands_when_the_allowance_ends_before_the_next_request()
    {
        Rank("a/model", "b/model");
        _harness.Answers(_ => ReleaseNotesHarness.TimedOut());
        _harness.Budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true), Task.FromResult(false));

        var outcome = await _harness.Writer().WriteAsync(Request, [], CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
        outcome.Reason.Should().Be("the AI model took too long");
        _harness.Asked.Should().Equal("a/model");
    }

    [Fact]
    public async Task Models_that_failed_before_are_passed_over()
    {
        Rank("slow/model", "good/model");
        _harness.Answers(model => ReleaseNotesHarness.Reply(model));

        var outcome = await _harness.Writer().WriteAsync(Request, ["slow/model"], CancellationToken.None);

        _harness.Asked.Should().Equal("good/model");
        outcome.FailedModels.Should().Equal("slow/model");
    }

    [Fact]
    public async Task Models_that_failed_before_get_another_chance_ahead_of_the_random_router()
    {
        Rank("slow/model", "bad/model", _harness.Ai.OpenRouter.FallbackModelId);
        _harness.Answers(model => model == "bad/model" ? ReleaseNotesHarness.TimedOut() : ReleaseNotesHarness.Reply(model));

        var outcome = await _harness.Writer().WriteAsync(Request, ["slow/model"], CancellationToken.None);

        _harness.Asked.Should().Equal("bad/model", "slow/model");
        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Written);
        outcome.FailedModels.Should().Equal("bad/model");
    }

    [Fact]
    public async Task The_request_carries_its_own_time_limit_and_the_shortened_changes()
    {
        _harness.Settings.Ai.TimeoutSeconds = 240;
        _harness.Settings.Ai.MaxChangeCharacters = 5_000;
        var body = string.Join(' ', Enumerable.Repeat("words", 2_000));
        var many = Request with
        {
            Changes = ReleaseChangeSet.From([.. Enumerable.Range(1, 10).Select(i => new ReleaseChange(i, $"Change {i}", body, "efibs", false, [], []))])
        };

        await _harness.Writer().WriteAsync(many, [], CancellationToken.None);

        await _harness.Chat.Received(1).CompleteAsync(
            Arg.Is<AiChatRequest>(request => request.Timeout == TimeSpan.FromSeconds(240) && request.Messages[1].ToPlainText().Length < 6_000),
            Arg.Any<CancellationToken>());
    }

    private void Rank(params string[] models)
    {
        _harness.Models.Clear();
        _harness.Models.AddRange(models);
    }
}
