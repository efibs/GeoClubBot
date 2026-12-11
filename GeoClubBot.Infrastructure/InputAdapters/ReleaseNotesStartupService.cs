using Configuration;
using GeoClubBot.Discord.Services;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UseCases.UseCases.ReleaseNotes;

namespace Infrastructure.InputAdapters;

/// <summary>
/// Drafts the release notes of a version started for the first time (#573), once Discord is ready: the notes
/// name the commands, which are loaded then. In the background, so the AI's answer (up to a minute and a half)
/// never holds up the start of anything else. <see cref="ReleaseNotesConfiguration.Schedule"/> retries what fails.
/// </summary>
public sealed partial class ReleaseNotesStartupService(
    DiscordBotReadyService botReadyService,
    IServiceScopeFactory scopeFactory,
    IOptions<ReleaseNotesConfiguration> options,
    ILogger<ReleaseNotesStartupService> logger) : BackgroundService
{
    /// <summary>Lets the slash commands, registered on the same ready signal, be in place first.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        try
        {
            await botReadyService.DiscordSocketClientReady.WaitAsync(stoppingToken).ConfigureAwait(false);
            await Task.Delay(SettleDelay, stoppingToken).ConfigureAwait(false);

            await using var scope = scopeFactory.CreateAsyncScope();
            var mediator = scope.ServiceProvider.GetRequiredService<ISender>();
            await mediator.Send(new PrepareReleaseNotesCommand(), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            LogFailed(logger, ex);
        }
    }

    [LoggerMessage(LogLevel.Error, "Error while preparing the release notes at start-up.")]
    static partial void LogFailed(ILogger<ReleaseNotesStartupService> logger, Exception ex);
}
