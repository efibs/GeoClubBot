using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Configuration;

public static class DependencyInjectionExtensions
{
    public static void AddClubBotOptions(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<DiscordConfiguration>()
            .Bind(config.GetSection(DiscordConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ClubLevelCheckerConfiguration>()
            .Bind(config.GetSection(ClubLevelCheckerConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ActivityCheckerConfiguration>()
            .Bind(config.GetSection(ActivityCheckerConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ActivityRewardConfiguration>()
            .Bind(config.GetSection(ActivityRewardConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DailyChallengesConfiguration>()
            .Bind(config.GetSection(DailyChallengesConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<CountryChallengesConfiguration>()
            .Bind(config.GetSection(CountryChallengesConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ClubXpConfiguration>()
            .Bind(config.GetSection(ClubXpConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DailyMissionReminderConfiguration>()
            .Bind(config.GetSection(DailyMissionReminderConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DailyActivitySnapshotConfiguration>()
            .Bind(config.GetSection(DailyActivitySnapshotConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MissionBoardConfiguration>()
            .Bind(config.GetSection(MissionBoardConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MissionBoardAlertsConfiguration>()
            .Bind(config.GetSection(MissionBoardAlertsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MissionBoardNotificationsConfiguration>()
            .Bind(config.GetSection(MissionBoardNotificationsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MissionClaimTrackingConfiguration>()
            .Bind(config.GetSection(MissionClaimTrackingConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<GeoGuessrSocketConfiguration>()
            .Bind(config.GetSection(GeoGuessrSocketConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ClubApplicationNotificationsConfiguration>()
            .Bind(config.GetSection(ClubApplicationNotificationsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ClubChatForwardingConfiguration>()
            .Bind(config.GetSection(ClubChatForwardingConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ReleaseNotesConfiguration>()
            .Bind(config.GetSection(ReleaseNotesConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SwapSuggestionsConfiguration>()
            .Bind(config.GetSection(SwapSuggestionsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ActivityViewsConfiguration>()
            .Bind(config.GetSection(ActivityViewsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<GeoGuessrConfiguration>()
            .Bind(config.GetSection(GeoGuessrConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Validated against GeoGuessr:Clubs, which data annotations cannot see.
        services.AddOptions<WebsiteConfiguration>()
            .Bind(config.GetSection(WebsiteConfiguration.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WebsiteConfiguration>, WebsiteConfigurationValidator>();

        services.AddOptions<GeoGuessrAccountLinkingConfiguration>()
            .Bind(config.GetSection(GeoGuessrAccountLinkingConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<MemberPrivateChannelsConfiguration>()
            .Bind(config.GetSection(MemberPrivateChannelsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<RandomDrawsConfiguration>()
            .Bind(config.GetSection(RandomDrawsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SelfRolesConfiguration>()
            .Bind(config.GetSection(SelfRolesConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // The Discord Activity OAuth client is optional (gated by the Enabled flag), so the
        // credentials are not checked — dev/test hosts boot without a client secret. The guides are.
        services.AddSingleton<IValidateOptions<DiscordActivityConfiguration>, DiscordActivityConfigurationValidator>();
        services.AddOptions<DiscordActivityConfiguration>()
            .Bind(config.GetSection(DiscordActivityConfiguration.SectionName))
            .ValidateOnStart();

        // AI features are optional (gated by the Active flag), so the section is bound without
        // start-up validation — the values are only required when the AI services are registered.
        services.AddOptions<AiConfiguration>()
            .Bind(config.GetSection(AiConfiguration.SectionName));

        services.AddOptions<AiConversationConfiguration>()
            .Bind(config.GetSection(AiConversationConfiguration.SectionName));

        services.AddOptions<AiFeedbackConfiguration>()
            .Bind(config.GetSection(AiFeedbackConfiguration.SectionName));

        services.AddOptions<AiIngestionConfiguration>()
            .Bind(config.GetSection(AiIngestionConfiguration.SectionName));

        services.AddOptions<AiImageRelayConfiguration>()
            .Bind(config.GetSection(AiImageRelayConfiguration.SectionName));

        // Validated at start-up although the feature is optional: every value has a working default, so
        // one out of range is a typo worth failing on whether or not the feature is on.
        services.AddOptions<AiCaptionsConfiguration>()
            .Bind(config.GetSection(AiCaptionsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiKnowledgeGapsConfiguration>()
            .Bind(config.GetSection(AiKnowledgeGapsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiRoundReviewConfiguration>()
            .Bind(config.GetSection(AiRoundReviewConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiClueOfTheDayConfiguration>()
            .Bind(config.GetSection(AiClueOfTheDayConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiQuizConfiguration>()
            .Bind(config.GetSection(AiQuizConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<AiProgressConfiguration>()
            .Bind(config.GetSection(AiProgressConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Validated at start-up although the feature is optional: every value has a working default, so
        // one out of range is a typo worth failing on whether or not the feature is on.
        services.AddOptions<AiRetrievalConfiguration>()
            .Bind(config.GetSection(AiRetrievalConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Validated for the same reason: every value has a working default.
        services.AddOptions<AiToolsConfiguration>()
            .Bind(config.GetSection(AiToolsConfiguration.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Discord channel logging is optional (gated by ChannelId), so the section is bound
        // without start-up validation — absent the section the sink simply stays disabled.
        services.AddOptions<DiscordLoggingConfiguration>()
            .Bind(config.GetSection(DiscordLoggingConfiguration.SectionName));
    }
}
