using Entities;
using FluentAssertions;
using GeoClubBot.Discord.InputAdapters.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using UseCases.UseCases.Excuses;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// The dates <c>/member-activity excuse add</c> and <c>update</c> store. Replying needs a live interaction, so
/// the mediator stops the command once it was sent.
/// </summary>
public sealed class ActivityExcuseModuleTests
{
    private static readonly DateTimeOffset FirstMoment = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    private readonly ISender _mediator = Substitute.For<ISender>();
    private readonly ActivityModule.ActivityExcuseModule _module;

    public ActivityExcuseModuleTests() =>
        _module = new ActivityModule.ActivityExcuseModule(
            _mediator,
            NullLogger<ActivityModule.ActivityExcuseModule>.Instance,
            Substitute.For<IConfirmationPrompts>());

    [Theory]
    [InlineData(24)]
    [InlineData(31)]
    public async Task Add_CoversTheWholeLastDay(int lastDay)
    {
        _mediator.Send(Arg.Any<GetGeoGuessrUserByUserIdQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<GeoGuessrUser>.Success(GeoGuessrUser.Create("user-1", "Ada")));
        _mediator.Send(Arg.Any<AddExcuseCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(new CommandSent());

        var act = () => _module.AddExcuseAsync("user-1", new DateTime(2026, 12, 24), new DateTime(2026, 12, lastDay));

        await act.Should().ThrowAsync<CommandSent>();
        await _mediator.Received(1).Send(
            new AddExcuseCommand("user-1", FirstMoment, EndOf(lastDay)), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(24)]
    [InlineData(31)]
    public async Task Update_CoversTheWholeLastDay(int lastDay)
    {
        var id = Guid.NewGuid();
        _mediator.Send(Arg.Any<UpdateExcuseCommand>(), Arg.Any<CancellationToken>()).ThrowsAsync(new CommandSent());

        var act = () => _module.UpdateExcuseAsync(
            id.ToString(), new DateTime(2026, 12, 24), new DateTime(2026, 12, lastDay));

        await act.Should().ThrowAsync<CommandSent>();
        await _mediator.Received(1).Send(
            new UpdateExcuseCommand(id, FirstMoment, EndOf(lastDay)), Arg.Any<CancellationToken>());
    }

    private static DateTimeOffset EndOf(int day) =>
        new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero).AddDays(1).AddTicks(-1);

    private sealed class CommandSent : Exception;
}
