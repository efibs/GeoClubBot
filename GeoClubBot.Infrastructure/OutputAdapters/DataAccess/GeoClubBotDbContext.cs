using Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.OutputAdapters.DataAccess;

public class GeoClubBotDbContext : DbContext
{
    public GeoClubBotDbContext(DbContextOptions<GeoClubBotDbContext> options, IMediator mediator) : base(options)
    {
        _mediator = mediator;
    }

    public DbSet<Club> Clubs { get; set; }

    public DbSet<ClubMember> ClubMembers { get; set; }

    public DbSet<ClubMemberExcuse> ClubMemberExcuses { get; set; }

    public DbSet<ClubMemberStrike> ClubMemberStrikes { get; set; }

    public DbSet<ClubMemberHistoryEntry> ClubMemberHistoryEntries { get; set; }

    public DbSet<ClubChallengeLink> LatestClubChallengeLinks { get; set; }

    public DbSet<CountryChallengePost> CountryChallengePosts { get; set; }

    public DbSet<CountryChallengePointAward> CountryChallengePointAwards { get; set; }

    public DbSet<CountryChallengeLeaderboardPost> CountryChallengeLeaderboardPosts { get; set; }

    public DbSet<GeoGuessrUser> GeoGuessrUsers { get; set; }

    public DbSet<GeoGuessrAccountLinkingRequest> GeoGuessrAccountLinkingRequests { get; set; }

    public DbSet<DailyMissionReminder> DailyMissionReminders { get; set; }

    public DbSet<ClubMemberDailyActivity> ClubMemberDailyActivities { get; set; }

    public DbSet<MissionBoardAlert> MissionBoardAlerts { get; set; }

    public DbSet<MissionBoardSubscription> MissionBoardSubscriptions { get; set; }

    public DbSet<ClubMissionBoardObservation> ClubMissionBoardObservations { get; set; }

    public DbSet<MissionClaim> MissionClaims { get; set; }

    public DbSet<MemberPrivateChannelCategory> MemberPrivateChannelCategories { get; set; }

    public DbSet<ClubApplicationNotification> ClubApplicationNotifications { get; set; }

    public DbSet<AiCluePost> AiCluePosts { get; set; }

    public DbSet<AiQuizItem> AiQuizItems { get; set; }

    public DbSet<AiQuizItemQuestion> AiQuizItemQuestions { get; set; }

    public DbSet<AiQuizRound> AiQuizRounds { get; set; }

    public DbSet<AiQuizGuess> AiQuizGuesses { get; set; }

    public DbSet<AiQuizReport> AiQuizReports { get; set; }

    public DbSet<AiQuizRetiredQuestion> AiQuizRetiredQuestions { get; set; }

    public DbSet<AiQuizSeries> AiQuizSeries { get; set; }

    public DbSet<AiQuizPracticeCard> AiQuizPracticeCards { get; set; }

    public DbSet<AiRetrievalGap> AiRetrievalGaps { get; set; }

    public DbSet<ClubChatForward> ClubChatForwards { get; set; }

    public DbSet<AiDailyBudget> AiDailyBudgets { get; set; }

    public DbSet<AiConversationTurn> AiConversationTurns { get; set; }

    public DbSet<KnowledgeSource> KnowledgeSources { get; set; }

    public DbSet<AiAnswerFeedback> AiAnswerFeedbacks { get; set; }

    public DbSet<AiFeedbackTurn> AiFeedbackTurns { get; set; }

    public DbSet<ReleaseAnnouncement> ReleaseAnnouncements { get; set; }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

#if DEBUG
        optionsBuilder.EnableSensitiveDataLogging();
#endif
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetConverter>();
        base.ConfigureConventions(configurationBuilder);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(GeoClubBotDbContext).Assembly);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Dispatch domain events before saving
        var entities = ChangeTracker.Entries<BaseEntity>()
            .Where(e => e.Entity.DomainEvents.Any())
            .Select(e => e.Entity)
            .ToList();

        var domainEvents = entities
            .SelectMany(e => e.DomainEvents)
            .ToList();

        // Clear events before dispatching to prevent re-dispatch in nested SaveChangesAsync calls
        entities.ForEach(e => e.ClearDomainEvents());

        var result = await base.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Dispatch events after successful save
        foreach (var domainEvent in domainEvents)
        {
            await _mediator.Publish(domainEvent, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    private readonly IMediator _mediator;
}
