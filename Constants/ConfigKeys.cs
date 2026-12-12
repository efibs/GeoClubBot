namespace Constants;

/// <summary>
/// Configuration keys that cannot use the strongly-typed options pattern:
/// connection-string names (resolved via <c>IConfiguration.GetConnectionString</c>), cron schedule
/// keys read by the <c>ConfiguredCronJobAttribute</c> (attributes require compile-time constants),
/// and the <c>SQL:Migrate</c> flag read once at start-up before the host is built.
/// Everything else is bound to an options class in the Configuration project.
/// </summary>
public static class ConfigKeys
{
    public const string PostgresConnectionString = "PostgreSQL";
    public const string QDrantConnectionString = "QDrant";

    public const string GeoGuessrClubSyncScheduleConfigurationKey = "GeoGuessr:SyncSchedule";

    public const string ActivityCheckerCronScheduleConfigurationKey = "ActivityChecker:Schedule";

    public const string ActivityCheckerTimeZoneConfigurationKey = "ActivityChecker:TimeZone";

    public const string ClubLevelCheckerCronScheduleConfigurationKey = "ClubLevelChecker:Schedule";

    public const string DailyChallengesCronScheduleConfigurationKey = "DailyChallenges:Schedule";

    public const string CountryChallengesCronScheduleConfigurationKey = "CountryChallenges:Schedule";

    public const string CountryChallengesTimeZoneConfigurationKey = "CountryChallenges:TimeZone";

    public const string DailyMissionReminderCronScheduleConfigurationKey = "DailyMissionReminder:Schedule";

    public const string DailyActivitySnapshotCronScheduleConfigurationKey = "DailyActivitySnapshot:Schedule";

    public const string MissionBoardAlertsCronScheduleConfigurationKey = "MissionBoardAlerts:Schedule";

    public const string MissionBoardNotificationsCronScheduleConfigurationKey = "MissionBoardNotifications:Schedule";

    public const string MissionClaimTrackingCronScheduleConfigurationKey = "MissionClaimTracking:Schedule";

    public const string ClubApplicationNotificationsCronScheduleConfigurationKey = "ClubApplicationNotifications:Schedule";

    public const string ReleaseNotesCronScheduleConfigurationKey = "ReleaseNotes:Schedule";

    public const string AccountLinkingExpiryCronScheduleConfigurationKey = "GeoGuessrAccountLinking:ExpirySchedule";

    public const string MemberPrivateChannelArchiveCleanupCronScheduleConfigurationKey = "MemberPrivateChannels:ArchiveCleanupSchedule";

    public const string AiModelCatalogRefreshCronScheduleConfigurationKey = "AI:ModelCatalogRefreshSchedule";

    public const string AiConversationCleanupCronScheduleConfigurationKey = "AI:ConversationCleanupSchedule";

    public const string AiCatalogSyncCronScheduleConfigurationKey = "AI:CatalogSyncSchedule";

    public const string AiIngestionCronScheduleConfigurationKey = "AI:IngestionSchedule";

    public const string AiIngestionRetryCronScheduleConfigurationKey = "AI:IngestionRetrySchedule";

    public const string AiCaptionCronScheduleConfigurationKey = "AI:CaptionSchedule";

    public const string AiQuizRatingCronScheduleConfigurationKey = "AI:QuizRatingSchedule";

    public const string AiQuizRevealCronScheduleConfigurationKey = "AI:QuizRevealSchedule";
    public const string AiQuizSeriesCronScheduleConfigurationKey = "AI:QuizSeriesSchedule";
    public const string AiQuizDailyCronScheduleConfigurationKey = "AI:QuizDailySchedule";
    public const string AiQuizDailyTimeZoneConfigurationKey = "AI:QuizDailyTimeZone";

    public const string AiClueOfTheDayCronScheduleConfigurationKey = "AI:ClueOfTheDaySchedule";

    public const string AiClueOfTheDayTimeZoneConfigurationKey = "AI:ClueOfTheDayTimeZone";

    public const string AiKnowledgeGapsCronScheduleConfigurationKey = "AI:KnowledgeGapsSchedule";

    public const string SqlMigrateConfigurationKey = "SQL:Migrate";
}
