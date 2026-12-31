using Configuration;
using Entities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using UseCases.OutputPorts.AI;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Releases;
using UseCases.OutputPorts.Repositories;
using UseCases.UseCases.ReleaseNotes;
using Utilities;

namespace GeoClubBot.Tests.Application.UseCases.ReleaseNotes;

/// <summary>
/// The release notes' use cases (#573) over an in-memory repository, with GitHub, Discord and the chat model
/// substituted. Every adapter succeeds unless a test says otherwise.
/// </summary>
internal sealed class ReleaseNotesHarness
{
    public const ulong Admin = 42;
    public const ulong DraftChannel = 1001;
    public const ulong MembersChannel = 1002;
    public const string Model = "notes/free";

    public const string GoodReply = """
        INTRO: This update brings random draws for game nights!
        NEW:
        - /random country draws a country.
        IMPROVED:
        - none
        FIXED:
        - Commands now tell you why they failed.
        BEHIND THE SCENES:
        - Updated dependencies.
        """;

    private ulong _nextMessageId = 5000;

    public ReleaseNotesHarness()
    {
        History.ReadTagsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<IReadOnlyList<string>>.Success(["0.25.0", "0.26.0", "0.26.1", "0.26.2", "0.27.0-rc.1", "dev"])));
        History.ReadChangesAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<IReadOnlyList<ReleaseChange>>.Success(
            [
                new ReleaseChange(570, "Tell members why a command failed (#568)", "Closes #568.", "efibs", false, [], []),
                new ReleaseChange(563, "Bump Quartz from 4.8.1 to 4.9.2", null, "dependabot[bot]", true, ["dependencies"], [])
            ])));

        Features.Read().Returns(new BotFeatureOverview([new BotCommandSummary("random country", false)], []));

        Messages.PostDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<ulong?>(++_nextMessageId));
        Messages.UpdateDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(DraftMessageUpdate.Updated));
        Messages.PublishAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<ulong?>(9000));

        Permissions.IsAdministratorOrHasAnyRoleAsync(Admin, Arg.Any<IReadOnlyCollection<ulong>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        Budget.TryReserveRequestsAsync(Arg.Any<DateOnly>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        Catalog.ReadChainAsync(Arg.Any<ChatModelRequirements>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<string>>(
                [.. Models.Where(model => call.Arg<ChatModelRequirements>().ExcludedModelIds?.Contains(model) != true).Take(ChainLength)]));
        Replies(GoodReply);

        BuildInfo.Version.Returns("0.26.2");
    }

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero));

    public InMemoryReleaseAnnouncements Repository { get; } = new();

    public IUnitOfWork UnitOfWork { get; } = Substitute.For<IUnitOfWork>();

    public IReleaseHistoryReader History { get; } = Substitute.For<IReleaseHistoryReader>();

    public IBotFeatureDirectory Features { get; } = Substitute.For<IBotFeatureDirectory>();

    public IReleaseNotesMessages Messages { get; } = Substitute.For<IReleaseNotesMessages>();

    public IDiscordMemberPermissionAccess Permissions { get; } = Substitute.For<IDiscordMemberPermissionAccess>();

    public IBotBuildInfo BuildInfo { get; } = Substitute.For<IBotBuildInfo>();

    public IChatModelClient Chat { get; } = Substitute.For<IChatModelClient>();

    public IChatModelCatalog Catalog { get; } = Substitute.For<IChatModelCatalog>();

    public IAiBudgetRepository Budget { get; } = Substitute.For<IAiBudgetRepository>();

    public ReleaseNotesConfiguration Settings { get; } = new()
    {
        Enabled = true,
        Schedule = "0 0/30 * ? * * *",
        ChannelId = MembersChannel,
        DraftChannelId = DraftChannel,
        PlainDraftAfterHours = 24
    };

    /// <summary>The models the catalog ranks, best first; a chain names the first <see cref="ChainLength"/> not excluded.</summary>
    public List<string> Models { get; } = [Model];

    public int ChainLength { get; set; } = 1;

    public AiConfiguration Ai { get; } = new() { Active = true };

    /// <summary>The chat model answers with these replies, one per request, the last one repeated.</summary>
    public void Replies(params string[] replies)
    {
        var queue = new Queue<string>(replies);
        var last = replies[^1];
        Chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(Result<AiChatResponse>.Success(
                new AiChatResponse(queue.Count > 0 ? queue.Dequeue() : last, Model, new AiTokenUsage(1000, 200)))));
    }

    /// <summary>Each request is answered by what its first model does.</summary>
    public void Answers(Func<string, Result<AiChatResponse>> byModel) =>
        Chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(byModel(call.Arg<AiChatRequest>().ModelChain[0])));

    /// <summary>The first model of every request made, in order.</summary>
    public IReadOnlyList<string> Asked =>
        [.. Chat.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<AiChatRequest>().Select(request => request.ModelChain[0])];

    public static Result<AiChatResponse> Reply(string model, string text = GoodReply) =>
        new AiChatResponse(text, model, new AiTokenUsage(1000, 200));

    public static Result<AiChatResponse> TimedOut() => Error.Unexpected(ChatErrorCodes.TimedOut, "stalled");

    /// <summary>The chat model fails every request.</summary>
    public void ChatFails() =>
        Chat.CompleteAsync(Arg.Any<AiChatRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<AiChatResponse>.Failure(Error.Unexpected(ChatErrorCodes.RequestFailed, "upstream 502"))));

    public ReleaseNotesWriter Writer() =>
        new(Chat, Catalog, Budget, Options.Create(Ai), Options.Create(Settings), Clock, NullLogger<ReleaseNotesWriter>.Instance);

    public ReleaseNotesDrafting Drafting() =>
        new(History, Features, Writer(), Messages, UnitOfWork, Options.Create(Settings), Options.Create(Ai), Clock,
            NullLogger<ReleaseNotesDrafting>.Instance);

    public ReleaseNotesAccess Access() => new(Permissions, Options.Create(Settings));

    public PrepareReleaseNotesHandler Prepare() =>
        new(BuildInfo, Repository, UnitOfWork, Drafting(), Options.Create(Settings), Clock, NullLogger<PrepareReleaseNotesHandler>.Instance);

    public DraftReleaseNotesHandler Draft() =>
        new(Access(), BuildInfo, Repository, UnitOfWork, Drafting(), Clock, NullLogger<DraftReleaseNotesHandler>.Instance);

    public PublishReleaseNotesHandler Publish() =>
        new(Access(), Repository, Messages, UnitOfWork, Options.Create(Settings), Clock, NullLogger<PublishReleaseNotesHandler>.Instance);

    public DiscardReleaseNotesHandler Discard() =>
        new(Access(), Repository, Messages, UnitOfWork, Clock, NullLogger<DiscardReleaseNotesHandler>.Instance);

    public EditReleaseNotesHandler Edit() => new(Access(), Repository, Drafting(), UnitOfWork);

    public RegenerateReleaseNotesHandler Regenerate() => new(Access(), Repository, Drafting());

    public ReadReleaseNotesTextHandler ReadText() => new(Access(), Repository);

    /// <summary>Notes as the repository would hold them, already decided or waiting.</summary>
    public ReleaseAnnouncement Stored(string from, string to, ReleaseAnnouncementStatus status, DateTimeOffset? createdAt = null)
    {
        var notes = ReleaseAnnouncement.Create(from, to, requestedByAdmin: false, createdAt ?? Clock.GetUtcNow().AddDays(-30));
        if (status != ReleaseAnnouncementStatus.Waiting)
        {
            notes.Draft("Old notes.", ReleaseNotesAuthor.Ai, Model, notes.CreatedAt);
            notes.AttachDraftMessage(DraftChannel, 777);
        }

        switch (status)
        {
            case ReleaseAnnouncementStatus.Published:
                notes.Publish(MembersChannel, 888, Admin, notes.CreatedAt);
                break;
            case ReleaseAnnouncementStatus.Discarded:
                notes.Discard(Admin, notes.CreatedAt);
                break;
            case ReleaseAnnouncementStatus.Replaced:
                notes.ReplaceBy("9.9.9", notes.CreatedAt);
                break;
        }

        Repository.Add(notes);
        return notes;
    }
}

/// <summary>The repository over a list; ids are given on add, as the database would on save.</summary>
internal sealed class InMemoryReleaseAnnouncements : IReleaseAnnouncementRepository
{
    private int _nextId = 1;

    public List<ReleaseAnnouncement> All { get; } = [];

    public Task<List<ReleaseAnnouncement>> ReadAllAsync(CancellationToken cancellationToken = default) => Task.FromResult(All.ToList());

    public Task<ReleaseAnnouncement?> ReadByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(All.FirstOrDefault(notes => notes.Id == id));

    public void Add(ReleaseAnnouncement announcement)
    {
        typeof(ReleaseAnnouncement).GetProperty(nameof(ReleaseAnnouncement.Id))!.SetValue(announcement, _nextId++);
        All.Add(announcement);
    }
}
