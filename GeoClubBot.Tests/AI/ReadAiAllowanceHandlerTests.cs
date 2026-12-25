using Configuration;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.AI.Conversations;
using Xunit;

namespace GeoClubBot.Tests.AI;

public sealed class ReadAiAllowanceHandlerTests
{
    private const ulong Member = 42;
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 22, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 12, 31);

    private readonly IAiBudgetRepository _budget = Substitute.For<IAiBudgetRepository>();
    private readonly IAiConversationRepository _conversations = Substitute.For<IAiConversationRepository>();

    [Fact]
    public async Task Handle_ReadsTheDaysCounter_AndTheMembersLastHour()
    {
        _budget.ReadAsync(Today, Arg.Any<CancellationToken>()).Returns(new AiBudgetSnapshot(Today, 14, 0, 0));
        _conversations.CountUserTurnsSinceAsync(Member, Now.AddHours(-1), Arg.Any<CancellationToken>()).Returns(2);

        var allowance = await ReadAsync();

        allowance.Should().Be(new AiAllowance(45, 14, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), 6, 2));
        allowance.LeftToday.Should().Be(31);
    }

    [Fact]
    public async Task Handle_LeavesOutOnlyWhatCannotBeRead()
    {
        _budget.ReadAsync(Today, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("down"));
        _conversations.CountUserTurnsSinceAsync(Member, Now.AddHours(-1), Arg.Any<CancellationToken>()).Returns(2);

        var allowance = await ReadAsync();

        allowance.UsedToday.Should().BeNull();
        allowance.LeftToday.Should().BeNull();
        allowance.IsSpent.Should().BeFalse("an unread counter is not a spent one");
        allowance.MemberAnswersLastHour.Should().Be(2);
    }

    [Fact]
    public async Task Handle_CountsNoAnswers_WhenThereIsNoHourlyLimit()
    {
        _budget.ReadAsync(Today, Arg.Any<CancellationToken>()).Returns(new AiBudgetSnapshot(Today, 0, 0, 0));

        var allowance = await ReadAsync(perHour: 0);

        allowance.MemberAnswersLastHour.Should().BeNull();
        allowance.IsMemberLimitReached.Should().BeFalse();
        await _conversations.DidNotReceiveWithAnyArgs().CountUserTurnsSinceAsync(default, default, default);
    }

    private Task<AiAllowance> ReadAsync(int perHour = 6)
    {
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(Now);

        return new ReadAiAllowanceHandler(
                _budget, _conversations,
                Options.Create(new AiConfiguration
                {
                    MaxRequestsPerUserPerHour = perHour,
                    OpenRouter = new OpenRouterConfiguration { DailyRequestBudget = 45 }
                }),
                clock, NullLogger<ReadAiAllowanceHandler>.Instance)
            .Handle(new ReadAiAllowanceQuery(Member), CancellationToken.None);
    }
}
