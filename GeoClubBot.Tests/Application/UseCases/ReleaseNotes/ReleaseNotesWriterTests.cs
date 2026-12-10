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
/// The AI writes a release's notes with one request from the day's allowance (#573): given back when no model
/// is free, never thrown for, and only a reply in the form asked for becomes notes.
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
        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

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

        await _harness.Writer().WriteAsync(Request, CancellationToken.None);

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

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Should().Be(new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Unavailable, Reason: "the AI is turned off"));
        await _harness.Budget.DidNotReceiveWithAnyArgs().TryReserveRequestsAsync(default, default, default, default);
    }

    [Fact]
    public async Task Makes_no_request_once_the_allowance_is_spent()
    {
        _harness.Budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Unavailable);
        await _harness.Chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
    }

    [Fact]
    public async Task Gives_the_request_back_when_no_model_is_free()
    {
        _harness.Catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([]));

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Unavailable);
        await _harness.Budget.Received(1).ReleaseRequestsAsync(Arg.Any<DateOnly>(), 1, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fails_when_the_request_fails_and_blames_the_chain()
    {
        _harness.ChatFails();

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Should().Be(new ReleaseNotesWriteOutcome(ReleaseNotesWriteKind.Failed, Reason: "the AI request failed"));
        _harness.Catalog.Received().ReportChainOutcome(Arg.Any<IReadOnlyList<string>>(), null);
    }

    [Theory]
    [InlineData("I'm sorry, I can't write release notes.")]
    [InlineData("INTRO: Nothing.\nNEW:\n- none")]
    public async Task Fails_for_a_reply_not_in_the_form_asked_for(string reply)
    {
        _harness.Replies(reply);

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
        outcome.Reason.Should().Be("the AI model's reply was not in the form asked for");
    }

    [Fact]
    public async Task Fails_for_a_model_that_must_not_answer()
    {
        _harness.Catalog.IsUnfitToAnswer(ReleaseNotesHarness.Model).Returns(true);

        var outcome = await _harness.Writer().WriteAsync(Request, CancellationToken.None);

        outcome.Kind.Should().Be(ReleaseNotesWriteKind.Failed);
    }
}
