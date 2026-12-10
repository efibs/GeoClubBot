using System.Text;
using Configuration;
using Discord;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.ReleaseNotes;
using Xunit;
using static VerifyXunit.Verifier;

namespace GeoClubBot.Tests.Discord;

/// <summary>The members' release notes and the admins' draft of them (#573).</summary>
public sealed class ReleaseNotesFormatterTests
{
    private const string Text = """
        This update brings random draws for game nights!

        ### ✨ New
        - /random country draws a country, and `/random teams` splits members into teams.
        - Try /random for more.

        ### 🐛 Fixed
        - /help no longer forgets the quiz; see https://github.com/efibs/geo-club-bot or </help:1>.
        """;

    private static readonly DateTimeOffset Now = new(2026, 12, 10, 18, 0, 0, TimeSpan.Zero);

    private static readonly ReleaseNotesConfiguration Settings = new()
    {
        Enabled = true,
        Schedule = "0 0/30 * ? * * *",
        ChannelId = 1002,
        DraftChannelId = 1001
    };

    private static readonly string[] Paths = ["random country", "random teams", "help", "activity excuse add"];

    private static readonly Dictionary<string, ulong> Ids = new() { ["random"] = 500, ["help"] = 1 };

    [Fact]
    public Task The_draft_shows_the_notes_as_members_would_see_them_above_the_buttons()
    {
        var notes = Notes();

        return Verify(Render(ReleaseNotesFormatter.Draft(notes, Settings, Paths, Ids)));
    }

    [Fact]
    public Task A_draft_listing_titles_says_why_and_that_it_was_asked_for()
    {
        var notes = ReleaseAnnouncement.Create("0.26.0", "0.26.2", requestedByAdmin: true, Now);
        notes.RecordError("the AI request failed");
        notes.Draft("Here's what changed in this update.\n\n### 🛠️ Changes\n- Fix reminders", ReleaseNotesAuthor.TitleList, null, Now);

        return Verify(Render(ReleaseNotesFormatter.Draft(notes, Settings, Paths, Ids)));
    }

    [Fact]
    public Task A_published_draft_keeps_its_notes_without_buttons()
    {
        var notes = Notes();
        notes.Edit("Hand-written.", 42);
        notes.Publish(1002, 9000, 42, Now);

        return Verify(Render(ReleaseNotesFormatter.Draft(notes, Settings, Paths, Ids)));
    }

    [Theory]
    [InlineData(ReleaseAnnouncementStatus.Discarded, "🗑️ Release notes **0.26.1 → 0.26.2** discarded by <@42> <t:1796925600:R>. The next notes start after this version.")]
    [InlineData(ReleaseAnnouncementStatus.Replaced, "↪️ Release notes **0.26.1 → 0.26.2** replaced by the notes for **0.27.0**, which cover these changes too.")]
    public void Says_what_became_of_closed_notes(ReleaseAnnouncementStatus status, string expected)
    {
        var notes = Notes();
        if (status == ReleaseAnnouncementStatus.Discarded)
        {
            notes.Discard(42, Now);
        }
        else
        {
            notes.ReplaceBy("0.27.0", Now);
        }

        var draft = ReleaseNotesFormatter.Draft(notes, Settings, Paths, Ids);

        draft.Content.Should().Be(expected);
        draft.Components.Components.Should().BeEmpty();
    }

    [Fact]
    public Task The_members_see_the_notes_titled_by_version_with_clickable_commands()
    {
        var settings = new ReleaseNotesConfiguration { Schedule = Settings.Schedule, Title = "Version {version} is out" };

        var embed = ReleaseNotesFormatter.Published(Notes(), settings, Paths, Ids);

        return Verify(Render(embed));
    }

    [Theory]
    [InlineData("Use /random country now.", "Use </random country:500> now.")]
    [InlineData("Use `/random teams`.", "Use </random teams:500>.")]
    [InlineData("Use /random country Germany.", "Use </random country:500> Germany.")]
    [InlineData("Use `/random country Germany`.", "Use `/random country Germany`.")]
    [InlineData("Use `/random country dice`.", "Use `/random country dice`.")]
    [InlineData("Use `/random`.", "Use `/random`.")]
    [InlineData("Try /random.", "Try `/random`.")]
    [InlineData("Try /random dice.", "Try `/random` dice.")]
    [InlineData("Run /activity excuse add.", "Run `/activity excuse add`.")]
    [InlineData("See github.com/efibs/geo-club-bot and /unknown.", "See github.com/efibs/geo-club-bot and /unknown.")]
    [InlineData("Already </help:1>.", "Already </help:1>.")]
    [InlineData("and/or /help", "and/or </help:1>")]
    public void Links_only_real_commands(string text, string expected)
    {
        ReleaseNotesFormatter.LinkCommands(text, Paths, Ids).Should().Be(expected);
    }

    [Fact]
    public void Links_to_the_changes_between_the_two_tags()
    {
        ReleaseNotesFormatter.CompareUrl("efibs/GeoClubBot", "0.26.1", "0.26.2")
            .Should().Be("https://github.com/efibs/GeoClubBot/compare/0.26.1...0.26.2");
    }

    [Fact]
    public void Keeps_the_description_within_discords_limit_once_mentions_lengthen_it()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        notes.Draft(string.Concat(Enumerable.Repeat("/help ", 666)), ReleaseNotesAuthor.Ai, "m", Now);

        var embed = ReleaseNotesFormatter.Published(notes, Settings, Paths, Ids);

        embed.Description.Length.Should().BeLessThanOrEqualTo(4096);
        embed.Description.Should().EndWith("[Technical details on GitHub](https://github.com/efibs/GeoClubBot/compare/0.26.1...0.26.2)");
    }

    private static ReleaseAnnouncement Notes()
    {
        var notes = ReleaseAnnouncement.Create("0.26.1", "0.26.2", requestedByAdmin: false, Now);
        notes.Draft(Text, ReleaseNotesAuthor.Ai, "notes/free", Now);
        typeof(ReleaseAnnouncement).GetProperty(nameof(ReleaseAnnouncement.Id))!.SetValue(notes, 7);
        return notes;
    }

    private static string Render(ReleaseNotesDraftMessage draft)
    {
        var text = new StringBuilder().AppendLine("Content:").AppendLine(draft.Content);
        if (draft.Embed is not null)
        {
            text.AppendLine().Append(Render(draft.Embed));
        }

        foreach (var button in draft.Components.Components.SelectMany(row => ((ActionRowComponent)row).Components).OfType<ButtonComponent>())
        {
            text.AppendLine().Append(System.Globalization.CultureInfo.InvariantCulture, $"[{button.Emote} {button.Label}] {button.Style} {button.CustomId}");
        }

        return text.ToString();
    }

    private static string Render(Embed embed) =>
        $"Embed ({embed.Color}): {embed.Title}\n{embed.Description}\n";
}
