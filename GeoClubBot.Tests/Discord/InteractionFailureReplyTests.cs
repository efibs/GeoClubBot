using Discord;
using Discord.Interactions;
using Entities.Exceptions;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using Xunit;

namespace GeoClubBot.Tests.Discord;

public sealed class InteractionFailureReplyTests
{
    [Fact]
    public void For_ListsTheValidatorsMessages_WhenACommandWasRejected()
    {
        var rejected = new ValidationException([
            new ValidationFailure("From", "Excuse start must be within the last 5 years."),
            new ValidationFailure("To", "Excuse end must be after its start.")
        ]);

        var result = ExecuteResult.FromError(rejected);

        InteractionFailureReply.For(result).Should()
            .Be("• Excuse start must be within the last 5 years.\n• Excuse end must be after its start.");
        InteractionFailureReply.IsMembersMistake(result).Should().BeTrue();
    }

    [Fact]
    public void For_SaysTheMessageOfADomainRule()
    {
        var result = ExecuteResult.FromError(new DomainException("The excuse overlaps another one."));

        InteractionFailureReply.For(result).Should().Be("The excuse overlaps another one.");
    }

    [Fact]
    public void For_NeverShowsTheMessageOfAnUnexpectedException()
    {
        var result = ExecuteResult.FromError(new InvalidOperationException("Npgsql: connection refused"));

        InteractionFailureReply.For(result).Should().Be(InteractionFailureReply.GenericMessage);
        InteractionFailureReply.IsMembersMistake(result).Should().BeFalse();
    }

    [Fact]
    public void For_SaysWhichValueCouldNotBeRead()
    {
        var result = ExecuteResult.FromError(InteractionCommandError.ConvertFailed, "Value 2026-13-01 cannot be converted to T");

        InteractionFailureReply.For(result).Should()
            .Be("A value you entered could not be read: Value 2026-13-01 cannot be converted to T");
    }

    [Fact]
    public void For_SaysThePermissionIsMissing_WhenAPreconditionStoppedTheCommand() =>
        InteractionFailureReply.For(PreconditionResult.FromError("User requires guild permission ManageMessages."))
            .Should().Be(InteractionFailureReply.PermissionMessage);

    [Theory]
    [InlineData(GuildPermission.ManageMessages, "You need the **Manage Messages** permission to use this command.")]
    [InlineData(GuildPermission.Administrator, "You need the **Administrator** permission to use this command.")]
    [InlineData(GuildPermission.Administrator | GuildPermission.ManageMessages,
        "You need these permissions to use this command: **Administrator**, **Manage Messages**.")]
    public void For_NamesTheMissingPermissions(GuildPermission missing, string expected) =>
        InteractionFailureReply.For(PreconditionResult.FromError("User requires guild permission."), missing)
            .Should().Be(expected);

    [Fact]
    public async Task ThePermissionACommandChecksItself_IsReadFromItsAttributes()
    {
        using var modules = await LoadedInteractionModules.LoadAsync();

        var dailyNow = modules.Service.SlashCommands.Single(c => c.Name == "daily-now");
        var select = modules.Service.SlashCommands.Single(c => c.Name == "select" && c.Module.SlashGroupName == "self-roles");

        BotManual.PermissionCheckedAtRun(dailyNow).Should().Be(GuildPermission.ManageMessages);
        BotManual.PermissionCheckedAtRun(select).Should().Be((GuildPermission)0);
    }

    [Fact]
    public void For_StaysSilent_OnSuccessAndOnAnUnknownCommand()
    {
        InteractionFailureReply.For(ExecuteResult.FromSuccess()).Should().BeNull();
        InteractionFailureReply.For(ExecuteResult.FromError(InteractionCommandError.UnknownCommand, "No such command"))
            .Should().BeNull();
    }
}
