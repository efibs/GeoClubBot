using System.Globalization;
using Entities;
using UseCases.OutputPorts.GeoGuessr;
using UseCases.UseCases.DailyMissionReminder;
using UseCases.UseCases.MissionBoard;
using UseCases.UseCases.Strikes;

namespace GeoClubBot.DTOs.Assemblers;

public static class ActivityMemberDtoAssembler
{
    public static ReminderDto AssembleReminder(DailyMissionReminder reminder) => new(
        reminder.Id.ToString(),
        ReminderSchedule.UtcTimeToday(reminder.LocalTime, reminder.TimeZoneId, DateTimeOffset.UtcNow)
            .ToString("HH\\:mm", CultureInfo.InvariantCulture),
        reminder.LocalTime.ToString("HH\\:mm", CultureInfo.InvariantCulture),
        reminder.TimeZoneId,
        reminder.CustomMessage);

    public static WeekActivityDto AssembleWeekActivity(ClubMemberActivitySummary activity) => new(
        activity.TotalXp,
        activity.RuleXp,
        activity.NumChallengeDaysDone,
        activity.BoardMissions,
        activity.BoardClearBonusXp,
        activity.JoinedInPeriod,
        activity.JoinedDateTime,
        activity.PeriodStart,
        activity.Days
            .Select(day => new DayActivityDto(day.Date, day.ChallengeDone, day.BoardMissions, day.Xp))
            .ToList(),
        activity.RequirementResults
            .Select(r => new RequirementDto(r.Label, r.Actual, r.Target, r.Met))
            .ToList(),
        activity.HelpedThisWeek,
        activity.HelpedLastWeek,
        activity.MissionCompletion is { } completion
            ? new MissionCompletionDto(
                completion.CompletedCount,
                completion.AverageCompletionTime?.TotalHours,
                completion.AbandonedCount,
                completion.OpenClaimAge?.TotalHours)
            : null);

    public static MyStrikesDto AssembleMyStrikes(MemberStrikesAndExcuses own) => new(
        own.MaxNumStrikes,
        own.ActiveStrikes.Select(s => new MyStrikeDto(s.GivenAt, s.ExpiresAt)).ToList(),
        own.Excuses.Select(e => new MyExcuseDto(e.From, e.To)).ToList());

    public static MissionBoardDto AssembleMissionBoard(ClubMissionBoardView view, string? viewerUserId)
    {
        var board = view.Board;

        var boards = board.Boards
            .Select(b => new BoardDto(
                b.Number,
                b.Size,
                b.CompletedCount,
                b.ClearedAt,
                b.Tiles
                    .Select(t => new BoardTileDto(
                        t.MissionId.ToString(),
                        t.Title,
                        t.CurrentProgress,
                        t.TargetProgress,
                        t.Completed ? "completed" : t.ClaimedBy is null ? "free" : "claimed",
                        t.ClaimedBy is null ? null : view.NicknameOf(t.ClaimedBy),
                        t.ClaimedAt,
                        t.HelpRequested,
                        t.Helpers.Count,
                        viewerUserId is not null && t.ClaimedBy == viewerUserId,
                        viewerUserId is not null && t.Helpers.Contains(viewerUserId)))
                    .ToList()))
            .ToList();

        BoardViewerDto? viewer = null;
        if (viewerUserId is not null)
        {
            var claims = board.ClaimsBy(viewerUserId);
            viewer = new BoardViewerDto(
                board.ClaimStateOf(viewerUserId, view.ClaimCycleStart).ToString(),
                claims.Count,
                claims.Count(t => t.Completed),
                board.HelpedBy(viewerUserId).Count);
        }

        return new MissionBoardDto(
            view.ClubName,
            board.PeriodStart,
            board.PeriodEnd,
            board.CurrentBoardNumber,
            board.AllBoardsCleared,
            view.ClaimCycleStart.AddDays(1),
            boards,
            viewer);
    }

    public static ProfileDto AssembleProfile(
        UserDto profile,
        RankedProgressResponseDto? rankedProgress,
        RankedPeakRatingResponseDto? rankedPeak)
    {
        // Ranked stats are optional: players who never played ranked simply get none.
        RankedDto? ranked = rankedProgress is null && rankedPeak is null
            ? null
            : new RankedDto(
                rankedProgress?.Rating,
                rankedProgress?.DivisionName,
                rankedProgress?.Tier,
                rankedPeak?.PeakOverallRating);

        return new ProfileDto(
            profile.Nick,
            profile.CountryCode,
            profile.Created,
            profile.IsProUser,
            profile.Progress?.Level,
            profile.Url,
            ranked);
    }
}
