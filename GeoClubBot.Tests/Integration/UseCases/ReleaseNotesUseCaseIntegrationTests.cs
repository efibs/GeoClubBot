using Entities;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using UseCases.OutputPorts.Discord;
using UseCases.OutputPorts.Releases;
using UseCases.UseCases.ReleaseNotes;
using Utilities;
using Xunit;

namespace GeoClubBot.Tests.Integration.UseCases;

/// <summary>
/// Release notes through the real MediatR pipeline and database (#573): drafted on the first run of a version,
/// stored with their message, published by an admin, and never drafted again for that version.
/// </summary>
[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReleaseNotesUseCaseIntegrationTests(PostgresFixture fixture)
{
    private const ulong Admin = 4242;

    [Fact]
    public async Task Notes_are_drafted_once_published_and_then_left_alone()
    {
        // The table holds the whole bot's notes, so this test owns it rather than namespacing rows.
        await using (var db = fixture.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "ReleaseAnnouncements" """);
        }

        using var host = new MediatorTestHost(fixture.ConnectionString, configurationValues: new Dictionary<string, string?>
        {
            ["ReleaseNotes:Enabled"] = "true",
            ["ReleaseNotes:Schedule"] = "0 0/30 * ? * * *",
            ["ReleaseNotes:ChannelId"] = "1002",
            ["ReleaseNotes:DraftChannelId"] = "1001",
            ["AI:Active"] = "false"
        });
        host.Mock<IBotBuildInfo>().Version.Returns("0.26.2");
        host.Mock<IReleaseHistoryReader>().ReadTagsAsync(Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<string>>.Success(["0.26.1", "0.26.2"]));
        host.Mock<IReleaseHistoryReader>().ReadChangesAsync("0.26.1", "0.26.2", Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<ReleaseChange>>.Success(
                [new ReleaseChange(570, "Tell members why a command failed (#568)", null, "efibs", false, [], [])]));
        host.Mock<IReleaseNotesMessages>().PostDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(8001UL);
        host.Mock<IReleaseNotesMessages>().PublishAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(9001UL);
        host.Mock<IReleaseNotesMessages>().UpdateDraftAsync(Arg.Any<ReleaseAnnouncement>(), Arg.Any<CancellationToken>())
            .Returns(DraftMessageUpdate.Updated);
        host.Mock<IDiscordMemberPermissionAccess>()
            .IsAdministratorOrHasAnyRoleAsync(Admin, Arg.Any<IReadOnlyCollection<ulong>>(), Arg.Any<CancellationToken>())
            .Returns(true);

        await host.SendAsync(new PrepareReleaseNotesCommand());
        var drafted = await ReadAsync();
        drafted.Should().BeEquivalentTo(new
        {
            FromVersion = "0.26.1",
            ToVersion = "0.26.2",
            Status = ReleaseAnnouncementStatus.Drafted,
            WrittenBy = ReleaseNotesAuthor.TitleList,
            LastError = "the AI is turned off",
            DraftChannelId = (ulong?)1001,
            DraftMessageId = (ulong?)8001
        });
        drafted.Text.Should().Contain("- Tell members why a command failed");

        var published = await host.SendAsync(new PublishReleaseNotesCommand(drafted.Id, Admin));
        published.Value.Should().Be(new ReleaseNotesPublished(1002, 9001));

        await host.SendAsync(new PrepareReleaseNotesCommand());
        var after = await ReadAsync();
        after.Status.Should().Be(ReleaseAnnouncementStatus.Published);
        after.PublishedMessageId.Should().Be(9001);
        after.DecidedByDiscordUserId.Should().Be(Admin);
        await host.Mock<IReleaseNotesMessages>().ReceivedWithAnyArgs(1).PostDraftAsync(default!, default);
    }

    [Fact]
    public async Task The_models_that_failed_are_stored_with_the_notes()
    {
        await using (var db = fixture.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync("""DELETE FROM "ReleaseAnnouncements" """);
            var notes = ReleaseAnnouncement.Create("0.28.1", "0.29.0", requestedByAdmin: false, DateTimeOffset.UtcNow);
            notes.RememberFailedModels(["a/model"]);
            db.ReleaseAnnouncements.Add(notes);
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateDbContext())
        {
            var notes = await db.ReleaseAnnouncements.SingleAsync();
            notes.RememberFailedModels([.. notes.FailedModels, "b/model"]);
            await db.SaveChangesAsync();
        }

        (await ReadAsync()).FailedModels.Should().Equal("a/model", "b/model");
    }

    private async Task<ReleaseAnnouncement> ReadAsync()
    {
        await using var db = fixture.CreateDbContext();
        return await db.ReleaseAnnouncements.AsNoTracking().SingleAsync();
    }
}
