using Constants;
using Discord.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Base;
using MediatR;
using Microsoft.Extensions.Logging;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Confirmations;

/// <summary>The Yes and Cancel buttons of every <see cref="ConfirmationQuestion"/>.</summary>
public sealed class ConfirmationModule(
    ISender mediator, ILogger<ConfirmationModule> logger, IConfirmationPrompts confirmations)
    : ClubBotInteractionModule(mediator, logger)
{
    [ComponentInteraction($"{ComponentIds.ConfirmYesButtonId}:*", ignoreGroupNames: true)]
    public Task YesAsync(string id) => AnswerAsync(id, yes: true);

    [ComponentInteraction($"{ComponentIds.ConfirmCancelButtonId}:*", ignoreGroupNames: true)]
    public Task CancelAsync(string id) => AnswerAsync(id, yes: false);

    private Task AnswerAsync(string id, bool yes) =>
        ExecuteAsync(ct => confirmations.AnswerAsync(Context.Interaction, id, yes, Mediator, ct), ephemeral: true);
}
