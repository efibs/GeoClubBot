using Configuration;
using Microsoft.Extensions.Options;
using UseCases.UseCases.Club;
using UseCases.UseCases.ClubMemberActivity;
using UseCases.UseCases.ClubMemberActivity.ActivityCheckPhases;
using UseCases.UseCases.ClubMemberActivity.Rules;
using UseCases.UseCases.ClubMembers;
using UseCases.UseCases.MemberPrivateChannels;
using UseCases.UseCases.Strikes;

namespace GeoClubBot.DependencyInjection.Modules;

public static class ClubMembersModule
{
    public static IServiceCollection AddClubMembersModule(this IServiceCollection services)
    {
        // ClubMember, User, Club, ClubMemberActivity, MemberPrivateChannels, and Organization
        // use cases have all migrated to MediatR; their handlers are auto-discovered from
        // the use-cases assembly in Program.cs.

        // IClubLevelTracker holds the in-memory last-observed level state shared across
        // CheckClubLevelCommand invocations, so it must be a singleton.
        services.AddSingleton<IClubLevelTracker, ClubLevelTracker>();

        // The activity check runs clubs in parallel but posts every club's report messages to the
        // same channel. IActivityReportPublishGate serializes the publish region so one club's
        // messages never interleave with another's, so it must be a singleton shared across scopes.
        services.AddSingleton<IActivityReportPublishGate, ActivityReportPublishGate>();

        // Every membership writer (roster sync, activity check, member lookup, socket push events)
        // takes this one gate, so it must be a singleton shared across scopes.
        services.AddSingleton<IClubMemberSyncGate, ClubMemberSyncGate>();

        // CheckGeoGuessrPlayerActivityHandler delegates work to three step classes; they
        // are not MediatR handlers, so they need explicit DI registration.
        services.AddTransient<ActivityCheckSyncStep>();
        services.AddTransient<ActivityStatusCalculator>();
        services.AddTransient<ActivityAverageXpRollupStep>();
        services.AddTransient<MissionCompletionReportStep>();

        // Shared by the weekly check and the strikes admins add; not a MediatR handler either.
        services.AddTransient<NewStrikeNotifier>();

        // The private-channel handlers share the category placement logic; it is not a MediatR handler.
        services.AddScoped<MemberPrivateChannelManager>();

        // The weekly rules name activity kinds in configuration; a typo fails start-up rather than
        // the next weekly check.
        services.AddSingleton<ActivityRulesProvider>();
        services.AddSingleton<IValidateOptions<ActivityCheckerConfiguration>, ActivityRulesOptionsValidator>();

        return services;
    }
}
