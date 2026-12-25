using GeoClubBot.Discord.InputAdapters.Interactions.Activity;
using GeoClubBot.Discord.Services;
using UseCases.UseCases.Strikes;
using Utilities;
using VerifyXunit;

namespace GeoClubBot.Tests.Discord;

public sealed class OwnStrikesFormatterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public Task Render_WithinTheLimit_WithExcuses() =>
        VerifyRendered(new MemberStrikesAndExcuses(2, [Strike(-10)],
        [
            // As /member-activity excuse add stores 30 November to 5 December.
            new TimeRange(Day(2026, 11, 30), Day(2026, 12, 6).AddTicks(-1)),
            new TimeRange(Day(2026, 12, 24), Day(2027, 1, 2).AddTicks(-1))
        ]));

    [Fact]
    public Task Render_OutOfStrikes() =>
        VerifyRendered(new MemberStrikesAndExcuses(1, [Strike(-20), Strike(-10)], []));

    [Fact]
    public Task Render_Nothing() => VerifyRendered(new MemberStrikesAndExcuses(2, [], []));

    private static Task VerifyRendered(MemberStrikesAndExcuses own) =>
        Verifier.Verify(string.Join("\n=====\n", ListMessages.Split(OwnStrikesFormatter.Render(own, Now))));

    private static ActiveStrike Strike(int days) => new(Now.AddDays(days), Now.AddDays(days + 60));

    private static DateTimeOffset Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);
}
