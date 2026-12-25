using Discord;
using Entities;
using GeoClubBot.Discord.Services;

namespace GeoClubBot.Discord.InputAdapters.Interactions.Activity;

/// <summary>
/// The replies of the strike and excuse commands (#649): plain words, dates as Discord timestamps, never an id.
/// </summary>
internal static class StrikeAndExcuseMessages
{
    public const string PickAStrike = "I don't know that strike. Please pick one of the suggested strikes.";

    public const string PickAnExcuse = "I don't know that excuse. Please pick one of the suggested excuses.";

    public static string LastCheck(DateTimeOffset? lastCheck) => lastCheck is { } at
        ? $"The last weekly check ran {TimestampTag.FormatFromDateTimeOffset(at, TimestampTagStyles.LongDateTime)} ({Relative(at)})."
        : "There has not been a weekly check yet.";

    public static string StrikeAdded(string nickname, DateTimeOffset date, TimeSpan decay, DateTimeOffset now) =>
        $"Strike added: {Name(nickname)} has a strike from {Day(date)} ({Expiry(date, decay, now)}).";

    public static string StrikeRevoked(ClubMemberStrike strike) =>
        $"Strike revoked: the strike of {NameOf(strike.ClubMember)} from {Day(strike.Timestamp)} no longer counts.";

    public const string NoStrikesToRevoke = "There were no active strikes to revoke.";

    /// <summary>The title of the form that asks before every strike is revoked; Discord allows 45 characters.</summary>
    public static string RevokeAllTitle(int count) =>
        count == 1 ? "Revoke the only active strike?" : $"Revoke all {count} active strikes?";

    public static string StrikeUnrevoked(ClubMemberStrike strike, TimeSpan decay, DateTimeOffset now) =>
        $"Strike restored: the strike of {NameOf(strike.ClubMember)} from {Day(strike.Timestamp)} is no longer revoked " +
        $"({Expiry(strike.Timestamp, decay, now)}).";

    public static string NoStrikes(string nickname) => $"{Name(nickname)} has no strikes.";

    public static ListSection MemberStrikes(
        string nickname, IReadOnlyCollection<ClubMemberStrike> strikes, TimeSpan decay, DateTimeOffset now) => new(
        $"Strikes of {Name(nickname)} ({strikes.Count(s => s.IsActive && !s.IsExpired(now, decay))} active):",
        [.. strikes.OrderBy(s => s.Timestamp).Select(s => $"- {DescribeStrike(s, decay, now)}")]);

    public static ListSection AllStrikes(
        IEnumerable<ClubMemberStrike> strikes, TimeSpan decay, DateTimeOffset now) => new(
        "All strikes:",
        [.. strikes
            .OrderBy(s => s.ClubMember?.User?.Nickname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Timestamp)
            .Select(s => $"- {NameOf(s.ClubMember)}: {DescribeStrike(s, decay, now)}")]);

    public static ListSection RelevantStrikes(IEnumerable<ClubMemberRelevantStrike> strikes) => new(
        "Members with strikes that still count:",
        [.. strikes
            .OrderByDescending(s => s.NumActiveStrikes)
            .ThenBy(s => s.MemberNickname, StringComparer.OrdinalIgnoreCase)
            .Select(s => $"- {Name(s.MemberNickname)}: {s.NumActiveStrikes} {(s.NumActiveStrikes == 1 ? "strike" : "strikes")}")]);

    public static string ExcuseAdded(string nickname, DateTimeOffset from, DateTimeOffset to) =>
        $"Excuse added: {Name(nickname)} is excused {Period(from, to)}.";

    public static string ExcuseUpdated(ClubMemberExcuse excuse) =>
        $"Excuse changed: {NameOf(excuse.ClubMember)} is now excused {Period(excuse.From, excuse.To)}.";

    public static string RemoveExcuseQuestion(ClubMemberExcuse excuse) =>
        $"Remove the excuse of {NameOf(excuse.ClubMember)}, {Period(excuse.From, excuse.To)}? This can't be undone.";

    public static string ExcuseRemoved(ClubMemberExcuse excuse) =>
        $"Excuse removed: {NameOf(excuse.ClubMember)} is no longer excused {Period(excuse.From, excuse.To)}.";

    public static string NoExcuses(string nickname) => $"{Name(nickname)} has no excuses.";

    public static ListSection MemberExcuses(
        string nickname, IEnumerable<ClubMemberExcuse> excuses, DateTimeOffset now) => new(
        $"Excuses of {Name(nickname)}:",
        [.. excuses.Select(e => $"- {Period(e.From, e.To)} ({ExcuseState(e.From, e.To, now)})")]);

    public static ListSection AllExcuses(IEnumerable<ClubMemberExcuse> excuses, DateTimeOffset now) => new(
        "All excuses:",
        [.. excuses.Select(e =>
            $"- {NameOf(e.ClubMember)}: {Period(e.From, e.To)} ({ExcuseState(e.From, e.To, now)})")]);

    public static IReadOnlyList<ListSection> RelevantExcuses(IReadOnlyCollection<ClubMemberRelevantExcuse> excuses) =>
    [
        new("## Current excuses",
            [.. excuses.Where(e => !e.IsUpcoming && !e.IsPrevious)
                .Select(e => $"- {Name(e.MemberNickname)}: until {Day(e.ExcuseTimeRange.To)}")]),
        new("## Upcoming excuses", [.. excuses.Where(e => e.IsUpcoming).Select(DescribeRelevant)]),
        new("## Past excuses that still count for the next weekly check",
            [.. excuses.Where(e => e.IsPrevious).Select(DescribeRelevant)])
    ];

    /// <summary>Whether an excuse is past, upcoming or current, worded alike in the replies and the picker.</summary>
    public static string ExcuseState(DateTimeOffset from, DateTimeOffset to, DateTimeOffset now) =>
        to < now ? "past" : from > now ? "upcoming" : "current";

    private static string DescribeRelevant(ClubMemberRelevantExcuse excuse) =>
        $"- {Name(excuse.MemberNickname)}: {Period(excuse.ExcuseTimeRange.From, excuse.ExcuseTimeRange.To)}";

    private static string DescribeStrike(ClubMemberStrike strike, TimeSpan decay, DateTimeOffset now)
    {
        var state = strike.Revoked
            ? "revoked"
            : strike.IsExpired(now, decay)
                ? Expiry(strike.Timestamp, decay, now)
                : $"active, {Expiry(strike.Timestamp, decay, now)}";

        return $"{Day(strike.Timestamp)} ({state})";
    }

    private static string Expiry(DateTimeOffset date, TimeSpan decay, DateTimeOffset now)
    {
        var expiresAt = date + decay;
        return $"{(expiresAt < now ? "expired" : "expires")} {Relative(expiresAt)}";
    }

    private static string Period(DateTimeOffset from, DateTimeOffset to) =>
        from.UtcDateTime.Date == to.UtcDateTime.Date ? $"on {Day(from)}" : $"from {Day(from)} to {Day(to)}";

    // Discord shows a timestamp in the reader's time zone. The bot's days are UTC days, so a day is given by its
    // noon: midnight, or an excuse's last moment, would show as the day before or after to most readers.
    private static string Day(DateTimeOffset at) => TimestampTag.FormatFromDateTimeOffset(
        new DateTimeOffset(at.UtcDateTime.Date, TimeSpan.Zero).AddHours(12), TimestampTagStyles.LongDate);

    private static string Relative(DateTimeOffset at) =>
        TimestampTag.FormatFromDateTimeOffset(at, TimestampTagStyles.Relative);

    private static string NameOf(ClubMember? member) => Name(member?.User?.Nickname ?? "Unknown");

    private static string Name(string nickname) => $"**{Format.Sanitize(nickname)}**";
}
