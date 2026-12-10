using Configuration;
using Microsoft.Extensions.Options;
using UseCases.OutputPorts.Discord;
using Utilities;

namespace UseCases.UseCases.ReleaseNotes;

/// <summary>Who may approve release notes and make them on demand (#573): administrators and the configured roles.</summary>
public sealed class ReleaseNotesAccess(
    IDiscordMemberPermissionAccess permissions,
    IOptions<ReleaseNotesConfiguration> configuration)
{
    public static readonly Error Disabled =
        Error.Forbidden("release_notes.disabled", "Release notes are switched off.");

    public static readonly Error NotAnApprover =
        Error.Forbidden("release_notes.not_admin", "Only admins can approve release notes.");

    /// <summary>
    /// The buttons sit on a message everyone in the draft channel can see, and Discord lets server admins grant
    /// the command to anyone, so the roles are checked on every press.
    /// </summary>
    public async Task<Result> CheckAsync(ulong discordUserId, CancellationToken cancellationToken)
    {
        var settings = configuration.Value;
        if (!settings.Enabled)
        {
            return Disabled;
        }

        var allowed = await permissions
            .IsAdministratorOrHasAnyRoleAsync(discordUserId, settings.AdminRoleIds, cancellationToken)
            .ConfigureAwait(false);

        return allowed ? Result.Success() : NotAnApprover;
    }
}
