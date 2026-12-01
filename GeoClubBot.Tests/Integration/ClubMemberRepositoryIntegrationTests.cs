using Entities;
using FluentAssertions;
using Infrastructure.OutputAdapters.DataAccess;
using Infrastructure.OutputAdapters.Repositories;
using Xunit;

namespace GeoClubBot.Tests.Integration;

[Collection(PostgresCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ClubMemberRepositoryIntegrationTests(PostgresFixture fixture)
{
    private static string NewUserId() => Guid.NewGuid().ToString("N")[..24];

    [Fact]
    public async Task ReadAllMemberNamesAsync_KeepsMembersWhoShareANickname_ApartByUserId()
    {
        // Nicknames are not unique (#139): both members must be offered, each with its own id.
        var clubId = Guid.NewGuid();
        var nickname = $"nick-{Guid.NewGuid():N}"[..30];
        var first = NewUserId();
        var second = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            foreach (var userId in new[] { first, second })
            {
                var user = GeoGuessrUser.Create(userId, nickname);
                seed.Add(user);
                seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-1)));
            }

            await seed.SaveChangesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var names = await new EfClubMemberRepository(read).ReadAllMemberNamesAsync();

        names.Where(n => n.Nickname == nickname).Select(n => n.UserId)
            .Should().BeEquivalentTo([first, second]);
    }

    [Fact]
    public async Task ReadClubMemberByUserIdAsync_FindsMember_AndEagerLoadsUser()
    {
        var clubId = Guid.NewGuid();
        var nickname = $"nick-{Guid.NewGuid():N}"[..30];
        var userId = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(userId, nickname);
            seed.Add(user);
            seed.Add(ClubMember.Create(user, clubId, xp: 42, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2)));
            await seed.SaveChangesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var repo = new EfClubMemberRepository(read);

        var member = await repo.ReadClubMemberByUserIdAsync(userId);

        member.Should().NotBeNull();
        member!.UserId.Should().Be(userId);
        member.Xp.Should().Be(42);
        member.User.Nickname.Should().Be(nickname);
    }

    [Fact]
    public async Task ReadClubMemberByUserIdAsync_ReturnsNull_WhenMissing()
    {
        await using var read = fixture.CreateDbContext();
        var repo = new EfClubMemberRepository(read);

        var member = await repo.ReadClubMemberByUserIdAsync(NewUserId());

        member.Should().BeNull();
    }

    [Fact]
    public async Task ReadClubMembersByClubIdAsync_ReturnsOnlyMembersOfThatClub()
    {
        var clubId = Guid.NewGuid();
        var otherClubId = Guid.NewGuid();
        var inClub1 = NewUserId();
        var inClub2 = NewUserId();
        var inOtherClub = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            seed.Add(Club.Create(otherClubId, $"other-{otherClubId:N}", 1));

            foreach (var (userId, club) in new[] { (inClub1, clubId), (inClub2, clubId), (inOtherClub, otherClubId) })
            {
                var user = GeoGuessrUser.Create(userId, $"nick-{userId}");
                seed.Add(user);
                seed.Add(ClubMember.Create(user, club, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2)));
            }

            await seed.SaveChangesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var repo = new EfClubMemberRepository(read);

        var members = await repo.ReadClubMembersByClubIdAsync(clubId);

        members.Select(m => m.UserId).Should().BeEquivalentTo([inClub1, inClub2]);
    }

    [Fact]
    public async Task DeleteClubMembersWithoutHistoryAndStrikesAsync_KeepsMembersWithHistoryOrStrikes()
    {
        var clubId = Guid.NewGuid();
        var orphan = NewUserId();
        var hasHistory = NewUserId();
        var hasStrike = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));

            foreach (var userId in new[] { orphan, hasHistory, hasStrike })
            {
                var user = GeoGuessrUser.Create(userId, $"nick-{userId}");
                seed.Add(user);
                seed.Add(ClubMember.Create(user, clubId, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2)));
            }

            seed.Add(ClubMemberHistoryEntry.Create(hasHistory, clubId, xp: 100, DateTimeOffset.UtcNow.AddDays(-1)));
            seed.Add(ClubMemberStrike.Create(hasStrike, DateTimeOffset.UtcNow.AddDays(-1)));

            await seed.SaveChangesAsync();
        }

        await using (var act = fixture.CreateDbContext())
        {
            await new EfClubMemberRepository(act).DeleteClubMembersWithoutHistoryAndStrikesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var repo = new EfClubMemberRepository(read);
        (await repo.ReadClubMemberByUserIdAsync(orphan)).Should().BeNull("it has neither history nor strikes");
        (await repo.ReadClubMemberByUserIdAsync(hasHistory)).Should().NotBeNull();
        (await repo.ReadClubMemberByUserIdAsync(hasStrike)).Should().NotBeNull();
    }

    [Fact]
    public async Task DeleteClubMembersWithoutHistoryAndStrikesAsync_KeepsMembersStillHoldingAPrivateChannel()
    {
        var clubId = Guid.NewGuid();
        var hasChannel = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            var user = GeoGuessrUser.Create(hasChannel, $"nick-{hasChannel}");
            seed.Add(user);
            var member = ClubMember.Create(user, clubId: null, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2));
            member.SetPrivateTextChannelId(4242UL);
            member.ArchivePrivateTextChannel(DateTimeOffset.UtcNow.AddDays(-5));
            seed.Add(member);
            await seed.SaveChangesAsync();
        }

        await using (var act = fixture.CreateDbContext())
        {
            await new EfClubMemberRepository(act).DeleteClubMembersWithoutHistoryAndStrikesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var kept = await new EfClubMemberRepository(read).ReadClubMemberByUserIdAsync(hasChannel);
        kept.Should().NotBeNull("deleting the row would strand the archived Discord channel");
        kept!.PrivateTextChannelId.Should().Be(4242UL);
    }

    [Fact]
    public async Task ReadMembersWithExpiredArchivedPrivateChannelsAsync_OnlyReturnsExpiredArchivesNobodyWillRestore()
    {
        var clubId = Guid.NewGuid();
        var expired = NewUserId();
        var fresh = NewUserId();
        var backInAClub = NewUserId();
        var unlinkedInAClub = NewUserId();
        var neverArchived = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            AddArchivedMember(seed, expired, null, 1UL, DateTimeOffset.UtcNow.AddDays(-40));
            AddArchivedMember(seed, fresh, null, 2UL, DateTimeOffset.UtcNow.AddDays(-2));
            AddArchivedMember(seed, backInAClub, clubId, 3UL, DateTimeOffset.UtcNow.AddDays(-40));
            AddArchivedMember(seed, unlinkedInAClub, clubId, 5UL, DateTimeOffset.UtcNow.AddDays(-40), linked: false);
            AddArchivedMember(seed, neverArchived, null, 4UL, null);

            await seed.SaveChangesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var due = await new EfClubMemberRepository(read)
            .ReadMembersWithExpiredArchivedPrivateChannelsAsync(DateTimeOffset.UtcNow.AddDays(-30));

        // An unlinked member keeps their club, but their channel is only restored once they link again (#544).
        due.Select(m => m.UserId).Should().Contain([expired, unlinkedInAClub]);
        due.Select(m => m.UserId).Should().NotContain([fresh, backInAClub, neverArchived]);
    }

    [Fact]
    public async Task ReadMembersWithArchivedPrivateChannelsOldestFirstAsync_IncludesUnlinkedMembersStillInAClub()
    {
        var clubId = Guid.NewGuid();
        var unlinkedInAClub = NewUserId();
        var clubless = NewUserId();
        var backInAClub = NewUserId();

        await using (var seed = fixture.CreateDbContext())
        {
            seed.Add(Club.Create(clubId, $"club-{clubId:N}", 1));
            AddArchivedMember(seed, unlinkedInAClub, clubId, 11UL, DateTimeOffset.UtcNow.AddYears(-50), linked: false);
            AddArchivedMember(seed, clubless, null, 12UL, DateTimeOffset.UtcNow.AddYears(-49));
            AddArchivedMember(seed, backInAClub, clubId, 13UL, DateTimeOffset.UtcNow.AddYears(-51));

            await seed.SaveChangesAsync();
        }

        await using var read = fixture.CreateDbContext();
        var ids = (await new EfClubMemberRepository(read).ReadMembersWithArchivedPrivateChannelsOldestFirstAsync())
            .Select(m => m.UserId)
            .ToList();

        ids.Should().NotContain(backInAClub);
        ids.IndexOf(unlinkedInAClub).Should().BeGreaterThanOrEqualTo(0).And.BeLessThan(ids.IndexOf(clubless));
    }

    private static void AddArchivedMember(GeoClubBotDbContext seed, string userId, Guid? club, ulong channelId,
        DateTimeOffset? archivedAt, bool linked = true)
    {
        var user = GeoGuessrUser.Create(userId, $"nick-{userId}", linked ? (ulong)Random.Shared.NextInt64(1, long.MaxValue) : null);
        seed.Add(user);
        var member = ClubMember.Create(user, club, xp: 0, joinedAt: DateTimeOffset.UtcNow.AddMonths(-2));
        member.SetPrivateTextChannelId(channelId);
        if (archivedAt is not null)
        {
            member.ArchivePrivateTextChannel(archivedAt.Value);
        }

        seed.Add(member);
    }
}
