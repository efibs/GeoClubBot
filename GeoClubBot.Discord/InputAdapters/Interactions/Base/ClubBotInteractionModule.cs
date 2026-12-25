using Discord;
using Discord.Interactions;
using Entities;
using FluentValidation;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.Logging;
using UseCases.UseCases.GeoGuessrAccountLinking;
using Utilities;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Base;

/// <summary>
/// Base for slash-command modules. Standardises the
/// "defer → run body → friendly followup on failure" flow so each command can shrink
/// to a single ExecuteAsync(...) call.
/// </summary>
public abstract partial class ClubBotInteractionModule(ISender mediator, ILogger logger)
    : InteractionModuleBase<SocketInteractionContext>
{
    protected ISender Mediator { get; } = mediator;

    protected ILogger Logger { get; } = logger;

    /// <summary>
    /// Defers the current interaction, runs <paramref name="body"/>, and sends a friendly
    /// followup if it throws. Any exception is logged and swallowed so Discord callers
    /// always see a response.
    /// <para>
    /// Commands without <paramref name="ephemeral"/> answer publicly, but their failures reach only the
    /// member. Errors the <paramref name="body"/> sends itself must go through
    /// <see cref="FollowupErrorAsync"/> or <see cref="FollowupFailureAsync"/> for that.
    /// </para>
    /// </summary>
    protected async Task ExecuteAsync(
        Func<CancellationToken, Task> body,
        bool ephemeral = false,
        string? failureMessage = null)
    {
        await DeferAsync(ephemeral).ConfigureAwait(false);
        _deferredPublicly = !ephemeral;

        try
        {
            await body(CancellationToken.None).ConfigureAwait(false);
        }
        catch (ValidationException validationEx)
        {
            // Bubble up the actual field-level messages from the validator so the user
            // can correct the bad input. ValidationBehavior in the MediatR pipeline throws
            // this when an AbstractValidator<T> fails.
            LogValidationRejected(
                Logger, GetType().Name, body.Method.Name,
                string.Join("; ", validationEx.Errors.Select(e => e.ErrorMessage)));

            await TrySendFollowupAsync(WithHelpHint(InteractionFailureReply.ForException(validationEx))).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogSlashCommandFailed(Logger, ex, GetType().Name, body.Method.Name);

            var message = failureMessage
                ?? InteractionFailureReply.GenericMessage;
            await TrySendFollowupAsync(WithHelpHint(message)).ConfigureAwait(false);
        }
    }

    /// <summary>Points a failed command's reply to the command's page of <c>/help</c>.</summary>
    private string WithHelpHint(string message) =>
        HelpHint.For(GetType()) is { } hint ? $"{message}\n{hint}" : message;

    private async Task TrySendFollowupAsync(string message)
    {
        try
        {
            await FollowupErrorAsync(message).ConfigureAwait(false);
        }
        catch (Exception followupEx)
        {
            LogFollowupDeliveryFailed(Logger, followupEx, GetType().Name);
        }
    }

    /// <summary>The reply when a member option holds no known user id, e.g. a nickname typed without picking.</summary>
    protected const string UnknownMemberMessage = "Unknown member. Please pick one of the suggested members.";

    /// <summary>
    /// The GeoGuessr user picked in a member option, whose value is the user id
    /// (<see cref="Autocomplete.MemberAutocompleteHandler"/>), or null when it names no known user.
    /// </summary>
    protected async Task<GeoGuessrUser?> ReadPickedUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        var user = await Mediator
            .Send(new GetGeoGuessrUserByUserIdQuery(userId), cancellationToken)
            .ConfigureAwait(false);

        return user.ValueOrNull;
    }

    /// <summary>
    /// Sends a friendly followup for a Result&lt;T&gt;.Failure, derived from the error's
    /// <see cref="ErrorType"/>. Use after a Mediator.Send(...) that returns a Result. Only the member
    /// sees it, as with <see cref="FollowupErrorAsync"/>.
    /// </summary>
    protected Task FollowupFailureAsync(Error error) => FollowupErrorAsync(FriendlyMessageFor(error));

    /// <summary>
    /// Sends an error, refusal or "nothing found" from the body of <see cref="ExecuteAsync"/> to the member
    /// alone, also in a command that answers publicly. There, never use
    /// <c>FollowupAsync(message, ephemeral: true)</c> for it: Discord ignores the flag on the first follow-up
    /// after a public deferral and shows the message to the whole channel (<see cref="PrivateErrorReply"/>).
    /// Safe after a public result was posted, and for buttons and forms: only the open "is thinking…"
    /// placeholder is ever removed.
    /// </summary>
    protected Task FollowupErrorAsync(string message) =>
        _deferredPublicly
            ? PrivateErrorReply.SendAsync(Context.Interaction, message, Logger)
            : FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);

    // Whether there may be a public placeholder to remove; a private deferral saves asking Discord.
    private bool _deferredPublicly;

    /// <summary>
    /// What a member reads for <paramref name="error"/>: its own message, so write that for members (no ids,
    /// codes or internals). Only an unexpected error stays general.
    /// </summary>
    public static string FriendlyMessageFor(Error error) => error.Type switch
    {
        ErrorType.NotFound => string.IsNullOrEmpty(error.Message) ? "The requested item was not found." : error.Message,
        ErrorType.Validation => string.IsNullOrEmpty(error.Message) ? "The request was invalid." : error.Message,
        ErrorType.Conflict => string.IsNullOrEmpty(error.Message) ? "The request conflicts with the current state." : error.Message,
        ErrorType.Forbidden => string.IsNullOrEmpty(error.Message) ? "You do not have permission to do that." : error.Message,
        ErrorType.Unauthorized => string.IsNullOrEmpty(error.Message) ? "You must be authenticated to do that." : error.Message,
        _ => "Something went wrong. Please try again later. If the issue persists, contact an admin."
    };

    [LoggerMessage(LogLevel.Information, "Slash command {Module}.{Method} rejected by validation: {Errors}")]
    static partial void LogValidationRejected(ILogger logger, string module, string method, string errors);

    [LoggerMessage(LogLevel.Error, "Slash command {Module}.{Method} failed")]
    static partial void LogSlashCommandFailed(ILogger logger, Exception ex, string module, string method);

    [LoggerMessage(LogLevel.Error, "Failed to deliver followup error message for {Module}")]
    static partial void LogFollowupDeliveryFailed(ILogger logger, Exception ex, string module);
}
