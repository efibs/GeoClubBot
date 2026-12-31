using Entities;
using FluentAssertions;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.UseCases.ReleaseNotes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>
/// Admins draft notes on demand and decide on drafts with the buttons (#573): publish, edit, regenerate,
/// discard. Every press checks the approver again, and decided notes stay decided.
/// </summary>
public sealed class ReleaseNotesDecisionTests
{
    private const ulong Member = 7;

    private readonly ReleaseNotesHarness _harness = new();

    [Fact]
    public async Task Draft_now_covers_everything_since_the_last_notes_and_takes_over_open_ones()
    {
        _harness.Stored("0.25.0", "0.26.0", ReleaseAnnouncementStatus.Published);
        var open = _harness.Stored("0.26.0", "0.26.1", ReleaseAnnouncementStatus.Waiting);

        var result = await _harness.Draft().Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo(new
        {
            FromVersion = "0.26.0",
            ToVersion = "0.26.2",
            Shown = true,
            WrittenBy = ReleaseNotesAuthor.Ai,
            DraftChannelId = (ulong?)ReleaseNotesHarness.DraftChannel,
            Problem = (string?)null
        });
        open.Status.Should().Be(ReleaseAnnouncementStatus.Replaced);
        _harness.Repository.All.Should().Contain(notes => notes.ToVersion == "0.26.2" && notes.RequestedByAdmin);
    }

    [Fact]
    public async Task Draft_now_redoes_a_range_already_announced()
    {
        _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Discarded);

        var result = await _harness.Draft()
            .Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin, "0.26.0", "0.26.2"), CancellationToken.None);

        result.Value.FromVersion.Should().Be("0.26.0");
        await _harness.History.Received(1).ReadChangesAsync("0.26.0", "0.26.2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Draft_now_for_an_older_version_starts_after_the_notes_before_it()
    {
        _harness.Stored("0.25.0", "0.26.0", ReleaseAnnouncementStatus.Published);
        _harness.Stored("0.26.0", "0.26.2", ReleaseAnnouncementStatus.Published);

        var result = await _harness.Draft()
            .Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin, ToVersion: "0.26.1"), CancellationToken.None);

        result.Value.FromVersion.Should().Be("0.26.0");
        result.Value.ToVersion.Should().Be("0.26.1");
    }

    [Fact]
    public async Task Draft_now_lists_the_titles_at_once_when_the_ai_fails()
    {
        _harness.ChatFails();

        var result = await _harness.Draft().Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Value.Shown.Should().BeTrue();
        result.Value.WrittenBy.Should().Be(ReleaseNotesAuthor.TitleList);
        result.Value.Problem.Should().Be("the AI request failed");
    }

    [Theory]
    [InlineData(null, "dev-1a2b3c4", "release_notes.not_a_release")]
    [InlineData("0.27.0", "0.26.2", "release_notes.empty_range")]
    [InlineData("0.26.2", "0.26.2", "release_notes.empty_range")]
    [InlineData("latest", "0.26.2", "release_notes.not_a_release")]
    [InlineData(null, "0.27.0-rc.1", "release_notes.not_a_release")]
    public async Task Draft_now_refuses_what_is_no_range_of_releases(string? from, string to, string code)
    {
        var result = await _harness.Draft().Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin, from, to), CancellationToken.None);

        result.Error.Code.Should().Be(code);
        result.Error.Type.Should().Be(ErrorType.Validation);
        _harness.Repository.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Draft_now_asks_for_versions_when_the_build_knows_none()
    {
        _harness.BuildInfo.Version.Returns((string?)null);

        var result = await _harness.Draft().Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Error.Code.Should().Be("release_notes.no_version");
    }

    [Fact]
    public async Task Only_approvers_may_draft_or_decide()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        (await _harness.Draft().Handle(new DraftReleaseNotesCommand(Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.Discard().Handle(new DiscardReleaseNotesCommand(notes.Id, Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.Edit().Handle(new EditReleaseNotesCommand(notes.Id, Member, "Mine."), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.Regenerate().Handle(new RegenerateReleaseNotesCommand(notes.Id, Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.ReadText().Handle(new ReadReleaseNotesTextQuery(notes.Id, Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        (await _harness.ReadText().Handle(new ReadReleaseNotesDraftQuery(notes.Id, Member), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.NotAnApprover);
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
    }

    [Fact]
    public async Task The_configured_roles_are_asked_about_too()
    {
        _harness.Settings.AdminRoleIds = [11, 12];

        await _harness.Draft().Handle(new DraftReleaseNotesCommand(Member), CancellationToken.None);

        await _harness.Permissions.Received(1).IsAdministratorOrHasAnyRoleAsync(
            Member, Arg.Is<IReadOnlyCollection<ulong>>(roles => roles.SequenceEqual(new ulong[] { 11, 12 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nothing_is_allowed_while_switched_off()
    {
        _harness.Settings.Enabled = false;
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        (await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None)).Error
            .Should().Be(ReleaseNotesAccess.Disabled);
    }

    [Fact]
    public async Task Publish_posts_the_notes_for_members_and_marks_the_draft()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Value.Should().Be(new ReleaseNotesPublished(ReleaseNotesHarness.MembersChannel, 9000));
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Published);
        notes.PublishedChannelId.Should().Be(ReleaseNotesHarness.MembersChannel);
        notes.PublishedMessageId.Should().Be(9000);
        notes.DecidedByDiscordUserId.Should().Be(ReleaseNotesHarness.Admin);
        await _harness.Messages.Received(1).PublishAsync(notes, Arg.Any<CancellationToken>());
        await _harness.Messages.Received(1).UpdateDraftAsync(notes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Publish_keeps_the_draft_when_the_post_fails()
    {
        _harness.Messages.PublishAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<ulong?>(null));
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Error.Code.Should().Be("release_notes.publish_failed");
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
    }

    [Fact]
    public async Task Decided_notes_stay_decided()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);
        await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        var again = await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);
        var discard = await _harness.Discard().Handle(new DiscardReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        again.Error.Type.Should().Be(ErrorType.Conflict);
        discard.Error.Message.Should().Be("These release notes were already published.");
        await _harness.Messages.ReceivedWithAnyArgs(1).PublishAsync(default!, default);
    }

    [Fact]
    public async Task Replaced_notes_say_by_which()
    {
        var notes = _harness.Stored("0.26.0", "0.26.1", ReleaseAnnouncementStatus.Replaced);

        var result = await _harness.Publish().Handle(new PublishReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Error.Message.Should().Be("These release notes were replaced by those for 9.9.9.");
    }

    [Fact]
    public async Task Unknown_notes_are_not_found()
    {
        var result = await _harness.Discard().Handle(new DiscardReleaseNotesCommand(404, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Error.Type.Should().Be(ErrorType.NotFound);
    }

    [Fact]
    public async Task Discard_skips_the_versions_for_good()
    {
        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);
        var notes = _harness.Repository.All.Single();

        var result = await _harness.Discard().Handle(new DiscardReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);
        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);
        _harness.BuildInfo.Version.Returns("0.26.3");
        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        notes.Status.Should().Be(ReleaseAnnouncementStatus.Discarded);
        await _harness.Messages.Received(1).UpdateDraftAsync(notes, Arg.Any<CancellationToken>());
        _harness.Repository.All.Select(all => $"{all.FromVersion}→{all.ToVersion}").Should().Equal("0.26.1→0.26.2", "0.26.2→0.26.3");
    }

    [Fact]
    public async Task Edit_replaces_the_text_and_shows_it_on_the_draft()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Edit()
            .Handle(new EditReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin, "  Hand-written notes.  "), CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        notes.Text.Should().Be("Hand-written notes.");
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.Admin);
        notes.LastEditedByDiscordUserId.Should().Be(ReleaseNotesHarness.Admin);
        await _harness.Messages.Received(1).UpdateDraftAsync(notes, Arg.Any<CancellationToken>());
        (await _harness.ReadText().Handle(new ReadReleaseNotesTextQuery(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None))
            .Value.Should().Be("Hand-written notes.");
        (await _harness.ReadText().Handle(new ReadReleaseNotesDraftQuery(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None))
            .Value.Should().Be(new ReleaseNotesDraftInfo("0.26.1", "0.26.2", WrittenByAdmin: true));
    }

    [Theory]
    [InlineData("   ", "release_notes.empty")]
    [InlineData(null, "release_notes.empty")]
    public async Task Edit_refuses_empty_text(string? text, string code)
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Edit().Handle(new EditReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin, text!), CancellationToken.None);

        result.Error.Code.Should().Be(code);
        notes.Text.Should().Be("Old notes.");
    }

    [Fact]
    public async Task Edit_refuses_text_longer_than_an_embed_takes()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Edit().Handle(
            new EditReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin, new string('a', ReleaseNotesText.MaxLength + 1)),
            CancellationToken.None);

        result.Error.Code.Should().Be("release_notes.too_long");
    }

    [Fact]
    public async Task Regenerate_has_the_ai_write_the_draft_again()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Regenerate()
            .Handle(new RegenerateReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Value.Should().Be(new ReleaseNotesDraftResult(true, null));
        notes.Text.Should().StartWith("This update brings random draws for game nights!");
        await _harness.Messages.Received(1).UpdateDraftAsync(notes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Regenerate_keeps_the_text_when_the_ai_cannot_write_it()
    {
        _harness.ChatFails();
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        var result = await _harness.Regenerate()
            .Handle(new RegenerateReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        result.Value.Should().Be(new ReleaseNotesDraftResult(true, "the AI request failed"));
        notes.Text.Should().Be("Old notes.");
        notes.WrittenBy.Should().Be(ReleaseNotesAuthor.Ai);
        notes.FailedAiAttempts.Should().Be(0);
    }

    [Fact]
    public async Task A_draft_whose_message_cannot_be_edited_is_not_posted_twice()
    {
        _harness.Messages.UpdateDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(DraftMessageUpdate.Failed));
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        await _harness.Edit().Handle(new EditReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin, "New."), CancellationToken.None);

        notes.LastError.Should().Be("the draft message could not be updated");
        await _harness.Messages.DidNotReceiveWithAnyArgs().PostDraftAsync(default!, default);
    }

    [Fact]
    public async Task A_draft_deleted_by_hand_is_posted_again()
    {
        _harness.Messages.UpdateDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(DraftMessageUpdate.Missing));
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        await _harness.Edit().Handle(new EditReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin, "New."), CancellationToken.None);

        notes.DraftMessageId.Should().NotBe(777);
        await _harness.Messages.Received(1).PostDraftAsync(notes, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Regenerate_makes_one_ai_request()
    {
        var notes = _harness.Stored("0.26.1", "0.26.2", ReleaseAnnouncementStatus.Drafted);

        await _harness.Regenerate().Handle(new RegenerateReleaseNotesCommand(notes.Id, ReleaseNotesHarness.Admin), CancellationToken.None);

        await _harness.Chat.Received(1).CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Draft_now_passes_over_the_models_that_failed_for_the_automatic_draft()
    {
        // 2026-12-25: the start-up attempt timed out, and the draft asked for three minutes later asked the same model.
        _harness.Models.Clear();
        _harness.Models.AddRange(["slow/model", "good/model"]);
        _harness.Settings.Ai.MaxRequestsPerAttempt = 1;
        _harness.Answers(model => model == "slow/model" ? ReleaseNotesHarness.TimedOut() : ReleaseNotesHarness.Reply(model));
        await _harness.Prepare().Handle(new PrepareReleaseNotesCommand(), CancellationToken.None);

        var result = await _harness.Draft().Handle(new DraftReleaseNotesCommand(ReleaseNotesHarness.Admin), CancellationToken.None);

        _harness.Asked.Should().Equal("slow/model", "good/model");
        result.Value.WrittenBy.Should().Be(ReleaseNotesAuthor.Ai);
    }
}
