using System.Diagnostics;
using Configuration;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using GeoClubBot.Discord.InputAdapters.Interactions;
using GeoClubBot.Discord.InputAdapters.Interactions.Help;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GeoClubBot.Discord.Services;

public partial class InteractionHandler
{
    public InteractionHandler(DiscordSocketClient client, InteractionService interactionService,
        IServiceProvider serviceProvider, ILogger<InteractionHandler> logger, IOptions<DiscordConfiguration> config)
    {
        _client = client;
        _interactionService = interactionService;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _config = config.Value;

        client.Ready += CreateSlashCommandsAsync;
        client.InteractionCreated += HandleInteractionAsync;
        interactionService.InteractionExecuted += ReportFailureAsync;
    }

    private async Task CreateSlashCommandsAsync()
    {
        try
        {
            // Get the assembly containing the commands
            var commandsAssembly = typeof(INteractionsAssemblyMarker).Assembly;

            // Add the modules via reflection
            await _interactionService.AddModulesAsync(commandsAssembly, _serviceProvider).ConfigureAwait(false);

            // Register the slash commands
            await _interactionService.RegisterCommandsToGuildAsync(_config.ServerId).ConfigureAwait(false);

            LogSlashCommandsRegistered(_logger);
        }
        catch (Exception ex)
        {
            LogFailedToCreateSlashCommands(_logger, ex);
        }
    }

    private async Task HandleInteractionAsync(SocketInteraction interaction)
    {
        if (interaction is null)
        {
            // Discord.Net's ApplicationCommandType predates some command types Discord has since
            // added (e.g. the Entry Point "Launch" command - see EntryPointCommandGatewayListener),
            // and SocketInteraction.Create returns null instead of a usable object for those.
            // Nothing to do here; they're handled elsewhere.
            return;
        }

        // Log debug
        LogHandlingInteractionOnGuildInChannel(interaction.GuildId, interaction.ChannelId);

        // Root span for the interaction. The MediatR use-case spans nest underneath this so a
        // single trace shows the whole "Discord command -> use case -> EF/HTTP" flow.
        using var activity = DiscordDiagnostics.ActivitySource.StartActivity(
            ActivityNameFor(interaction), ActivityKind.Server);
        activity?.SetTag("discord.interaction_type", interaction.Type.ToString());
        activity?.SetTag("discord.guild_id", interaction.GuildId);
        activity?.SetTag("discord.channel_id", interaction.ChannelId);

        try
        {
            // Create the interaction context
            var ctx = new SocketInteractionContext(_client, interaction);

            // Execute the command
            var result = await _interactionService.ExecuteCommandAsync(ctx, _serviceProvider).ConfigureAwait(false);

            // Commands run asynchronously, so this only fails when the interaction never reached one;
            // a command's own failure is answered by ReportFailureAsync.
            if (!result.IsSuccess)
            {
                activity?.SetStatus(ActivityStatusCode.Error, result.ErrorReason);
            }
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.AddException(ex);
            LogFailedToHandleInteraction(_logger, ex);
        }
    }

    /// <summary>
    /// Tells the member why a command, button or form failed (#568). Without this a thrown exception, a
    /// value that could not be read or an unmet precondition shows only as "The application did not
    /// respond", and the reason only in the logs.
    /// </summary>
    private async Task ReportFailureAsync(ICommandInfo? command, IInteractionContext context, IResult result)
    {
        if (result.IsSuccess)
        {
            return;
        }

        var commandName = command?.Name ?? "unknown";
        if (InteractionFailureReply.IsMembersMistake(result))
        {
            LogInteractionRejected(commandName, result.ErrorReason);
        }
        else if (result is ExecuteResult { Exception: { } exception })
        {
            LogInteractionThrew(_logger, exception, commandName);
        }
        else
        {
            LogSlashCommandFailed(result.ErrorReason);
        }

        var interaction = context.Interaction;
        if (interaction is IAutocompleteInteraction || InteractionFailureReply.For(result) is not { } message)
        {
            return;
        }

        if (HelpHint.For(command?.Module) is { } hint)
        {
            message = $"{message}\n{hint}";
        }

        try
        {
            if (interaction.HasResponded)
            {
                await interaction.FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None)
                    .ConfigureAwait(false);
            }
            else
            {
                await interaction.RespondAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            LogFailureReplyFailed(_logger, ex, commandName);
        }
    }

    private static string ActivityNameFor(SocketInteraction interaction) => interaction switch
    {
        SocketSlashCommand slash => $"slash {slash.Data.Name}",
        SocketMessageComponent component => $"component {component.Data.CustomId}",
        SocketModal modal => $"modal {modal.Data.CustomId}",
        _ => interaction.Type.ToString()
    };

    private readonly DiscordSocketClient _client;
    private readonly InteractionService _interactionService;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<InteractionHandler> _logger;
    private readonly DiscordConfiguration _config;

    [LoggerMessage(LogLevel.Debug, "Handling interaction on guild {guild} in channel {channel}")]
    partial void LogHandlingInteractionOnGuildInChannel(ulong? guild, ulong? channel);

    [LoggerMessage(LogLevel.Error, "Slash command failed: {reason}")]
    partial void LogSlashCommandFailed(string reason);

    [LoggerMessage(LogLevel.Information, "Interaction {command} rejected: {reason}")]
    partial void LogInteractionRejected(string command, string reason);

    [LoggerMessage(LogLevel.Error, "Interaction {command} threw")]
    static partial void LogInteractionThrew(ILogger<InteractionHandler> logger, Exception ex, string command);

    [LoggerMessage(LogLevel.Error, "Failed to tell the member why interaction {command} failed")]
    static partial void LogFailureReplyFailed(ILogger<InteractionHandler> logger, Exception ex, string command);

    [LoggerMessage(LogLevel.Information, "Slash commands registered")]
    static partial void LogSlashCommandsRegistered(ILogger<InteractionHandler> logger);

    [LoggerMessage(LogLevel.Error, "Failed to create slash commands")]
    static partial void LogFailedToCreateSlashCommands(ILogger<InteractionHandler> logger, Exception ex);

    [LoggerMessage(LogLevel.Error, "Failed to handle interaction")]
    static partial void LogFailedToHandleInteraction(ILogger<InteractionHandler> logger, Exception ex);
}
