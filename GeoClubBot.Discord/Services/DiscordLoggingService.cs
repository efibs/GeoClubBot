using System.Net.WebSockets;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;

namespace GeoClubBot.Discord.Services;

/// <summary>
/// Service providing logging functionality to the discord bot classes.
/// </summary>
public partial class DiscordLoggingService
{
    public DiscordLoggingService(DiscordSocketClient client, InteractionService interactionService,
        ILoggerFactory loggerFactory)
    {
        // Store the logger factory
        _loggerFactory = loggerFactory;

        // Attach the log method
        client.Ready += ReadyAsync;
        client.Log += LogAsync;
        interactionService.Log += LogAsync;

        // Attach connected / disconnected event listeners
        client.Connected += OnConnectedAsync;
        client.Disconnected += OnDisconnectedAsync;
    }

    private Task ReadyAsync()
    {
        LogDiscordBotReady(_loggerFactory.CreateLogger("Startup"));
        return Task.CompletedTask;
    }

    internal Task LogAsync(LogMessage message)
    {
        var logger = _loggerFactory.CreateLogger(message.Source);

        // Discord periodically recycles gateway connections for load-balancing/maintenance.
        // The library reconnects automatically, so this is routine rather than a real
        // problem. It surfaces as a warning carrying a GatewayReconnectException or a
        // WebSocketException (Discord often drops the socket without a clean close
        // handshake); downgrade it to information to avoid noisy periodic warnings.
        if (IsExpectedGatewayDisconnect(message.Exception))
        {
            LogDiscordInfo(logger, message.Exception, message.Message);
            return Task.CompletedTask;
        }

        // A member leaving the server makes Discord send an update for every thread they were in,
        // archived ones included, which the library does not know (#624).
        if (IsUpdateOfUncachedThread(message))
        {
            LogDiscordInfo(logger, message.Exception, message.Message);
            return Task.CompletedTask;
        }

        switch (message.Severity)
        {
            case LogSeverity.Critical:
                LogDiscordCritical(logger, message.Exception, message.Message);
                break;
            case LogSeverity.Error:
                LogDiscordError(logger, message.Exception, message.Message);
                break;
            case LogSeverity.Warning:
                LogDiscordWarning(logger, message.Exception, message.Message);
                break;
            case LogSeverity.Info:
                LogDiscordInfo(logger, message.Exception, message.Message);
                break;
            case LogSeverity.Verbose:
                LogDiscordTrace(logger, message.Exception, message.Message);
                break;
            case LogSeverity.Debug:
                LogDiscordDebug(logger, message.Exception, message.Message);
                break;
        }

        return Task.CompletedTask;
    }

    private Task OnConnectedAsync()
    {
        LogConnectedToGateway(_loggerFactory.CreateLogger("Connection"));
        return Task.CompletedTask;
    }

    private Task OnDisconnectedAsync(Exception ex)
    {
        var logger = _loggerFactory.CreateLogger("Connection");

        // A server-requested reconnect or a socket the remote closed without a clean
        // handshake is expected and handled automatically by the library, so log it as
        // information. Other disconnects may indicate a real problem and stay at warning.
        if (IsExpectedGatewayDisconnect(ex))
        {
            LogGatewayRequestedReconnect(logger);
        }
        else
        {
            LogDisconnectedFromGateway(logger, ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Determines whether an exception represents a routine gateway disconnect that the
    /// library recovers from automatically. Discord recycles connections regularly: it may
    /// send a <see cref="GatewayReconnectException"/>, or simply drop the WebSocket without
    /// completing the close handshake, which surfaces as a <see cref="WebSocketException"/>.
    /// </summary>
    private static bool IsExpectedGatewayDisconnect(Exception? exception)
    {
        // Walk the exception chain because the socket failure can be nested inside an
        // outer WebSocketException (e.g. "WebSocket connection was closed").
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is GatewayReconnectException or WebSocketException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether the library complains about the members of a thread it has not cached. It only
    /// learns of the threads active when it connects or used since, so this is routine, and nothing in the
    /// bot follows thread members. The library offers no code for it, only this text; the same complaint
    /// about any other event stays a warning.
    /// </summary>
    private static bool IsUpdateOfUncachedThread(LogMessage message) =>
        message.Severity == LogSeverity.Warning
        && message.Message?.StartsWith("Unknown Channel (THREAD_MEMBERS_UPDATE ", StringComparison.Ordinal) == true;

    private readonly ILoggerFactory _loggerFactory;

    [LoggerMessage(LogLevel.Information, "Discord bot is ready.")]
    static partial void LogDiscordBotReady(ILogger logger);

    [LoggerMessage(LogLevel.Information, "Connected to Discord Gateway.")]
    static partial void LogConnectedToGateway(ILogger logger);

    [LoggerMessage(LogLevel.Warning, "Disconnected from the Discord Gateway.")]
    static partial void LogDisconnectedFromGateway(ILogger logger, Exception ex);

    [LoggerMessage(LogLevel.Information, "Disconnected from the Discord Gateway: server requested a reconnect.")]
    static partial void LogGatewayRequestedReconnect(ILogger logger);

    // The Discord library emits arbitrary message text at runtime; we forward it as a
    // structured "{Message}" property so the placeholder name is stable.
    [LoggerMessage(LogLevel.Critical, "{Message}")]
    static partial void LogDiscordCritical(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Error, "{Message}")]
    static partial void LogDiscordError(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Warning, "{Message}")]
    static partial void LogDiscordWarning(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Information, "{Message}")]
    static partial void LogDiscordInfo(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Trace, "{Message}")]
    static partial void LogDiscordTrace(ILogger logger, Exception? exception, string message);

    [LoggerMessage(LogLevel.Debug, "{Message}")]
    static partial void LogDiscordDebug(ILogger logger, Exception? exception, string message);
}
