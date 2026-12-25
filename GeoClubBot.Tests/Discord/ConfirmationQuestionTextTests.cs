using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions.AccountLinking;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.InputAdapters.Interactions.CountryChallenges;
using GeoClubBot.Discord.InputAdapters.Interactions.DailyMissionReminder;
using GeoClubBot.Discord.InputAdapters.Interactions.ReleaseNotes;
using UseCases.UseCases.CountryChallenges;
using UseCases.UseCases.GeoGuessrAccountLinking;
using UseCases.UseCases.ReleaseNotes;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>Every question before a destructive action (#657) names what goes and says it can't be undone.</summary>
public sealed class ConfirmationQuestionTextTests
{
    private const string Id = "62c353a29d0d57e7b9a3383f";
    private const string Profile = $"(<https://www.geoguessr.com/user/{Id}>)";

    [Theory]
    [InlineData(1, "Revoke the only active strike?")]
    [InlineData(12, "Revoke all 12 active strikes?")]
    [InlineData(int.MaxValue, "Revoke all 2147483647 active strikes?")]
    public void Revoking_all_strikes_says_how_many_within_discords_limit(int count, string title)
    {
        StrikeAndExcuseMessages.RevokeAllTitle(count).Should().Be(title);
        title.Length.Should().BeLessThanOrEqualTo(45);
    }

    [Fact]
    public void Ending_a_link_or_a_request_names_the_member_and_the_account()
    {
        AccountLinkingAdminReplies.CancelQuestion("Ann", Id, "AnnGeo")
            .Should().StartWith($"End the request of **Ann** to link the GeoGuessr account [AnnGeo]{Profile}? This can't be undone");
        AccountLinkingAdminReplies.CancelQuestion("Ann", Id, null).Should().Contain($"[{Id}]{Profile}");
        AccountLinkingAdminReplies.UnlinkQuestion("Ann", Id, "AnnGeo")
            .Should().StartWith($"Unlink **Ann** from the GeoGuessr account [AnnGeo]{Profile}?").And.Contain("can't be undone");
        AccountLinkingMemberReplies.CancelQuestion(Id)
            .Should().StartWith($"End your request to link the GeoGuessr account [{Id}]{Profile}? This can't be undone");
    }

    [Fact]
    public void Unlinking_departed_members_names_them_within_one_message()
    {
        var departed = Enumerable.Range(0, 30)
            .Select(i => new DepartedMember(ulong.MaxValue - (ulong)i, Id, new string('n', 30), Id))
            .ToList();

        var question = DepartedMembersSweepFormatter.Question(Preview(departed));
        question.Should().StartWith("Unlink 30 members who left the server").And.Contain("can't be undone")
            .And.EndWith("- and 20 more; use `dry-run: True` to see them all");
        question.Length.Should().BeLessThanOrEqualTo(2000);

        DepartedMembersSweepFormatter.Question(Preview(departed[..1]))
            .Should().StartWith("Unlink 1 member").And.NotContain("more;");
    }

    [Fact]
    public void Removing_reminders_names_their_times()
    {
        var morning = DailyMissionReminder.Create(1, new TimeOnly(9, 0), "Europe/Berlin", "Play!");
        var evening = DailyMissionReminder.Create(1, new TimeOnly(21, 30), null, null);

        ReminderRemovalReplies.RemoveQuestion(morning)
            .Should().Be("Remove your daily reminder at **09:00** (Europe/Berlin), with its message? This can't be undone.");
        ReminderRemovalReplies.ClearQuestion([evening])
            .Should().Be("Remove your daily reminder at **21:30** (UTC)? This can't be undone.");
        ReminderRemovalReplies.ClearQuestion([morning, evening])
            .Should().Be("Remove all 2 of your daily reminders (**09:00** (Europe/Berlin), **21:30** (UTC))? This can't be undone.");
    }

    [Fact]
    public void Release_notes_are_named_by_their_versions()
    {
        var draft = new ReleaseNotesDraftInfo("0.26.0", "0.27.0", WrittenByAdmin: true);

        ReleaseNotesFormatter.DiscardQuestion(draft)
            .Should().StartWith("Discard the release notes for **0.26.0 → 0.27.0**?").And.Contain("can't be undone");
        ReleaseNotesFormatter.RegenerateQuestion(draft)
            .Should().Contain("**0.26.0 → 0.27.0**").And.Contain("text an admin edited").And.Contain("can't be undone");
    }

    [Fact]
    public void Country_challenge_questions_say_what_is_closed_or_replaced_within_one_message()
    {
        CountryChallengesFormatter.ResultsNowQuestion(["Mongolia Monday: Mongolia (2026-12-21)"]).Should().Be(
            "Close 1 challenge and post the results now? This can't be undone: whoever plays later gets no points.\n" +
            "- Mongolia Monday: Mongolia (2026-12-21)");

        var many = CountryChallengesFormatter.ResultsNowQuestion([.. Enumerable.Repeat(new string('x', 215), 9)]);
        many.Should().EndWith("- and 2 more");
        many.Length.Should().BeLessThanOrEqualTo(2000);

        CountryChallengesFormatter.ReplaceImportQuestion(new ImportedCountryChallengeStandings("Season 3", 2, 19)).Should().Be(
            "Replace the standings imported into **Season 3** before (2 players with 19 points)? This can't be undone.");
    }

    private static DepartedMembersSweepReport Preview(IReadOnlyList<DepartedMember> departed) =>
        new(DryRun: false, 100, departed, [], [], StoppedByLimit: false, Limit: 50);
}
