using Configuration;
using Microsoft.Extensions.Options;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.Strikes;

/// <summary>What a member may see about themselves: their active strikes and their excuses (#635).</summary>
public sealed record GetMemberStrikesAndExcusesQuery(string UserId) : IQuery<MemberStrikesAndExcuses>;

/// <param name="MaxNumStrikes">How many strikes the member's club allows; the general limit for someone in no club.</param>
/// <param name="ActiveStrikes">Strikes neither revoked nor expired, the next to expire first.</param>
/// <param name="Excuses">Current and upcoming excuses, the earliest first.</param>
public sealed record MemberStrikesAndExcuses(
    int MaxNumStrikes,
    IReadOnlyList<ActiveStrike> ActiveStrikes,
    IReadOnlyList<TimeRange> Excuses);

public sealed record ActiveStrike(DateTimeOffset GivenAt, DateTimeOffset ExpiresAt);

public sealed class GetMemberStrikesAndExcusesHandler(
    IClubMemberRepository clubMembers,
    IStrikesRepository strikes,
    IExcusesRepository excuses,
    IOptions<GeoGuessrConfiguration> geoGuessrConfig,
    IOptions<ActivityCheckerConfiguration> activityCheckerConfig,
    TimeProvider timeProvider)
    : MediatR.IRequestHandler<GetMemberStrikesAndExcusesQuery, MemberStrikesAndExcuses>
{
    public async Task<MemberStrikesAndExcuses> Handle(
        GetMemberStrikesAndExcusesQuery request, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var defaults = activityCheckerConfig.Value;
        var decay = defaults.StrikeDecayTimeSpan;

        var member = await clubMembers
            .ReadClubMemberByUserIdAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);
        var club = geoGuessrConfig.Value.Clubs.FirstOrDefault(c => c.ClubId == member?.ClubId);

        var memberStrikes = await strikes
            .ReadStrikesByMemberUserIdAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);
        var memberExcuses = await excuses
            .ReadExcusesByMemberUserIdAsync(request.UserId, cancellationToken)
            .ConfigureAwait(false);

        return new MemberStrikesAndExcuses(
            club?.GetMaxNumStrikes(defaults) ?? defaults.MaxNumStrikes,
            [
                // Expired strikes stay stored until the next weekly check deletes them.
                .. memberStrikes
                    .Where(s => s.IsActive && !s.IsExpired(now, decay))
                    .OrderBy(s => s.Timestamp)
                    .Select(s => new ActiveStrike(s.Timestamp, s.Timestamp + decay))
            ],
            [
                .. memberExcuses
                    .Where(e => e.To >= now)
                    .OrderBy(e => e.From)
                    .Select(e => new TimeRange(e.From, e.To))
            ]);
    }
}
