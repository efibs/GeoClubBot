using GeoClubBot.Discord.OutputAdapters;
using Infrastructure.InputAdapters;
using Infrastructure.OutputAdapters;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Notifications;
using UseCases.OutputPorts.Rendering;

namespace GeoClubBot.DependencyInjection.Modules;

public static class DiscordAdaptersModule
{
    public static IServiceCollection AddDiscordAdaptersModule(this IServiceCollection services)
    {
        services.AddHostedService<InitialSyncService>();
        // Must stay registered before AddQuartzModule() so the startup catch-up finishes before
        // the per-minute reminder job starts (hosted services start in registration order).
        services.AddHostedService<MissedReminderCatchUpService>();
        services.AddHostedService<UserJoinedService>();
        services.AddHostedService<UserLeftService>();
        services.AddHostedService<ReleaseNotesStartupService>();

        services.AddTransient<IActivityStatusMessageFormatter, DiscordActivityStatusMessageFormatter>();
        services.AddTransient<IActivityStatusMessageSender, DiscordActivityStatusMessageSender>();
        services.AddTransient<IDiscordStatusUpdater, DiscordDiscordStatusUpdater>();
        services.AddTransient<IDiscordMessageAccess, DiscordDiscordMessageAccess>();
        services.AddTransient<IAiQuizMessages, DiscordAiQuizMessages>();
        services.AddTransient<IReleaseNotesMessages, DiscordReleaseNotesMessages>();
        services.AddTransient<IBotFeatureDirectory, DiscordBotFeatureDirectory>();
        services.AddTransient<IDiscordServerRolesAccess, DiscordDiscordServerRolesAccess>();
        services.AddTransient<IDiscordMemberPermissionAccess, DiscordDiscordMemberPermissionAccess>();
        services.AddTransient<IDiscordGuildMembershipAccess, DiscordGuildMembershipAccess>();
        services.AddTransient<IDiscordTextChannelAccess, DiscordDiscordTextChannelAccess>();
        services.AddTransient<IDiscordSelfUserAccess, DiscordDiscordSelfUserAccess>();
        services.AddTransient<DiscordDirectMessageAccess>();
        services.AddTransient<IDiscordDirectMessageAccess, DiscordDirectMessageAccess>();
        services.AddTransient<IMissionBoardChangeMessages, DiscordMissionBoardChangeMessages>();
        services.AddTransient<IDiscordServerStatsAccess, DiscordDiscordServerStatsAccess>();
        services.AddTransient<IDiscordOnlineCountReader, CachingDiscordOnlineCountReader>();

        // Fan-out: every IClubEventNotifier consumer must inject IEnumerable<IClubEventNotifier>
        services.AddTransient<IClubEventNotifier, DiscordMessageClubEventNotifier>();

        return services;
    }
}
