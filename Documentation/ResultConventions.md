# Result<T> conventions

`Result<T>` (and its unit-bearing sibling `Result`) is the canonical way to surface
expected failure modes from application-layer handlers. This note pins the conventions
that the Phase-2 rollout settled on, so future contributors don't re-litigate them.

## When to use `Result<T>` vs `T?`

Use `Result<T>` when a handler can fail for a **named, meaningful reason** that callers
must be able to react to differently — a not-found, a conflict, a validation rejection,
a sync failure with an upstream API. Adopt it whenever you'd otherwise want to:

- Throw and `catch` to map to a different user-facing message
- Return a custom tuple/record with a `Successful` bool + a payload
- Communicate "the upstream said no" vs. "the upstream had a structured error"

Use `T?` only when `null` (or an empty list) represents a **legitimately optional read**:

- "No reminders are set for this user" — `ListDailyMissionRemindersQuery` returns an empty
  list because absence is the steady-state for most users
- "The mission board can't be read right now" — `IClubMissionBoardReader` returns
  `ClubMissionBoardWeek?`; every caller simply does without the board
- "This club's average XP rollup is empty" — `List<T>` with zero items already
  communicates that without needing a wrapper

Return `Result<T>` as soon as a caller needs to distinguish "doesn't exist" from "exists but
empty", as `ClubStatisticsQuery` does.

If you find yourself writing `if (result is null) return GenericError;` at the call
site, you've probably picked the wrong shape — that's the case `Result<T>` is for.

## Canonical error-code namespacing

Error codes are dot-separated, **slice-prefixed**, kebab-cased between dots:

```
{slice}.{kind}
```

Examples in use:

| Code | Used by | Type |
|---|---|---|
| `account_linking.request_not_found` | `CompleteAccountLinkingCommand` | `NotFound` |
| `account_linking.otp_mismatch` | `CompleteAccountLinkingCommand` | `Validation` |
| `account_linking.user_sync_failed` | `CompleteAccountLinkingCommand` | `Unexpected` |
| `account_linking.in_progress` | `StartAccountLinkingCommand` | `Conflict` |
| `account_linking.not_linked` | `UnlinkAccountsCommand`, `AccountLinkingQueries` | `NotFound` |
| `excuse.not_found` | `RemoveExcuseCommand`, `UpdateExcuseCommand` | `NotFound` |
| `excuse.days_reversed` | `ExcuseDays` | `Validation` |
| `strike.not_found` | `RevokeStrikeCommand`, `UnrevokeStrikeCommand` | `NotFound` |
| `club_member.not_found` | `CheckGeoGuessrPlayerActivityHandler`, `ReadOrSyncClubMember` | `NotFound` |
| `daily_mission_reminder.not_found` | `EditDailyMissionReminderCommand`, `RemoveDailyMissionReminderCommand`, `ClearDailyMissionRemindersCommand` | `NotFound` |
| `daily_mission_reminder.time_zone_needed` | `AddDailyMissionReminderCommand` | `Validation` |
| `daily_mission_reminder.time_taken` | `EditDailyMissionReminderCommand` | `Conflict` |
| `mission_board.unavailable` | `GetClubMissionBoardQuery` | `NotFound` |
| `member_private_channel.not_found` | `DeleteMemberPrivateChannelCommand`, `ArchiveMemberPrivateChannelCommand`, `RestoreMemberPrivateChannelCommand` | `NotFound` |
| `member_private_channel.delete_failed` | `DeleteMemberPrivateChannelCommand` | `Unexpected` |
| `member_private_channel.archive_failed` | `ArchiveMemberPrivateChannelCommand` | `Unexpected` |
| `member_private_channel.restore_failed` | `RestoreMemberPrivateChannelCommand` | `Unexpected` |
| `member_private_channel.move_failed` | `MoveMemberPrivateChannelToClubCommand` | `Unexpected` |
| `member_private_channel.create_failed` | `CreateMemberPrivateChannelCommand`, reconcile | `Unexpected` |
| `member_private_channel.category_create_failed` | create / restore / move, reconcile | `Unexpected` |
| `member_private_channel.archive_full` | `ArchiveMemberPrivateChannelCommand`, reconcile | `Conflict` |
| `member_private_channel.not_eligible` / `.not_in_club` | create / restore / move | `Validation` |

Rules:

- `{slice}` matches the directory under `Application/UseCases/` in snake_case
  (e.g. `GeoGuessrAccountLinking` → `account_linking`,
  `MemberPrivateChannels` → `member_private_channel`)
- `{kind}` is short, snake_case, and verb-y when the error is about a failed
  operation (`otp_mismatch`, `user_sync_failed`, `delete_failed`); noun-y when the
  error is about an absent thing (`not_found`, `in_progress`, `not_linked`)
- The `Error.Message` is the human-friendly text. The code is the stable handle for
  routing decisions (Discord followup branches, HTTP status mapping). **Do not parse
  message strings.**

## Surfacing failures to the user

Three helpers in the Discord layer already exist for this — use them instead of writing
new mapping code:

- `ClubBotInteractionModule.FollowupFailureAsync(Error error)`
  follows up with the error's own `Message` (a general text for `Unexpected` errors or an empty message), seen by
  the member only. So write messages, refusals (`Forbidden`) included, for members: no ids, codes or internals
- `ClubBotInteractionModule.FollowupErrorAsync(string message)` does the same with your own text. In a command
  that answers publicly, `FollowupAsync(..., ephemeral: true)` would show the error to the whole channel
- `ClubBotInteractionModule.FriendlyMessageFor(Error error)` is the same mapper as a
  pure function — use it when you need to inline the text into a larger message

For the HTTP path, `GlobalExceptionHandler` maps `FluentValidationException` →
`ValidationProblemDetails`. Result-typed handlers don't throw, so HTTP controllers
that consume them branch on `IsSuccess` directly.

## Helpers

Two extension methods live in `Utilities/ResultExtensions.cs`:

- `result.Match(onSuccess, onFailure)` — branch on the outcome, return the result of
  the chosen branch. Pure: nothing else fires
- `result.Map(value => transformed)` — apply a transformation to the success value;
  the failure passes through unchanged

These exist to kill the per-callsite `if (result.IsSuccess) … else …` repetition.
Reach for `Map` when you're projecting the success value into a new shape (e.g. a
DTO), and `Match` when both branches need to produce the same return type
(e.g. building a user-facing message).
