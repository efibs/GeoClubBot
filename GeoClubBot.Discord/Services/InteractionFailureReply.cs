using System.Text.RegularExpressions;
using Discord;
using Discord.Interactions;
using Entities.Exceptions;
using FluentValidation;

namespace GeoClubBot.Discord.Services;

/// <summary>
/// What a member is told when a command, button or form fails before it could answer (#568): the
/// validator's own messages, the value that could not be read, or that they may not use it. Commands
/// run off the gateway thread (Discord.Net's default <see cref="RunMode.Async"/>), so a failure only
/// reaches <see cref="InteractionService.InteractionExecuted"/>, never the caller.
/// </summary>
public static class InteractionFailureReply
{
    public const string PermissionMessage = "You don't have permission to use this command.";

    public const string GenericMessage =
        "Something went wrong. Please try again later. If the issue persists, contact an admin.";

    /// <summary>The reply to a failed <paramref name="result"/>; null when it succeeded or nothing is to be said.</summary>
    /// <param name="missing">The permissions a <c>[RequireUserPermission]</c> asked for that the member lacks, if any.</param>
    public static string? For(IResult result, GuildPermission missing = 0)
    {
        if (result.IsSuccess)
        {
            return null;
        }

        return result.Error switch
        {
            InteractionCommandError.UnmetPrecondition => PermissionReply(missing),
            InteractionCommandError.Exception when result is ExecuteResult { Exception: { } exception } =>
                ForException(exception),
            // A value Discord.Net could not convert, e.g. a date typed as 2026-13-01.
            InteractionCommandError.Exception or InteractionCommandError.ConvertFailed
                or InteractionCommandError.BadArgs or InteractionCommandError.ParseFailed =>
                string.IsNullOrWhiteSpace(result.ErrorReason)
                    ? "A value you entered could not be read. Please check it and try again."
                    : $"A value you entered could not be read: {result.ErrorReason}",
            InteractionCommandError.Unsuccessful => GenericMessage,
            // An unknown command or a stale button: another handler may own it, so stay silent.
            _ => null
        };
    }

    /// <summary>Names the missing permissions as Discord's settings do: "Manage Messages", not "ManageMessages".</summary>
    private static string PermissionReply(GuildPermission missing)
    {
        var names = Enum.GetValues<GuildPermission>()
            .Where(permission => missing.HasFlag(permission))
            .Select(permission => $"**{Regex.Replace(permission.ToString(), "(?<=[a-z])(?=[A-Z])", " ")}**")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return names.Count switch
        {
            0 => PermissionMessage,
            1 => $"You need the {names[0]} permission to use this command.",
            _ => $"You need these permissions to use this command: {string.Join(", ", names)}."
        };
    }

    /// <summary>The reply to an exception a command threw: what was wrong with the input when it says so.</summary>
    public static string ForException(Exception exception) => exception switch
    {
        ValidationException { Errors: var errors } when errors.Any() =>
            string.Join("\n", errors.Select(error => $"• {error.ErrorMessage}").Distinct(StringComparer.Ordinal)),
        ValidationException or DomainException or NotFoundException when !string.IsNullOrWhiteSpace(exception.Message) =>
            exception.Message,
        _ => GenericMessage
    };

    /// <summary>Whether <paramref name="result"/> failed for something the member did, not a bug of the bot.</summary>
    public static bool IsMembersMistake(IResult result) => result.Error switch
    {
        InteractionCommandError.UnmetPrecondition or InteractionCommandError.ConvertFailed
            or InteractionCommandError.BadArgs or InteractionCommandError.ParseFailed => true,
        InteractionCommandError.Exception => result is not ExecuteResult { Exception: { } exception }
                                             || exception is ValidationException or DomainException or NotFoundException,
        _ => false
    };
}
