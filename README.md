# 🌍 GeoClubBot

A .NET 11 **ASP.NET Core Web API + Discord bot** for running [GeoGuessr](https://www.geoguessr.com/) gaming clubs.
It talks to the GeoGuessr API and Discord to track member activity, manage strikes, run daily
challenges, remind members of their streak and the club mission board, and link Discord accounts
to GeoGuessr profiles.

<!-- Status -->
[![CI](https://github.com/efibs/GeoClubBot/actions/workflows/ci.yml/badge.svg)](https://github.com/efibs/GeoClubBot/actions/workflows/ci.yml)
[![Dev image](https://github.com/efibs/GeoClubBot/actions/workflows/dev-image.yml/badge.svg)](https://github.com/efibs/GeoClubBot/actions/workflows/dev-image.yml)
[![Release](https://github.com/efibs/GeoClubBot/actions/workflows/release.yml/badge.svg)](https://github.com/efibs/GeoClubBot/actions/workflows/release.yml)
[![Mutation testing](https://github.com/efibs/GeoClubBot/actions/workflows/mutation.yml/badge.svg)](https://github.com/efibs/GeoClubBot/actions/workflows/mutation.yml)

<!-- Project -->
[![.NET 11](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Docker image](https://img.shields.io/badge/ghcr.io-geo--club--bot-2496ED?logo=docker&logoColor=white)](https://github.com/efibs/GeoClubBot/pkgs/container/geo-club-bot)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](CONTRIBUTING.md)

---

## Table of contents

- [Features](#features)
- [Architecture](#architecture)
- [Quick start](#quick-start)
- [Configuration](#configuration)
- [Bot commands](#bot-commands)
- [Testing](#testing)
- [Building & publishing](#building--publishing)
- [Documentation](#documentation)
- [Contributing](#contributing)
- [License](#license)

---

## Features

- **🔗 Account linking** — members link their Discord account to their GeoGuessr profile through a
  one-time-password handshake performed *inside* GeoGuessr, so ownership is verified.
- **📊 Activity tracking & strikes** — a weekly check right after GeoGuessr's board reset against
  configurable requirements (e.g. 6 streak days and 2 club missions, optionally a minimum rule XP), with
  grace periods, excuses, automatic strikes, time-based strike decay, and optional swap suggestions
  between the main and the second club.
- **🗺️ Club mission board** — `/club-stats board` shows this week's boards and who holds which open
  mission; optional alerts when a claimed mission stays open too long or needs help.
- **🏆 Daily challenges** — scheduled challenges with podium roles for the top three finishers.
- **🗺️ Optional country challenges** — themed challenges on fixed weekdays (*Mongolia Monday*, *Small
  Country Sunday* from a rotating pool), with results, points, an optional podium role and a weekly
  leaderboard. All of it is configured in one JSON file, re-read on every run. Gated behind
  `CountryChallenges:Enabled`; see the [Country Challenges Guide](Documentation/CountryChallengesGuide.md).
- **⏰ Daily reminders** — per-user, timezone-aware DM reminders to keep the streak (daily challenge
  or a duel) and to claim — or finish — a mission on the club's board. The DM is skipped once
  nothing is left to do.
- **📈 Club & member stats** — today's club XP, personal current-week / rolling-window progress,
  level-up announcements, and MVP rewards.
- **🎭 Self-roles** — members opt into optional roles via a private menu, no admin needed.
- **👥 Member management** — welcome/leave messages, private member channels, multi-club support.
- **🤖 Optional AI assistant** — mention the bot with a GeoGuessr question (or a screenshot) and it
  answers from an indexed library of community guides, showing the guide images that make the point.
  Reply to keep the conversation going. Gated behind `AI:Active`; see the
  [AI Guide](Documentation/AiGuide.md).

Work is driven by a mix of **Discord slash commands** and **Quartz scheduled jobs**
(`SyncClubsJob`, `ActivityCheckJob`, `CheckClubLevelJob`, `DailyChallengeJob`, `CountryChallengeJob`,
`DailyMissionReminderJob`, `DailyActivitySnapshotJob`, `StuckMissionAlertJob`, `MissionClaimRecorderJob`, and the AI and
archive-cleanup jobs).

## Architecture

GeoClubBot follows **Clean Architecture** with ports-and-adapters. Dependencies point inward;
the inner layers know nothing about Discord, EF Core, or HTTP.

```mermaid
flowchart TD
    subgraph Adapters["Input / Output Adapters"]
        API["GeoClubBot.API<br/>(controllers, host, DI)"]
        Discord["GeoClubBot.Discord<br/>(slash commands)"]
        Infra["GeoClubBot.Infrastructure<br/>(EF repos, Quartz jobs, AI adapters)"]
    end
    App["GeoClubBot.Application<br/>(use cases, input/output ports)"]
    Domain["GeoClubBot.Domain<br/>(entities, domain events)"]

    API --> App
    Discord --> App
    Infra --> App
    App --> Domain

    Discord -. "implements output ports" .-> App
    Infra -. "implements output ports" .-> App
```

- **Use cases** are MediatR requests + handlers, auto-registered by assembly scan.
- **Repositories** are output-port interfaces in Application, with EF Core implementations in
  Infrastructure.
- **Result type** (`Result<T>` / `Error`) is used for expected failures instead of exceptions, and
  is mapped to HTTP status codes by middleware.

> A full solution map, the namespace↔folder gotcha, and "where do I add X?" recipes live in the
> [Developer Guide](Documentation/DeveloperGuide.md).

## Quick start

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/) (pinned in [`global.json`](global.json))
- [Docker](https://www.docker.com/) (for PostgreSQL, and for the integration tests)

### Run locally

```bash
# 1. Start PostgreSQL (compose.yaml also defines qdrant and an Aspire OTel dashboard)
docker compose up postgresqldb

# 2. Run the API + bot
dotnet run --project GeoClubBot.API
```

By default in Development, `GeoGuessr:UseMock=true`, so the app runs against the in-process
**GeoClubBot.MockGeoGuessr** fake API + seeding UI (URL logged at startup) — no real GeoGuessr or
Discord credentials are required to boot.

### Run via Docker

Published images are available on GHCR:

```bash
docker pull ghcr.io/efibs/geo-club-bot:latest
```

## Configuration

Configuration is supplied through `appsettings.json` / environment variables and validated on
startup. Key sections:

| Section | Purpose |
|---|---|
| `ConnectionStrings:PostgreSQL` | PostgreSQL connection string |
| `Discord` | Bot token, server ID, welcome/leave messages & channels |
| `GeoGuessr` | `_ncfa` tokens (each club's must belong to one of its members), sync schedule, per-club overrides (`UseMock` for local dev) |
| `ActivityChecker` | Schedule + time zone, requirements per activity kind, min rule XP, rule-XP exclusions/caps, grace period, max strikes, strike decay, optional mission-completion report (`MissionCompletionSlowestN`) |
| `SwapSuggestions` | Optional post-check swap/promotion report: history depth, buffer XP, club size |
| `MissionBoard` / `MissionBoardAlerts` | Claim-reset fallback; stuck-mission alerts (thresholds, channel, mentions, DMs) |
| `MissionClaimTracking` | Records every board claim (schedule, retention) and the window the weekly report's claim-to-completion averages cover (`AverageWindow`, default 14 days) |
| `DailyMissionReminder` | Reminder schedule, default message, and every outstanding-text part |
| `ActivityViews` | Longest `last-days` window, whether helps are shown |
| `DailyChallenges` / `DailyActivitySnapshot` | Cron schedules, channels, podium roles |
| `ClubXp` | Maps XP amounts to activity kinds for untyped feed entries only; the feed's own type wins |
| `SelfRoles`, `MemberPrivateChannels`, `ActivityReward` | Per-feature settings |
| `GeoGuessrAccountLinking` | Admin channel, linked role, the admins members may message (`Admins`: name + GeoGuessr user id), request expiry |
| `AI` | Optional AI assistant — `Active`, OpenRouter key, request budget, conversation and indexing limits ([guide](Documentation/AiGuide.md)) |
| `Website` | Optional public `GET /api/v1/stats` for the club website — `Enabled`, `SecondClubId` (one of `GeoGuessr:Clubs`, not the main club); caching via `GeoGuessr:ClubCacheTimeToLive` and `Discord:OnlineCountCacheTimeToLive` |
| `SQL:Migrate` | Auto-apply EF Core migrations on startup |
| `OpenTelemetry:Endpoint` | Opt-in OTLP exporter (e.g. the Aspire dashboard from `compose.yaml`) |

> ⚠️ Keep secrets (Discord bot tokens, GeoGuessr `_ncfa` tokens, API keys) out of source control —
> supply them via untracked local settings or environment variables.

## How club XP is earned

Since **2026-09-23** GeoGuessr's club XP comes from:

1. playing the **daily challenge** *or* a **duel** — 20 XP once per day (the **streak**), and
2. the weekly **club mission board** — five boards (3×3, 4×4 and three 5×5) unlocked one after the
   other. Each member claims one mission per claim day and holds one open mission at a time; a
   finished mission gives its **claimer** 20 XP, and clearing a board gives whoever finished its last
   mission a 100 XP bonus. Others can "help out", but nothing proves they did, so helps never count.

The board week and the claim day both reset at 12:00 UK time (11:00 UTC in summer). The daily and
weekly missions (feed types 1 and 2) are gone. The bot's rules are configurable
(`ActivityChecker:Requirements`, `RuleXp`, `MinXP`) and default to what the club agreed: 6 streak
days and 2 club missions a week, and averages that leave out the board bonus and count at most 3
missions a week. See [`Tools/GeoClubBot.ApiProbe/README.md`](Tools/GeoClubBot.ApiProbe/README.md)
for the feed's activity types and the board's shape.

> **History:** the daily snapshot table keeps each member's streak across the change (days before
> 2026-08-30 are judged on the old daily mission); averages over weeks before this change use the raw
> XP difference, which still includes the old missions.

## Bot commands

Type **`/help`** (or `/manual`) in the server: the bot lists every feature and, per feature, its
commands with their parameters, showing each member only what is switched on and what they may run.
The manual is read from the commands themselves (see *Bot manual* in [CLAUDE.md](CLAUDE.md)), so there
is no separate command reference to keep up to date. Highlights:

| Command | What it does |
|---|---|
| `/gg-account link\|cancel` | Link your Discord account to your GeoGuessr profile, or cancel your open request |
| `/daily-reminder add\|edit\|remove\|clear\|list` | Manage your daily reminders |
| `/my-activity current-week\|last-days\|strikes` | See your streak, club missions and this week's requirements, or your own strikes and excuses |
| `/club-stats todays-xp\|board` | See the club's XP today, or this week's mission boards |
| `/country-challenges leaderboard` | See the country challenge leaderboard and your place on it |
| `/user-info gg-nickname\|gg-profile\|discord-user` | Look up GeoGuessr ↔ Discord identities |
| `/self-roles select` | Pick optional roles for yourself |
| `/help` | Everything the bot can do, and how to use it |

## Testing

Tests live in **GeoClubBot.Tests** (xUnit + FluentAssertions + NSubstitute) and cover more than the
usual unit/integration split — architecture, snapshot, property-based, and mutation testing too.

```bash
# Fast unit tests (no Docker needed)
dotnet test GeoClubBot.Tests/GeoClubBot.Tests.csproj --filter "Category!=Integration"

# Full suite, including Testcontainers-backed integration tests (needs Docker)
dotnet test GeoClubBot.Tests/GeoClubBot.Tests.csproj
```

The CI pipeline runs the fast unit job and the Docker-backed integration job on every PR — see the
badges at the top of this file for current status.

### Testing the Club Dashboard Activity

The Activity (`GeoClubBot.Activity`) has its own test suite (Vitest unit/component tests +
Playwright E2E — see [`GeoClubBot.Activity/README.md`](GeoClubBot.Activity/README.md#testing)),
plus a mock-data mode and a dev-bypass mode that exercise it against the real local API without
any Discord setup.

To test it embedded in a real Discord client (the full OAuth handshake + iframe), you serve the
built frontend from the API and tunnel the API over HTTPS:

```bash
scripts/rebuild-activity.sh                    # npm build + copy dist/ into GeoClubBot.API/wwwroot
dotnet run --project GeoClubBot.API            # serves the Activity from wwwroot on :5194
cloudflared tunnel --url http://localhost:5194 # public HTTPS URL for Discord to load
```

Re-run `scripts/rebuild-activity.sh` any time the Activity's source changes; the API picks it up
without a restart. See
[`GeoClubBot.Activity/README.md`](GeoClubBot.Activity/README.md#testing-inside-a-real-discord-client-via-tunnel)
for the one-time Discord Developer Portal setup (URL Mappings, OAuth client) this requires.

## Building & publishing

CI/CD is fully automated via GitHub Actions ([`.github/workflows/`](.github/workflows)). The full
test suite (`tests.yml`) is the single source of truth and gates every image publish.

| Branch / trigger | Workflow | Result |
|---|---|---|
| PR into `dev`/`master`, feature-branch push | `ci.yml` | Build + full test suite |
| Push to `dev` | `dev-image.yml` | Tests, then publish `ghcr.io/efibs/geo-club-bot:dev` (+ `:dev-<sha>`) |
| Push a SemVer tag (e.g. `0.13.0`) | `release.yml` | Tests, publish versioned image + `:latest`, create a GitHub Release |
| Weekly / on demand | `mutation.yml` | Stryker mutation score (reports, never fails the build) |

Cut a release by pushing a SemVer tag (no `v` prefix):

```bash
git tag 0.13.0 && git push origin 0.13.0
```

CI authenticates to GHCR with the built-in `GITHUB_TOKEN` — no `CR_PAT` secret needed.

<details>
<summary>Manual Docker build</summary>

```bash
docker build -f ./GeoClubBot.API/Dockerfile -t ghcr.io/efibs/geo-club-bot:your-version .
```

</details>

## Documentation

| Doc | What's inside |
|---|---|
| [CLAUDE.md](CLAUDE.md) | Architecture overview + build/test commands |
| [Developer Guide](Documentation/DeveloperGuide.md) | Solution map and "where do I add X?" recipes |
| [Result Conventions](Documentation/ResultConventions.md) | Error handling with `Result<T>` |
| [AI Guide](Documentation/AiGuide.md) | How the AI assistant works, what it costs to run, how to turn it on |
| [Contributing](CONTRIBUTING.md) | Branching model, pre-commit hook, CI/CD |

## Contributing

Contributions are welcome! Branch off `dev`, open a PR into `dev` (the full suite must pass before
merge), and install the pre-commit hook with `./scripts/install-git-hooks.sh`. See
[CONTRIBUTING.md](CONTRIBUTING.md) for the branching model and details.

## License

Licensed under the [GNU General Public License v3.0](LICENSE).
