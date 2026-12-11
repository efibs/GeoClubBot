using Constants;
using Infrastructure.OutputAdapters.CountryChallenges;
using Infrastructure.OutputAdapters.DataAccess;
using Infrastructure.OutputAdapters.Repositories;
using Microsoft.EntityFrameworkCore;
using UseCases.OutputPorts.CountryChallenges;
using UseCases.OutputPorts.Repositories;

namespace GeoClubBot.DependencyInjection.Modules;

public static class PersistenceModule
{
    public static IServiceCollection AddPersistenceModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddTransient<IUnitOfWork, DbUnitOfWork>();
        services.AddMemoryCache();

        // IClubRepository is decorated with a memory-cache layer; the concrete EF impl
        // is registered separately so the decorator can resolve it as its inner instance.
        services.AddTransient<EfClubRepository>();
        services.AddTransient<IClubRepository, CachingClubRepository>();

        // Per-slice repositories are registered here so MediatR handlers can inject them
        // directly. Repositories not yet injected this way are still constructed inline by
        // DbUnitOfWork; they migrate slice by slice alongside the use-case migration.
        services.AddTransient<IStrikesRepository, EfStrikesRepository>();
        services.AddTransient<IExcusesRepository, EfExcusesRepository>();
        services.AddTransient<IClubMemberRepository, EfClubMemberRepository>();
        services.AddTransient<IMemberPrivateChannelCategoryRepository, EfMemberPrivateChannelCategoryRepository>();
        services.AddTransient<IGeoGuessrUserRepository, EfGeoGuessrUserRepository>();
        services.AddTransient<IAccountLinkingRequestRepository, EfAccountLinkingRequestRepository>();
        services.AddTransient<IClubChallengeRepository, EfClubChallengeRepository>();
        services.AddTransient<ICountryChallengeRepository, EfCountryChallengeRepository>();

        // The country challenges keep their configuration in a hand-edited file rather than the database;
        // the source re-reads it on every call.
        services.AddSingleton<ICountryChallengeConfigurationSource, JsonFileCountryChallengeConfigurationSource>();
        services.AddTransient<IDailyMissionReminderRepository, EfDailyMissionReminderRepository>();
        services.AddTransient<IClubMemberDailyActivityRepository, EfClubMemberDailyActivityRepository>();
        services.AddTransient<IMissionBoardAlertRepository, EfMissionBoardAlertRepository>();
        services.AddTransient<IMissionBoardSubscriptionRepository, EfMissionBoardSubscriptionRepository>();
        services.AddTransient<IClubMissionBoardObservationRepository, EfClubMissionBoardObservationRepository>();
        services.AddTransient<IMissionClaimRepository, EfMissionClaimRepository>();
        services.AddTransient<IClubApplicationNotificationRepository, EfClubApplicationNotificationRepository>();
        services.AddTransient<IAiCluePostRepository, EfAiCluePostRepository>();
        services.AddTransient<IAiQuizItemRepository, EfAiQuizItemRepository>();
        services.AddTransient<IAiQuizRoundRepository, EfAiQuizRoundRepository>();
        services.AddTransient<IAiQuizReportRepository, EfAiQuizReportRepository>();
        services.AddTransient<IAiQuizSeriesRepository, EfAiQuizSeriesRepository>();
        services.AddTransient<IAiQuizPracticeRepository, EfAiQuizPracticeRepository>();
        services.AddTransient<IAiRetrievalGapRepository, EfAiRetrievalGapRepository>();
        services.AddTransient<IClubChatForwardRepository, EfClubChatForwardRepository>();
        services.AddTransient<IHistoryRepository, EfHistoryRepository>();
        services.AddTransient<IAiBudgetRepository, EfAiBudgetRepository>();
        services.AddTransient<IAiConversationRepository, EfAiConversationRepository>();
        services.AddTransient<IAiFeedbackRepository, EfAiFeedbackRepository>();
        services.AddTransient<IKnowledgeSourceRepository, EfKnowledgeSourceRepository>();
        services.AddTransient<IReleaseAnnouncementRepository, EfReleaseAnnouncementRepository>();

        var connectionString = configuration.GetConnectionString(ConfigKeys.PostgresConnectionString)!;
        services.AddDbContext<GeoClubBotDbContext>(options =>
            options.UseNpgsql(connectionString));

        return services;
    }
}
