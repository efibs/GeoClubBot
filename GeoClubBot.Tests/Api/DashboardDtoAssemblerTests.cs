using Entities;
using FluentAssertions;
using GeoClubBot.DTOs.Assemblers;
using Xunit;

namespace GeoClubBot.Tests.Api;

public sealed class DashboardDtoAssemblerTests
{
    [Theory]
    [InlineData("token-1", "https://www.geoguessr.com/challenge/token-1")]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Assemble_LinksAChallengeOnlyWhenThereIsOneToPlay(string? challengeId, string? expectedUrl)
    {
        var dto = DashboardDtoAssembler.Assemble(
            club: null,
            viewerNickname: null,
            leaderboard: [],
            challenges: [new ClubChallengeResult("Easy", 1, [], challengeId)],
            streaks: []);

        dto.Challenges.Should().ContainSingle().Which.PlayUrl.Should().Be(expectedUrl);
    }
}
