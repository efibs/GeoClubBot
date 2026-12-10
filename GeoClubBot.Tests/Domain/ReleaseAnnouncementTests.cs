using Entities;
using FluentAssertions;
using Xunit;

namespace GeoClubBot.Tests.Domain;

/// <summary>Release notes move from waiting to drafted to decided, and never back (#573).</summary>
public sealed class ReleaseAnnouncementTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ai_attempts_back_off_30_minutes_then_doubling()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);

        var pauses = Enumerable.Range(0, 5).Select(_ =>
        {
            notes.RecordFailedAiAttempt("failed", Now);
            return notes.NextAiAttemptAt!.Value - Now;
        }).ToList();

        pauses.Should().Equal(
            TimeSpan.FromMinutes(30), TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromHours(8));
        notes.MayAskAi(Now.AddHours(8).AddMinutes(-1)).Should().BeFalse();
        notes.MayAskAi(Now.AddHours(8)).Should().BeTrue();
        notes.LastError.Should().Be("failed");
    }

    [Fact]
    public void The_pause_stops_growing_at_8_hours()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);

        for (var attempt = 0; attempt < 100; attempt++)
        {
            notes.RecordFailedAiAttempt("failed", Now);
        }

        notes.NextAiAttemptAt.Should().Be(Now.AddHours(8));
        notes.FailedAiAttempts.Should().Be(100);
    }

    [Fact]
    public void An_ai_draft_clears_the_last_error_and_a_title_list_keeps_it()
    {
        var byAi = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        byAi.RecordError("the AI request failed");
        byAi.Draft("Text.", ReleaseNotesAuthor.Ai, "m", Now);

        var listed = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        listed.RecordError("the AI request failed");
        listed.Draft("Text.", ReleaseNotesAuthor.TitleList, null, Now);

        byAi.LastError.Should().BeNull();
        listed.LastError.Should().Be("the AI request failed");
        byAi.Status.Should().Be(ReleaseAnnouncementStatus.Drafted);
        byAi.DraftedAt.Should().Be(Now);
    }

    [Fact]
    public void Decided_notes_refuse_every_change()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        notes.Draft("Text.", ReleaseNotesAuthor.Ai, "m", Now);
        notes.Publish(1, 2, 3, Now);

        notes.IsSettled.Should().BeTrue();
        notes.IsOpen.Should().BeFalse();
        FluentActions.Invoking(() => notes.Edit("New.", 3)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => notes.Discard(3, Now)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => notes.ReplaceBy("0.27.0", Now)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => notes.Draft("New.", ReleaseNotesAuthor.Ai, "m", Now)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Waiting_notes_cannot_be_published_or_edited()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);

        FluentActions.Invoking(() => notes.Publish(1, 2, 3, Now)).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => notes.Edit("New.", 3)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Replaced_notes_are_neither_open_nor_settled()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        notes.ReplaceBy("0.27.0", Now);

        notes.IsOpen.Should().BeFalse();
        notes.IsSettled.Should().BeFalse();
        notes.ReplacedByVersion.Should().Be("0.27.0");
    }
}
