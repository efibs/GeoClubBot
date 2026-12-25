using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.Services;
using GeoClubBot.Tests.TestBuilders;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class StrikeAndExcuseMessagesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 18, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Decay = TimeSpan.FromDays(30);

    [Fact]
    public void StrikeAdded_NamesTheMember_TheDate_AndTheExpiry() =>
        StrikeAndExcuseMessages.StrikeAdded("Al_ice", Date(12, 25), Decay, Now)
            .Should().Be($"Strike added: **Al\\_ice** has a strike from {Day(12, 25)} (expires {Relative(Date(12, 25) + Decay)}).");

    [Fact]
    public void StrikeAdded_SaysSo_WhenTheStrikeHasAlreadyExpired() =>
        StrikeAndExcuseMessages.StrikeAdded("Alice", Date(11, 1), Decay, Now)
            .Should().EndWith($"(expired {Relative(Date(11, 1) + Decay)}).");

    [Fact]
    public void StrikeRevokedAndUnrevoked_NameTheStrike_WithoutItsId()
    {
        var strike = Strike("Alice", Date(12, 20));

        StrikeAndExcuseMessages.StrikeRevoked(strike)
            .Should().Be($"Strike revoked: the strike of **Alice** from {Day(12, 20)} no longer counts.");
        StrikeAndExcuseMessages.StrikeUnrevoked(strike, Decay, Now)
            .Should().Be($"Strike restored: the strike of **Alice** from {Day(12, 20)} is no longer revoked " +
                         $"(expires {Relative(Date(12, 20) + Decay)}).");
    }

    [Fact]
    public void MemberStrikes_SayWhichAreActiveRevokedAndExpired()
    {
        var section = StrikeAndExcuseMessages.MemberStrikes("Alice",
            [Strike("Alice", Date(12, 20)), Strike("Alice", Date(12, 10), revoked: true), Strike("Alice", Date(11, 1))],
            Decay, Now);

        section.Heading.Should().Be("Strikes of **Alice** (1 active):");
        section.Entries.Should().Equal(
            $"- {Day(11, 1)} (expired {Relative(Date(11, 1) + Decay)})",
            $"- {Day(12, 10)} (revoked)",
            $"- {Day(12, 20)} (active, expires {Relative(Date(12, 20) + Decay)})");
    }

    [Fact]
    public void AllStrikes_AreListedByMemberThenDate() =>
        StrikeAndExcuseMessages.AllStrikes(
                [Strike("bob", Date(12, 20)), Strike("Alice", Date(12, 21)), Strike("Alice", Date(12, 10), revoked: true)],
                Decay, Now)
            .Entries.Should().Equal(
                $"- **Alice**: {Day(12, 10)} (revoked)",
                $"- **Alice**: {Day(12, 21)} (active, expires {Relative(Date(12, 21) + Decay)})",
                $"- **bob**: {Day(12, 20)} (active, expires {Relative(Date(12, 20) + Decay)})");

    [Fact]
    public void RelevantStrikes_ListTheMostStrikesFirst() =>
        StrikeAndExcuseMessages.RelevantStrikes([new("Alice", 1), new("Bob", 2)])
            .Entries.Should().Equal("- **Bob**: 2 strikes", "- **Alice**: 1 strike");

    [Fact]
    public void ExcuseReplies_ShowTheDaysAsTyped_NotTheLastMomentOfTheExcuse()
    {
        // An excuse ends one tick before midnight UTC, which is already the next day in Europe.
        var excuse = Excuse("Alice", Date(12, 24), EndOf(12, 31));

        StrikeAndExcuseMessages.ExcuseAdded("Alice", excuse.From, excuse.To)
            .Should().Be($"Excuse added: **Alice** is excused from {Day(12, 24)} to {Day(12, 31)}.");
        StrikeAndExcuseMessages.ExcuseUpdated(excuse)
            .Should().Be($"Excuse changed: **Alice** is now excused from {Day(12, 24)} to {Day(12, 31)}.");
        StrikeAndExcuseMessages.ExcuseRemoved(excuse)
            .Should().Be($"Excuse removed: **Alice** is no longer excused from {Day(12, 24)} to {Day(12, 31)}.");
    }

    [Fact]
    public void AnExcuseOfOneDay_NamesTheDayOnce() =>
        StrikeAndExcuseMessages.ExcuseAdded("Alice", Date(12, 24), EndOf(12, 24))
            .Should().Be($"Excuse added: **Alice** is excused on {Day(12, 24)}.");

    [Fact]
    public void ExcuseLists_SayWhetherAnExcuseIsPastCurrentOrUpcoming()
    {
        List<ClubMemberExcuse> excuses =
        [
            Excuse("Alice", Date(12, 1), EndOf(12, 5)),
            Excuse("Alice", Date(12, 24), EndOf(12, 25)),
            Excuse("Alice", Date(12, 28), EndOf(12, 30))
        ];

        var member = StrikeAndExcuseMessages.MemberExcuses("Alice", excuses, Now);
        member.Heading.Should().Be("Excuses of **Alice**:");
        member.Entries.Should().Equal(
            $"- from {Day(12, 1)} to {Day(12, 5)} (past)",
            $"- from {Day(12, 24)} to {Day(12, 25)} (current)",
            $"- from {Day(12, 28)} to {Day(12, 30)} (upcoming)");

        StrikeAndExcuseMessages.AllExcuses(excuses, Now).Entries[0]
            .Should().Be($"- **Alice**: from {Day(12, 1)} to {Day(12, 5)} (past)");
    }

    [Fact]
    public void RelevantExcuses_AreGroupedByWhenTheyApply()
    {
        var sections = StrikeAndExcuseMessages.RelevantExcuses(
        [
            new("Alice", new TimeRange(Date(12, 24), EndOf(12, 27)), IsUpcoming: false),
            new("Bob", new TimeRange(Date(12, 28), EndOf(12, 30)), IsUpcoming: true),
            new("Carol", new TimeRange(Date(12, 20), EndOf(12, 22)), IsUpcoming: false, IsPrevious: true)
        ]);

        ListMessages.Split(sections).Should().ContainSingle().Which.Should().Be(
            $"""
             ## Current excuses
             - **Alice**: until {Day(12, 27)}

             ## Upcoming excuses
             - **Bob**: from {Day(12, 28)} to {Day(12, 30)}

             ## Past excuses that still count for the next weekly check
             - **Carol**: from {Day(12, 20)} to {Day(12, 22)}
             """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void LastCheck_ShowsTheExactMoment()
    {
        StrikeAndExcuseMessages.LastCheck(Now)
            .Should().Be($"The last weekly check ran <t:{Now.ToUnixTimeSeconds()}:F> ({Relative(Now)}).");
        StrikeAndExcuseMessages.LastCheck(null).Should().Be("There has not been a weekly check yet.");
    }

    [Fact]
    public void ANewStrikesDate_IsTheTypedDayInUtc_OrToday()
    {
        ActivityModule.ActivityStrikeModule.StrikeDateOf(new DateTime(2026, 12, 20), Now).Should().Be(Date(12, 20));
        ActivityModule.ActivityStrikeModule.StrikeDateOf(null, Now).Should().Be(Date(12, 25));
        // Already the 26th in Berlin, still the 25th for the bot.
        ActivityModule.ActivityStrikeModule
            .StrikeDateOf(null, new DateTimeOffset(2026, 12, 26, 0, 30, 0, TimeSpan.FromHours(1)))
            .Should().Be(Date(12, 25));
    }

    private static DateTimeOffset Date(int month, int day) => new(2026, month, day, 0, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset EndOf(int month, int day) => Date(month, day).AddDays(1).AddTicks(-1);

    /// <summary>The day at noon UTC, so that it is the same day in nearly every time zone.</summary>
    private static string Day(int month, int day) => $"<t:{Date(month, day).AddHours(12).ToUnixTimeSeconds()}:D>";

    private static string Relative(DateTimeOffset at) => $"<t:{at.ToUnixTimeSeconds()}:R>";

    private static ClubMemberStrike Strike(string nickname, DateTimeOffset at, bool revoked = false) =>
        OfMember(new StrikeBuilder().At(at).Revoked(revoked).Build(), nickname);

    [Fact]
    public void RemoveExcuseQuestion_NamesTheMember_AndTheDays() =>
        StrikeAndExcuseMessages.RemoveExcuseQuestion(Excuse("Al_ice", Date(12, 24), Date(12, 26)))
            .Should().Be($"Remove the excuse of **Al\\_ice**, from {Day(12, 24)} to {Day(12, 26)}? This can't be undone.");

    private static ClubMemberExcuse Excuse(string nickname, DateTimeOffset from, DateTimeOffset to) =>
        OfMember(ClubMemberExcuse.Create("user-1", from, to), nickname);

    // Only EF sets the navigation.
    private static T OfMember<T>(T entity, string nickname) where T : class
    {
        typeof(T).GetProperty("ClubMember")!.SetValue(entity, new ClubMemberBuilder().WithNickname(nickname).Build());
        return entity;
    }
}
