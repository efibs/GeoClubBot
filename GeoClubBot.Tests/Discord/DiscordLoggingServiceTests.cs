using Configuration;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using FluentAssertions;
using GeoClubBot.Discord.Logging;
using GeoClubBot.Discord.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace GeoClubBot.Tests.Discord;

/// <summary>
/// Which of Discord.Net's own warnings reach the log channel: routine ones must not.
/// </summary>
public sealed class DiscordLoggingServiceTests
{
    [Fact]
    public async Task ThreadMembersUpdate_OfAnUncachedThread_IsOnlyInformation()
    {
        // Sent for every archived thread a member leaving the server was in (#624).
        var entry = await LogAsync("Unknown Channel (THREAD_MEMBERS_UPDATE Channel=1453141472126697552).");

        entry.Level.Should().Be(LogLevel.Information);
    }

    [Theory]
    [InlineData("Unknown Channel (MESSAGE_CREATE Channel=1453141472126697552).")]
    [InlineData("Unknown Guild (THREAD_MEMBERS_UPDATE Guild=1453141472126697552).")]
    [InlineData("Something else")]
    public async Task OtherWarnings_StayWarnings(string message)
    {
        var entry = await LogAsync(message);

        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Be(message);
    }

    private static async Task<DiscordLogEntry> LogAsync(string message)
    {
        var queue = new DiscordChannelLogQueue();
        using var provider = new DiscordChannelLoggerProvider(queue, Options.Create(
            new DiscordLoggingConfiguration { ChannelId = 123, MinimumLogLevel = LogLevel.Information }));
        using var loggerFactory = LoggerFactory.Create(logging => logging.AddProvider(provider));
        using var client = new DiscordSocketClient();
        using var interactions = new InteractionService(client);
        var service = new DiscordLoggingService(client, interactions, loggerFactory);

        await service.LogAsync(new LogMessage(LogSeverity.Warning, "Gateway", message));

        queue.Reader.TryRead(out var entry).Should().BeTrue();
        return entry!;
    }
}
