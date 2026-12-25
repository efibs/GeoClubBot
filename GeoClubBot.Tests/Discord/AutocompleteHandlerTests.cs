using System.Reflection;
using Discord.Interactions;
using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Autocomplete;
using UseCases.OutputPorts.Projections;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// Unit tests for the pure filter/map logic of the autocomplete handlers. These target the
/// <c>BuildSuggestions</c> helpers directly (exposed via <c>InternalsVisibleTo</c>) so no
/// Discord interaction context needs to be mocked.
/// </summary>
public sealed class AutocompleteHandlerTests
{
    // ---- User handlers (shared UserSuggestions.Build) ----

    private static UserNameProjection User(string nickname, string? userId = null) =>
        new(userId ?? $"id-{nickname}", nickname);

    [Fact]
    public void User_FiltersBySubstringCaseInsensitively()
    {
        IReadOnlyList<UserNameProjection> users = [User("Alice"), User("Bob"), User("Alibaba"), User("Carol")];

        var results = UserSuggestions.Build(users, "ali").ToList();

        results.Select(r => r.Name).Should().BeEquivalentTo("Alice", "Alibaba");
    }

    [Fact]
    public void User_ShowsTheNickname_ButPassesTheUserId()
    {
        IReadOnlyList<UserNameProjection> users = [User("Alice", "5f1a")];

        var result = UserSuggestions.Build(users, string.Empty).Single();

        result.Name.Should().Be("Alice");
        result.Value.Should().Be("5f1a");
    }

    [Fact]
    public void User_PlayersSharingANickname_AreToldApartByTheirId()
    {
        IReadOnlyList<UserNameProjection> users = [User("Alice", "a1"), User("alice", "a2"), User("Bob", "b1")];

        var results = UserSuggestions.Build(users, string.Empty).ToList();

        results.Select(r => (r.Name, r.Value)).Should().Equal(
            ("Alice (a1)", (object)"a1"), ("alice (a2)", "a2"), ("Bob", "b1"));
    }

    [Fact]
    public void User_EmptyInputReturnsAll()
    {
        IReadOnlyList<UserNameProjection> users = [User("Alice"), User("Bob"), User("Carol")];

        var results = UserSuggestions.Build(users, string.Empty).ToList();

        results.Should().HaveCount(3);
    }

    [Fact]
    public void User_CapsAtTwentyFive()
    {
        var users = Enumerable.Range(0, 30).Select(i => User($"Player{i:00}")).ToList();

        var results = UserSuggestions.Build(users, string.Empty).ToList();

        results.Should().HaveCount(25);
    }

    // ---- Club handler ----

    [Fact]
    public void Club_ShowsTheName_ButPassesTheId()
    {
        var club = Club.Create(Guid.NewGuid(), "Speedrunners", 10);

        var result = ClubAutocompleteHandler.BuildSuggestions([club], string.Empty).Single();

        result.Name.Should().Be("Speedrunners");
        result.Value.Should().Be(club.ClubId.ToString());
    }

    [Fact]
    public void Club_FiltersBySubstringCaseInsensitively()
    {
        var clubs = new List<Club>
        {
            Club.Create(Guid.NewGuid(), "Speedrunners", 10),
            Club.Create(Guid.NewGuid(), "Casuals", 5),
            Club.Create(Guid.NewGuid(), "Speed Demons", 8),
        };

        var results = ClubAutocompleteHandler.BuildSuggestions(clubs, "speed").ToList();

        results.Select(r => r.Name).Should().BeEquivalentTo("Speedrunners", "Speed Demons");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ClubOption_LeftOut_IsTheMainClub(string? value)
    {
        ClubOption.TryParse(value, out var clubId).Should().BeTrue();
        clubId.Should().BeNull();
    }

    [Fact]
    public void ClubOption_APickedClub_IsItsId()
    {
        var id = Guid.NewGuid();

        ClubOption.TryParse(id.ToString(), out var clubId).Should().BeTrue();
        clubId.Should().Be(id);
    }

    [Fact]
    public void ClubOption_ATypedName_IsRejected()
    {
        // Discord sends what was typed when no suggestion is picked.
        ClubOption.TryParse("Speedrunners", out _).Should().BeFalse();
    }

    // ---- Timezone handler ----

    [Fact]
    public void Timezone_FiltersByIdAndUsesIdAsValue()
    {
        var timezones = new List<TimeZoneInfo>
        {
            TimeZoneInfo.CreateCustomTimeZone("Europe/Berlin", TimeSpan.FromHours(1), "Berlin", "Berlin"),
            TimeZoneInfo.CreateCustomTimeZone("Europe/Paris", TimeSpan.FromHours(1), "Paris", "Paris"),
            TimeZoneInfo.CreateCustomTimeZone("America/New_York", TimeSpan.FromHours(-5), "New York", "New York"),
        };

        var results = TimezoneAutocompleteHandler.BuildSuggestions(timezones, "europe").ToList();

        results.Select(r => r.Name).Should().BeEquivalentTo("Europe/Berlin", "Europe/Paris");
        results.Should().OnlyContain(r => Equals(r.Value, r.Name));
    }

    [Fact]
    public void Timezone_CapsAtTwentyFive()
    {
        var timezones = Enumerable.Range(0, 30)
            .Select(i => TimeZoneInfo.CreateCustomTimeZone($"Zone/{i:00}", TimeSpan.Zero, $"Zone {i}", $"Zone {i}"))
            .ToList();

        var results = TimezoneAutocompleteHandler.BuildSuggestions(timezones, "Zone").ToList();

        results.Should().HaveCount(25);
    }

    // ---- StrikeId handler ----

    private static DateTimeOffset Day(int month, int day) => new(2026, month, day, 0, 0, 0, TimeSpan.Zero);

    private static StrikeIdAutocompleteHandler.StrikeOption Strike(
        string nickname, DateTimeOffset timestamp, bool revoked = false, bool expired = false) =>
        new(Guid.NewGuid(), nickname, timestamp, revoked, expired);

    [Fact]
    public void StrikeId_ShowsNicknameDateAndState_ButPassesTheId()
    {
        var strike = Strike("Alice", Day(6, 1));

        var result = StrikeIdAutocompleteHandler.BuildSuggestions([strike], revoked: false, string.Empty).Single();

        result.Name.Should().Be("Alice — 2026-06-01 (active)");
        result.Value.Should().Be(strike.StrikeId.ToString());
    }

    [Fact]
    public void StrikeId_OffersOnlyStrikesInTheStateAskedFor_NewestFirst()
    {
        StrikeIdAutocompleteHandler.StrikeOption[] strikes =
        [
            Strike("Alice", Day(1, 1), expired: true),
            Strike("Alice", Day(6, 1)),
            Strike("Carol", Day(6, 3), revoked: true),
            Strike("Dave", Day(1, 2), revoked: true, expired: true),
            Strike("Bob", Day(6, 5)),
            Strike("Carol", Day(6, 7), revoked: true),
        ];

        StrikeIdAutocompleteHandler.BuildSuggestions(strikes, revoked: false, string.Empty).Select(r => r.Name)
            .Should().Equal("Bob — 2026-06-05 (active)", "Alice — 2026-06-01 (active)", "Alice — 2026-01-01 (expired)");
        StrikeIdAutocompleteHandler.BuildSuggestions(strikes, revoked: true, string.Empty).Select(r => r.Name)
            .Should().Equal("Carol — 2026-06-07 (revoked)", "Carol — 2026-06-03 (revoked)",
                "Dave — 2026-01-02 (revoked, expired)");
    }

    [Fact]
    public void StrikeId_TypingFindsAnEntryBeyondTheFirstTwentyFive()
    {
        var strikes = Enumerable.Range(1, 30).Select(day => Strike("Alice", Day(6, day)))
            .Append(Strike("Bob", Day(1, 1)))
            .ToList();

        StrikeIdAutocompleteHandler.BuildSuggestions(strikes, revoked: false, string.Empty).Should().HaveCount(25);
        StrikeIdAutocompleteHandler.BuildSuggestions(strikes, revoked: false, "bOb").Should().ContainSingle();
        StrikeIdAutocompleteHandler.BuildSuggestions(strikes, revoked: false, " alice  06-02 ")
            .Should().ContainSingle().Which.Name.Should().Be("Alice — 2026-06-02 (active)");
    }

    [Theory]
    [InlineData("a")]
    [InlineData("🌍")]
    public void StrikeId_LongNickname_IsShortened_KeepsDateAndState_AndIsStillFoundByItsEnd(string letter)
    {
        // The leading "x" puts the cut in the middle of an emoji for one parity of the room left.
        foreach (var start in new[] { "", "x" })
        {
            var nickname = start + string.Concat(Enumerable.Repeat(letter, 100)) + "END";

            var name = StrikeIdAutocompleteHandler
                .BuildSuggestions([Strike(nickname, Day(6, 1))], revoked: false, "end").Single().Name;

            name.Length.Should().BeInRange(99, 100);
            name.Should().EndWith("… — 2026-06-01 (active)");
            name.EnumerateRunes().Should().NotContain(System.Text.Rune.ReplacementChar);
        }
    }

    [Theory]
    [InlineData(nameof(ActivityModule.ActivityStrikeModule.RevokeStrikeAsync), typeof(ActiveStrikeIdAutocompleteHandler))]
    [InlineData(nameof(ActivityModule.ActivityStrikeModule.UnrevokeStrikeAsync), typeof(RevokedStrikeIdAutocompleteHandler))]
    public void StrikeId_EachCommandUsesThePickerForItsState(string method, Type handler)
    {
        var parameter = typeof(ActivityModule.ActivityStrikeModule).GetMethod(method)!.GetParameters().Single();

        parameter.GetCustomAttribute<AutocompleteAttribute>()!.AutocompleteHandlerType.Should().Be(handler);
    }

    // ---- ExcuseId handler ----

    private static ExcuseIdAutocompleteHandler.ExcuseOption Excuse(string nickname, DateTimeOffset from, DateTimeOffset to) =>
        new(Guid.NewGuid(), nickname, from, to.AddDays(1).AddTicks(-1));

    [Fact]
    public void ExcuseId_ShowsNicknameRangeAndState_ButPassesTheId()
    {
        var excuse = Excuse("Alice", Day(6, 1), Day(6, 7));

        // Late on the last day, which still counts.
        var result = ExcuseIdAutocompleteHandler
            .BuildSuggestions([excuse], Day(6, 7).AddHours(23), string.Empty).Single();

        result.Name.Should().Be("Alice — 2026-06-01→2026-06-07 (current)");
        result.Value.Should().Be(excuse.ExcuseId.ToString());
    }

    [Fact]
    public void ExcuseId_CurrentAndUpcomingComeBeforePastOnes_NewestFirst()
    {
        ExcuseIdAutocompleteHandler.ExcuseOption[] excuses =
        [
            Excuse("Alice", Day(3, 1), Day(3, 7)),
            Excuse("Bob", Day(5, 1), Day(6, 30)),
            Excuse("Carol", Day(6, 1), Day(6, 5)),
            Excuse("Dave", Day(7, 1), Day(7, 7)),
        ];

        var results = ExcuseIdAutocompleteHandler.BuildSuggestions(excuses, Day(6, 10), string.Empty);

        results.Select(r => r.Name).Should().Equal(
            "Dave — 2026-07-01→2026-07-07 (upcoming)",
            "Bob — 2026-05-01→2026-06-30 (current)",
            "Carol — 2026-06-01→2026-06-05 (past)",
            "Alice — 2026-03-01→2026-03-07 (past)");
    }

    [Fact]
    public void ExcuseId_TypingFindsAPastExcuseBeyondTheFirstTwentyFive()
    {
        var past = Excuse("Bob", Day(1, 1), Day(1, 7));
        var excuses = Enumerable.Range(1, 30).Select(day => Excuse("Alice", Day(6, day), Day(6, day))).Append(past).ToList();

        ExcuseIdAutocompleteHandler.BuildSuggestions(excuses, Day(6, 1), string.Empty).Should().HaveCount(25);
        ExcuseIdAutocompleteHandler.BuildSuggestions(excuses, Day(6, 1), "bob past")
            .Should().ContainSingle().Which.Value.Should().Be(past.ExcuseId.ToString());
    }
}
