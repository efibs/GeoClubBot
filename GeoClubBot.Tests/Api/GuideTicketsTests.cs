using System.Diagnostics;
using FluentAssertions;
using GeoClubBot.Guides;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Xunit;

namespace GeoClubBot.Tests.Api;

public sealed class GuideTicketsTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly TimeProvider _time = Substitute.For<TimeProvider>();
    private readonly GuideTickets _tickets;

    public GuideTicketsTests()
    {
        _time.GetUtcNow().Returns(Now);
        _tickets = new GuideTickets(new EphemeralDataProtectionProvider(), _time);
    }

    [Fact]
    public void A_ticket_names_its_user_until_it_expires()
    {
        var ticket = _tickets.Issue("example", 42);

        _time.GetUtcNow().Returns(Now + GuideTickets.Lifetime - TimeSpan.FromSeconds(1));
        _tickets.Read(ticket, "example").Should().Be(42);

        _time.GetUtcNow().Returns(Now + GuideTickets.Lifetime);
        _tickets.Read(ticket, "example").Should().BeNull();
    }

    [Fact]
    public void A_ticket_opens_no_other_guide() =>
        _tickets.Read(_tickets.Issue("example", 42), "other").Should().BeNull();

    [Fact]
    public void A_ticket_needs_no_escaping_in_an_address()
    {
        var ticket = _tickets.Issue("example", ulong.MaxValue);

        Uri.EscapeDataString(ticket).Should().Be(ticket);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("example|42|99999999999")]
    public void A_made_up_ticket_is_refused(string ticket) => _tickets.Read(ticket, "example").Should().BeNull();

    [Fact]
    public void A_changed_ticket_is_refused()
    {
        var ticket = _tickets.Issue("example", 42).ToCharArray();
        ticket[^5] = ticket[^5] == 'A' ? 'B' : 'A';

        _tickets.Read(new string(ticket), "example").Should().BeNull();
    }

    [Theory]
    [InlineData("/api/v1/activity/guides/example/s/SECRET/photos/a.jpg", "/api/v1/activity/guides/example/s/-/photos/a.jpg")]
    [InlineData("/api/v1/activity/guides/example/s/SECRET", "/api/v1/activity/guides/example/s/-")]
    [InlineData("/api/v1/activity/me", null)]
    public void Traces_do_not_show_the_ticket(string path, string? expected)
    {
        using var activity = new Activity("request");
        var context = new DefaultHttpContext();
        context.Request.Path = path;

        GuideTickets.HideInTrace(activity, context.Request);

        activity.GetTagItem("url.path").Should().Be(expected);
    }
}
