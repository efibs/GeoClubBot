using Entities;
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
/// On the first start of a new stable version, and every half hour after, the bot works towards a draft of its
/// release notes for the admins (#573): from the last notes published or discarded, else the previous release.
/// </summary>
public sealed class PrepareReleaseNotesHandlerTests
{
    private readonly ReleaseNotesHarness _harness = new();

    [Fact]
    public async Task The_first_start_ever_drafts_the_notes_since_the_previous_release()
    {
        await RunAsync();

        var notes = _harness.Repository.All.Should().ContainSingle().Subject;
        notes.FromVersion.Should().Be("0.26.1");
        notes.ToVersion.Should().Be("0.26.2");
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.Ai);
        notes.Model.Should().Be(ReleaseNotesHarness.Model);
        notes.RequestedByAdmin.Should().BeFalse();
        notes.DraftChannelId.Should().Be(ReleaseNotesHarness.DraftChannel);
        notes.DraftMessageId.Should().NotBeNull();
        await _harness.History.Received(1).ReadChangesAsync("0.26.1", "0.26.2", Arg.Any<CancellationToken>());
        await _harness.Messages.Received(1).PostDraftAsync(notes, Arg.Any<CancellationToken>());
        await _harness.Messages.DidNotReceiveWithAnyArgs().PublishAsync(default!, default);
    }

    [Fact]
    public async Task Later_notes_start_where_the_last_published_ones_ended()
    {
        _harness.Stored("0.25.0", "0.26.0", ReleaseAnnouncementStatus.Published);

        await RunAsync();

        _harness.Repository.All.Should().Contain(notes => notes.FromVersion == "0.26.0" && notes.ToVersion == "0.26.2");
        await _harness.History.DidNotReceiveWithAnyArgs().ReadTagsAsync(default);
    }

    [Fact]
    public async Task Discarded_notes_count_as_announced()
    {
        _harness.Stored("0.26.0", "0.26.1", ReleaseAnnouncementStatus.Discarded);

        await RunAsync();

        _harness.Repository.All.Should().Contain(notes => notes.FromVersion == "0.26.1" && notes.ToVersion == "0.26.2");
    }

    [Theory]
    [InlineData(ReleaseAnnouncementStatus.Published, "0.26.2")]
    [InlineData(ReleaseAnnouncementStatus.Discarded, "0.26.2")]
    [InlineData(ReleaseAnnouncementStatus.Published, "0.27.0")]
    public async Task Does_nothing_once_the_running_version_was_announced(ReleaseAnnouncementStatus status, string announced)
    {
        _harness.Stored("0.26.1", announced, status);

        await RunAsync();

        _harness.Repository.All.Should().ContainSingle();
        await _harness.History.DidNotReceiveWithAnyArgs().ReadChangesAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("dev-1a2b3c4")]
    [InlineData("0.27.0-rc.1")]
    public async Task Announces_nothing_for_a_build_that_is_no_stable_release(string? version)
    {
        _harness.BuildInfo.Version.Returns(version);

        await RunAsync();

        _harness.Repository.All.Should().BeEmpty();
        await _harness.History.DidNotReceiveWithAnyArgs().ReadTagsAsync(default);
    }

    [Fact]
    public async Task Does_nothing_when_switched_off()
    {
        _harness.Settings.Enabled = false;

        await RunAsync();

        _harness.Repository.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Leaves_a_draft_alone_while_it_waits_for_an_admin()
    {
        await RunAsync();
        _harness.Clock.Advance(TimeSpan.FromMinutes(30));

        await RunAsync();

        _harness.Repository.All.Should().ContainSingle();
        await _harness.Chat.ReceivedWithAnyArgs(1).CompleteAsync(default!, default);
        await _harness.Messages.ReceivedWithAnyArgs(1).PostDraftAsync(default!, default);
        await _harness.Messages.DidNotReceiveWithAnyArgs().UpdateDraftAsync(default!, default);
    }

    [Fact]
    public async Task A_newer_version_replaces_the_open_draft_and_covers_its_changes_too()
    {
        var older = _harness.Stored("0.26.0", "0.26.1", ReleaseAnnouncementStatus.Drafted);

        await RunAsync();

        older.Status.Should().Be(ReleaseAnnouncementStatus.Replaced);
        older.ReplacedByVersion.Should().Be("0.26.2");
        await _harness.Messages.Received(1).UpdateDraftAsync(older, Arg.Any<CancellationToken>());
        var newer = _harness.Repository.All.Should().ContainSingle(notes => notes.ToVersion == "0.26.2").Subject;
        newer.FromVersion.Should().Be("0.26.0");
        newer.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
    }

    [Fact]
    public async Task A_failed_ai_attempt_is_retried_after_a_doubling_pause()
    {
        _harness.ChatFails();
        var start = _harness.Clock.GetUtcNow();

        await RunAsync();
        var notes = _harness.Repository.All.Single();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Waiting);
        notes.FailedAiAttempts.Should().Be(1);
        notes.NextAiAttemptAt.Should().Be(start.AddMinutes(30));
        notes.LastError.Should().Be("the AI request failed");

        _harness.Clock.Advance(TimeSpan.FromMinutes(29));
        await RunAsync();
        await _harness.Chat.ReceivedWithAnyArgs(1).CompleteAsync(default!, default);

        _harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await RunAsync();
        await _harness.Chat.ReceivedWithAnyArgs(2).CompleteAsync(default!, default);
        notes.FailedAiAttempts.Should().Be(2);
        notes.NextAiAttemptAt.Should().Be(start.AddMinutes(30 + 60));
        await _harness.Messages.DidNotReceiveWithAnyArgs().PostDraftAsync(default!, default);
    }

    [Fact]
    public async Task Lists_the_changes_titles_once_the_ai_failed_for_a_day()
    {
        _harness.ChatFails();
        await RunAsync();

        _harness.Clock.Advance(TimeSpan.FromHours(_harness.Settings.PlainDraftAfterHours));
        await RunAsync();

        var notes = _harness.Repository.All.Single();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.TitleList);
        notes.Text.Should().Contain("- Tell members why a command failed\n").And.Contain("Updated a dependency.");
        notes.LastError.Should().Be("the AI request failed");
        await _harness.Messages.Received(1).PostDraftAsync(notes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lists_the_titles_at_once_with_the_ai_turned_off()
    {
        _harness.Ai.Active = false;

        await RunAsync();

        var notes = _harness.Repository.All.Single();
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.TitleList);
        notes.LastError.Should().Be("the AI is turned off");
        await _harness.Chat.DidNotReceiveWithAnyArgs().CompleteAsync(default!, default);
        await _harness.Messages.ReceivedWithAnyArgs(1).PostDraftAsync(default!, default);
    }

    [Fact]
    public async Task Needs_no_ai_when_only_dependencies_changed()
    {
        _harness.History.ReadChangesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<IReadOnlyList<ReleaseChange>>.Success(
                [new ReleaseChange(563, "Bump Quartz from 4.8.1 to 4.9.2", null, "dependabot[bot]", true, [], [])])));

        await RunAsync();

        var notes = _harness.Repository.All.Single();
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.TitleList);
        notes.Text.Should().Contain("Updated a dependency.");
        await _harness.Budget.DidNotReceiveWithAnyArgs().TryReserveRequestsAsync(default, default, default, default);
    }

    [Fact]
    public async Task Tries_again_when_github_cannot_be_read()
    {
        _harness.History.ReadChangesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult(Result<IReadOnlyList<ReleaseChange>>.Failure(
                    Error.Unexpected(ReleaseHistoryErrorCodes.RateLimited, "GitHub's hourly limit is spent"))),
                Task.FromResult(Result<IReadOnlyList<ReleaseChange>>.Success(
                    [new ReleaseChange(570, "Tell members why a command failed (#568)", null, "efibs", false, [], [])])));

        await RunAsync();
        var notes = _harness.Repository.All.Single();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Waiting);
        notes.LastError.Should().Be("GitHub could not be read: GitHub's hourly limit is spent");
        notes.FailedAiAttempts.Should().Be(0);

        _harness.Clock.Advance(TimeSpan.FromMinutes(30));
        await RunAsync();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.Ai);
    }

    [Fact]
    public async Task Posts_a_draft_that_could_not_be_posted_on_the_next_run_without_asking_the_ai_again()
    {
        _harness.Messages.PostDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ulong?>(null), Task.FromResult<ulong?>(4242));

        await RunAsync();
        var notes = _harness.Repository.All.Single();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
        notes.DraftMessageId.Should().BeNull();
        notes.LastError.Should().Be("the draft could not be posted in the draft channel");

        await RunAsync();
        notes.DraftMessageId.Should().Be(4242);
        await _harness.Chat.ReceivedWithAnyArgs(1).CompleteAsync(default!, default);
    }

    [Fact]
    public async Task Starts_nothing_when_no_earlier_release_is_tagged()
    {
        _harness.History.ReadTagsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<IReadOnlyList<string>>.Success(["0.26.2", "0.27.0"])));

        await RunAsync();

        _harness.Repository.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Gives_the_ai_the_features_and_commands_of_the_bot()
    {
        await RunAsync();

        await _harness.Chat.Received(1).CompleteAsync(
            Arg.Is<AiChatRequest>(request => request.Messages[1].ToPlainText().Contains("/random country", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    private Task RunAsync() => _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);

    [Fact]
    public async Task The_next_attempt_asks_models_that_have_not_failed_for_these_notes()
    {
        _harness.Models.Clear();
        _harness.Models.AddRange(["a/model", "b/model"]);
        _harness.Settings.Ai.MaxRequestsPerAttempt = 1;
        _harness.Answers(model => model == "a/model" ? ReleaseNotesHarness.TimedOut() : ReleaseNotesHarness.Reply(model));

        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);
        var notes = _harness.Repository.All.Should().ContainSingle().Which;
        notes.FailedModels.Should().Equal("a/model");

        _harness.Clock.Advance(TimeSpan.FromMinutes(30));
        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);

        _harness.Asked.Should().Equal("a/model", "b/model");
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.Ai);
        notes.Model.Should().Be("b/model");
    }
}
