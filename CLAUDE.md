# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

GeoClubBot is a .NET 11.0 ASP.NET Core Web API + Discord bot for managing GeoGuessr gaming clubs. It integrates with the GeoGuessr API and Discord to track member activity, manage strikes, run daily challenges, and handle account linking.

> **New to the codebase?** See [`Documentation/DeveloperGuide.md`](Documentation/DeveloperGuide.md) for a solution map, the namespace↔folder gotcha, and step-by-step recipes answering "where do I add a slash command / use case / repository / job?".

## Build & Run Commands

```bash
# Build
dotnet build GeoClubBot.sln

# Run the API (entry point project)
dotnet run --project GeoClubBot.API

# Start local PostgreSQL (compose.yaml also defines a `qdrant` service for AI features)
docker compose up postgresqldb

# Build Docker image
docker build -f ./GeoClubBot.API/Dockerfile -t ghcr.io/efibs/geo-club-bot:dev .

# Add a new EF Core migration
dotnet ef migrations add <MigrationName> --project GeoClubBot.Infrastructure --startup-project GeoClubBot.API
```

### Tests

Tests live in **GeoClubBot.Tests** (xUnit + FluentAssertions + NSubstitute).

```bash
# Run all tests
dotnet test GeoClubBot.Tests/GeoClubBot.Tests.csproj

# Run a single test by name (or substring)
dotnet test --filter "FullyQualifiedName~CheckStrikeDecayHandlerTests"

# Run only fast unit tests (exclude integration tests that need Docker)
dotnet test --filter "Category!=Integration"
```

Integration tests (`Integration/`, `[Trait("Category", "Integration")]`) spin up a real
PostgreSQL via **Testcontainers** — they require a running Docker daemon. They share one
container (`PostgresCollection`/`PostgresFixture`) and each test namespaces its own seed data
by random `Club`/`UserId` so the container is reused safely.

A second Testcontainers fixture (`QdrantCollection`/`QdrantFixture`) backs the Qdrant vector-index
tests. `QdrantClient`'s methods are sealed interface implementations, so NSubstitute can't fake
them — a real container is the only way to cover `QdrantKnowledgeIndex`. Each test takes a
unique collection name via `QdrantFixture.NewCollectionName()` instead of namespacing rows, and the
fixture raises the container's file-descriptor limit: Qdrant opens many RocksDB files per collection
and per payload index, and the default limit is exhausted part-way through a run.

**Test types beyond unit + integration:**

- **End-to-end** (`Integration/E2E/`, also `Category=Integration`): `GeoClubBotApiFactory` boots
  the real API in-process via `WebApplicationFactory<Program>` against the Postgres container,
  exercising routing → controller → middleware → EF. The factory strips background hosted services
  (Discord gateway, `InitialSyncService`, Quartz) so the host starts cleanly, and re-registers the
  `DbContext` against the test container. `Program` is exposed via `public partial class Program`.
- **Architecture** (`Architecture/`, fast): `NetArchTest` rules enforce the Clean Architecture
  boundaries (Domain/Application don't depend on outer layers, EF stays behind a port). Use
  fully-qualified namespaces in rules — NetArchTest matches string constants, so a bare
  `GeoClubBot` token false-flags the `"GeoClubBot.Application"` meter-name literals.
- **Discord module loading** (`Discord/InteractionModuleLoadingTests`, fast): loads every interaction
  module into an `InteractionService` and checks Discord's name/description limits. No other test does
  this (the E2E host strips the gateway), so a broken module would otherwise only show at bot start-up.
  It also fails a subcommand whose own `[DefaultMemberPermissions]` asks for more than its top-level group:
  Discord ignores it (every member could run the `/ai` admin commands until #81), so use
  `[RequireUserPermission]`, which `InteractionHandler` answers when it stops a command.
  Such a command is still listed for everyone, so its description must start with `Admin: ` (#645, tested; `/help` drops it).
  Tests that set the static `ConfiguredCronJobAttribute.Config` share the non-parallel
  `ConfiguredCronJobCollection`.
- **Snapshot** (`Discord/*FormatterTests`, `Discord/BotManualTests` (the whole `/help` manual, as an admin and as a member), `Application/UseCases/CountryChallenges/CountryChallengeMessagesTests`,
  `AI/SpeciesRangeExcerptTests`, `Application/UseCases/ClubChatForwarding/DiscordTextFlattenerTests`, fast): `Verify.Xunit` captures whole rendered messages
  into committed `*.verified.txt` files. To update after an intended change, run the test, inspect
  the new `*.received.txt`, and replace the `*.verified.txt` (or use a Verify diff tool). `*.received.*`
  is gitignored.
- **Mutation** (`stryker-config.json`, weekly/manual): `dotnet stryker` mutates the Application
  project to measure how effectively tests catch bugs. Not on the PR gate (see
  `.github/workflows/mutation.yml`); `break: 0` so it reports without failing. Run locally with
  `dotnet tool restore && dotnet stryker`. It runs the fast tests only (`test-case-filter`), because
  every mutant's session would otherwise boot its own containers, and Stryker writes its report only at
  the very end, so a run cut off by the job timeout leaves nothing. Code only integration tests reach
  therefore shows as *NoCoverage*: the score is a floor. `ignore-methods` holds `Log*` (all logging is
  `[LoggerMessage]` partials) and must not hold `ConfigureAwait`: Stryker matches whole call chains, which
  would exempt every awaited statement and everything inside it. The `Boolean` mutator is ignored instead,
  to drop the `ConfigureAwait(false)` flips. `Safe Mode! … remove all mutations in X` in the log means one
  mutant of `X` did not compile and the whole method went unmeasured, usually a local that is only
  definitely assigned thanks to a `continue` or `break`; give it an initial value or read it outside a
  pattern. Do not add `test-projects`: next to a solution (set, or merely found in the working directory)
  Stryker 5 refuses it and stops at once, and it finds the tests through the solution anyway (#627). It
  takes the C# version from the projects' `LangVersion`. Static lookup tables opt out one by one with `// Stryker disable once String`; the comment
  covers only the member it precedes, however long that is.
- **Property-based** (`PropertyBased/`, fast): `CsCheck` asserts invariants of the pure logic
  (`TimeRange` algebra; `DateTimeOffset` `Truncate`/`RoundUp` windowing; the AI content chunker, whose
  chunk keys must stay stable or every re-ingest duplicates instead of updating; the AI citation
  resolver, whose numbers must run 1..k and all lead somewhere, ranges and copied prompt notes included;
  the retrieval fusion, which must never offer the same text twice nor show a picture under another
  guide's link; the guide-source schedule, whose next attempt shown is exactly when the queue takes the
  source; the club chat splitter, whose parts never pass GeoGuessr's limit and lose nothing; the
  country pool rotation, where every round must be a permutation of the
  pool; the plant weighing, which loses no candidate and never ranks one below another it matches in
  both picture and records; the leaderboard ranking, where ties share a rank; the garbled-reply screen, which must never
  discard text whose words each keep to one alphabet) over thousands of
  random inputs and shrinks failures to a minimal counterexample. Generate timestamps at UTC (offset zero)
  and leave tick head-room below `DateTimeOffset.MaxValue` so adding intervals can't overflow.

### Local dev without real credentials

Set `GeoGuessr:UseMock=true` (default in `appsettings.Development.json`) to run against the
in-process **GeoClubBot.MockGeoGuessr** instead of the real GeoGuessr API. It serves a mock API
plus a UI (URL logged at startup) for seeding/driving fake club data. The club view's *Add
Activity* form picks the activity kind (daily challenge or duel / board mission / board bonus /
club challenge, plus the legacy daily and weekly missions), which is how you exercise the
same-priced 20 XP awards locally. The *Mission Board* view drives each club's weekly board —
claim, request help, help out, complete, backdate a claim to make it look stuck, start a new week —
and completing a mission logs the type-5 (and board-clear type-6) feed entries GeoGuessr would.
The mock client only has a board when created per club (`CreateClient(clubId)`), like a club token.
The club view's *Edit* form also sets the leaderboard rank, total clubs and stats XP the website
endpoint reads.

> The whole mock UI is one embedded file, `GeoClubBot.MockGeoGuessr/wwwroot/mock.html` (plain HTML
> + fetch against `/mock/api`). A duplicate Blazor version of it once existed but was never routed;
> it has been deleted.

### Inspecting the real GeoGuessr API

When you need to know what GeoGuessr *actually* returns — the typed DTOs silently drop fields they
don't declare — use the read-only probe instead of guessing or instrumenting the bot:

```bash
dotnet run --project Tools/GeoClubBot.ApiProbe -- activities --pages 3
```

It prints raw JSON plus a field census (every property, its distinct values, and a cross-tab
against `xpReward`). It only ever issues GETs, and it needs an `_ncfa` token —
see [`Tools/GeoClubBot.ApiProbe/README.md`](Tools/GeoClubBot.ApiProbe/README.md).

### Measuring the AI's retrieval

When a feedback export (`/ai feedback-export`) shows bad answers, or before changing retrieval, replay
the rated questions through the bot's own search against the real index instead of guessing:

```bash
dotnet run --project Tools/GeoClubBot.RetrievalProbe -- replay ai_feedback/<export>.jsonl --out ai_feedback/replay.md
```

`replay` shows what each question is offered and where every excerpt came from. `compare` counts
alternative fusion weights (`--targets`, `--variants` of `AI:Retrieval` settings, `--allow-chat` to let
the query planner's chat requests out); `grep` answers "is it in the index at all?"; `similarity` tries
a re-worded chunk. `chunks <export>` prints the excerpts each rated answer was shown, in full (or, with
`--source`, every chunk of one guide); `extract <link>` shows how a guide would be indexed now, without
indexing it; `overlap --source` shows how much of a guide PlonkIt has too; `map <plant>` draws the
species map the bot would attach (needs no index); `plant <screenshots> --question …` names a screenshot's
plant exactly as the bot would before answering — the place read, Pl@ntNet's candidates weighed by GBIF's
records there, the excerpt — with a Pl@ntNet key (`PLANTNET_API_KEY` or `appsettings.Local.json`) and its
answers cached on disk; `quiz --allow-chat [--country X] [--max n]` rates random index pictures with the quiz's own vision prompt (#491) and shows each verdict, the wrong answers and the raw reply; `review <highscores|game|maps link> --player <nick> --allow-chat`
runs `/ai review` for real for any player, from a challenge's results or a game saved by the ApiProbe
(`raw /v3/results/highscores/<token>`, `raw /v3/games/<token>`) or a Maps link, printing what each round's
panorama was seen to show, with GeoNN when `--set AI:RoundReview:StreetViewGuesser:BaseUrl=…` names it.

`answer` goes one step further and asks every rated question again through the bot's real answering
code (`AskAiHandler`, the read-only index, the live roster, the tool loop, GBIF), with
`GeoClubBot.API/appsettings.json` plus `--set AI:…=…` overrides, and reports each new answer as Discord
would post it beside the rated one. It needs `--allow-chat` and costs what the bot's answers cost (2–6
requests each); answers are cached per record, settings and bot build, so a rerun resumes. `--judge`
has a free model compare old and new answers — pick `--judge-model` from another family than the
answering model, and read the answers too:

```bash
dotnet run --project Tools/GeoClubBot.RetrievalProbe -- answer ai_feedback/<export>.jsonl --allow-chat --judge --out ai_feedback/eval/answer.md
``` It reaches production Qdrant over an SSH tunnel to the gRPC port, only ever reads (a gRPC
allow-list, tested against a real Qdrant), and caches the question embeddings it pays for — see
[`Tools/GeoClubBot.RetrievalProbe/README.md`](Tools/GeoClubBot.RetrievalProbe/README.md).

## Architecture

The codebase follows **Clean Architecture** with ports-and-adapters:

```
Domain (entities, domain events)
  ↓
Application (use cases, input/output port interfaces)
  ↓
Infrastructure (EF repos, Quartz jobs, Discord adapters)
  ↓
API + Discord (controllers, slash command modules)
```

### Solution Projects

| Project | Role |
|---|---|
| **GeoClubBot.API** | ASP.NET Core host, DI setup, controllers, Program.cs entry point |
| **GeoClubBot.Domain** | Entities (Club, ClubMember, GeoGuessrUser, etc.) with domain events via MediatR |
| **GeoClubBot.Application** | Use cases as MediatR handlers; input ports (use case interfaces) and output ports (repository/service interfaces) |
| **GeoClubBot.Infrastructure** | EF Core DbContext + repositories, Quartz scheduled jobs, AI adapters (`OutputAdapters/AI/`) |
| **GeoClubBot.Discord** | Discord.Net interaction modules (slash commands), Discord output adapters |
| **Configuration** | Strongly-typed config classes validated with `.ValidateDataAnnotations().ValidateOnStart()` (cross-section checks use `IValidateOptions`: `WebsiteConfigurationValidator` lives here, `ActivityRulesOptionsValidator` in Application because it needs the activity-kind enum) |
| **Constants** | Config keys, string constants, component IDs |
| **Extensions** | Helper extension methods |
| **Utilities** | General utilities |
| **QuartzExtensions** | `ConfiguredCronJobAttribute` for declarative cron job registration |
| **GeoClubBot.MockGeoGuessr** | In-process fake GeoGuessr API + single-page HTML UI for local dev (gated by `GeoGuessr:UseMock`) |
| **GeoClubBot.Tests** | xUnit unit + Testcontainers-backed integration tests |

> **Namespace gotcha**: assembly names are `GeoClubBot.*` but several projects set a short
> `RootNamespace` — Application → `UseCases`, Domain → `Entities`, Infrastructure → `Infrastructure`.
> `Configuration`, `Constants`, `Extensions`, `Utilities`, `QuartzExtensions` use their own names;
> only `GeoClubBot.Discord` keeps the `GeoClubBot.` prefix. Match the existing `using`s, not the folder.

### Key Patterns

- **Use Cases**: Each use case is a MediatR request (`ICommand`/`IQuery` record, from `Application/Abstractions/`) plus an `IRequestHandler<,>` handler, co-located per feature in `Application/UseCases/<Feature>/` (optional FluentValidation validators under `Validators/`). Handlers and validators are **auto-registered** via assembly scan (`IUseCasesAssemblyMarker`) in `Program.cs` — no manual DI.
- **Repositories**: Output-port interfaces (`IXxxRepository`) live in `Application/OutputPorts/Repositories/`; EF implementations (`EfXxxRepository`) in `Infrastructure/OutputAdapters/Repositories/`, registered in `PersistenceModule`. Handlers inject the repository interfaces directly.
- **Unit of Work**: `IUnitOfWork` / `DbUnitOfWork` exposes only `SaveChangesAsync()` (it does **not** aggregate repositories); the MediatR `UnitOfWorkBehavior` calls it to commit after each command.
- **Domain Events**: `BaseEntity` collects domain events; `GeoClubBotDbContext.SaveChangesAsync` dispatches them via MediatR.
- **Refit HTTP Client**: `IGeoGuessrClient` is a declarative Refit interface for the GeoGuessr API, with Polly resilience (rate limiting, retry, circuit breaker) configured in `ResiliencePipelines.cs`. Refit 17's clients are source-generated (`RestService.ForGenerated`) and read JSON only through `GeoGuessrJsonContext` / `OpenRouterJsonContext` (#533; there is no `Refit.Reflection`): a new request or response type of `IGeoGuessrApi`/`IOpenRouterApi` needs its `[JsonSerializable]`, or the call throws at run time. The contexts keep Refit's default options (camelCase, case-insensitive reads); tests reading captured GeoGuessr JSON use `GeoGuessrJsonContext.Default.Options`, and `RefitGeoGuessrClientTests` pins every URL the client sends.
- **Quartz Jobs**: Jobs use `[ConfiguredCronJob("ConfigKey:Schedule")]` attribute for auto-discovery. Located in `Infrastructure/InputAdapters/Jobs/`.
- **Discord Interactions**: Slash command modules in `Discord/InputAdapters/Interactions/<Feature>/` (feature subfolders mirroring `Application/UseCases/`), auto-discovered via `InteractionsAssemblyMarker` — no manual registration. Output adapters in `Discord/OutputAdapters/` implement interfaces from `Application/OutputPorts/Discord/`.
- **Confirmations** (#657; `Interactions/Confirmations/`): anything that deletes or ends something for good asks
  first, privately, with Yes / Cancel, through `IConfirmationPrompts.AskAsync` (5 minutes, the asker only, roles
  and permissions checked again; the action runs in the button's scope). What a command can take back (revoking
  a strike, retiring a quiz question) does not ask; only `strike revoke-all` is typed. The question names what
  goes and says it can't be undone; mark the command with `HelpDetailAttribute.AsksFirst`. The dashboard follows
  the same rule and wording through `useConfirm.ts`.
- **Bot manual** (`/help`, `/manual`, #81; `Interactions/Help/`): there is no command reference document.
  `BotManual.Build` reads the loaded modules — names, descriptions, `[Summary]` parameters (optional and
  defaults shown automatically), permissions (Discord's registered ones plus `RequireUserPermission`) — and
  the `Help*` attributes: `[HelpFeature(key)]` on each module (one per key also gives emoji, title, summary,
  order and `ShownWhen`), `[HelpSection]` prose above the commands, `[HelpDetail]` for what a 100-character
  description cannot hold, `[HelpShownWhen]` for commands behind a setting, `[HelpShortcutFor]` to pair a
  right-click command with its slash twin. `BotManualService` (singleton) filters per member: features whose
  setting is off and commands the member may not run are left out (`HelpToggle` is read from the options
  classes). `HelpFormatter` (pure) renders the overview, the feature menu and pages split between entries;
  mentions are clickable from the guild's command ids, read once. A public `/help`'s menu answers each
  picker privately. Failed commands' replies point to their page (`HelpHint`). `BotManualTests` fails on a
  command without a feature or a parameter without a description.
  One set of terms in every text people read (#647), explained in `MyActivityModule`'s help section: *XP*, *rule XP*,
  *weekly check*, *club mission*, *daily claim* (code: claim cycle), *member*. "Points" only in the quiz and country challenges.
- **Random draws** (`/random`, `RandomDraws:Enabled`, #2; `Interactions/RandomDraws/`): country (all of
  `IsoCountries`, or `coverage-only` from `DrawableCountries`' built-in list read from PlonkIt's sitemap,
  overridable by `StreetViewCountryCodes`; each links to its PlonkIt guide), number, coin, dice, pick,
  shuffle for everyone; member (one club or "All our clubs", `DrawClubAutocompleteHandler`), voice, role
  (up to 5, any/all) and teams behind `RequireUserPermission(ManageMessages)`. The draws are the pure
  `RandomDraw` (no repeats within a draw, teams at most one apart); bots and deafened voice users are
  never drawn; results are public unless `private`, and are sent with `AllowedMentions.None`, never pinging.
- **Club XP activity kinds**: GeoGuessr's club activity feed labels each entry with a numeric
  `type`: 4 = daily challenge / duel (the streak, 20 XP), 5 = board mission (20 XP, credited to the
  **claimer** only), 6 = board-clear bonus (100 XP, to whoever finished the board's last mission),
  3 = club challenge (0 XP). Types 1/2 (daily/weekly mission) ended on 2026-09-23. Several sources
  share an XP amount, so `ClubActivityKindClassifier` (`Application/OutputPorts/GeoGuessr/`) is the
  only place that decides; call `IsDailyChallenge` / `IsBoardMission` / `IsBoardClearBonus` rather
  than comparing `XpReward`. `ClubXp:UntypedXpFallback` only maps untyped entries (empty by default).
- **Club mission board**: `GET /v4/missions/club/board` (and `/previous`) has no club id — it answers
  for the club of the token's account, so it is always read through `CreateClient(clubId)` with that
  club's own `NcfaToken`, via the cached `IClubMissionBoardReader` (it warns when no claimer belongs to
  the club). Helpers on a mission are only user ids of whoever pressed "help out" — nothing proves they
  contributed, so helps never count towards anything and are shown as unverified. The claim day comes
  from the board's `you.nextDayAt` (`MissionBoard:ClaimResetTime*` is only the fallback).
- **Mission claim times** (`MissionClaimTracking`, on by default): GeoGuessr serves only the current and
  previous board, and the feed's type-5 entry has no claim time, so `MissionClaimRecorderJob` copies every
  claim (claimer, `claimedAt`, `completedAt`) into `MissionClaims`, keyed by `(ClubId, PeriodStart,
  MissionId)`. `MissionCompletionStats` turns them into the average claim-to-completion time (completed
  missions only), the claims whose week ended unfinished, and the age of the claim still held. Views with a
  period of their own (last N days, current check period) use it; the weekly report uses
  `MissionClaimTracking:AverageWindow` (default 14 days), since a one-week check window is too short to judge
  habits. Claims count when they were *claimed* within the period; the open claim is shown whenever it was
  made, so reads reach one board week further back. Shown in the activity embeds, the dashboard and — with
  `ActivityChecker:MissionCompletionSlowestN` — the weekly report. History starts at deployment.
- **Board change alerts** (`MissionBoardNotifications`, on by default, #504): `/club-stats board-alerts`
  (also the 🔔 button under `/club-stats board`, 🔕 under each DM) subscribes a **linked** member, every new
  board or only the next one, to a DM when their club's next board is unlocked or a new week starts. The club
  is read at each change (`MissionBoardSubscriptions` is keyed by Discord user). `NotifyMissionBoardChangesCommand`
  runs after every pushed board update and on `Schedule` (15 min safety net); the pure
  `MissionBoardChangeDetector` compares with `ClubMissionBoardObservations` (only ever moves forward, stored
  before any DM, first look stores silently). Members who already claimed this claim cycle are skipped; a
  one-time subscription ends only with a DM actually sent.
- **Member private channels**: each linked club member gets a channel only they, the bot and
  `MemberPrivateChannels:AdminRoleIds` (plus Administrators) can see. Discord caps a category at 50
  channels, so the bot creates categories **per club** itself (`{club} – Private`, then `… 2`) once one
  holds `MaxChannelsPerCategory` (45), remembered in `MemberPrivateChannelCategories` (not found by name);
  a club's category header is visible to its club role and the admin roles. Empty overflow categories
  (number ≥ 2) are deleted. A club switch moves the channel; a leave archives it into `ArchiveCategoryId`,
  as does an unlink (an admin's or a server leave, `AccountUnlinkReason`, #544; the notice says which, and it
  expires even while the member is still in a club), and a full archive deletes the longest-archived channel. Everything that picks a category goes through
  `MemberPrivateChannelManager` under `PrivateChannelPlacementLock` (not re-entrant — a holder never sends
  another locking command), on one REST-read `PrivateChannelPlacement`. `ReconcileMemberPrivateChannelsCommand`
  (after the start-up sync when `ReconcileOnStartup`, and `/private-channels-admin reconcile`, dry run by
  default) moves channels where they belong, recreates missing ones and rewrites permissions that differ
  from `PrivateChannelAccessPolicy`; it is how the old single category was migrated. Tests use
  `TestDoubles/FakeDiscordChannels`, which `MediatorTestHost` registers by default.
- **GeoGuessr club socket** (`GeoGuessrSocket:Enabled`, on): one WebSocket per club with its own token,
  topic `club:<id>`; joins/leaves are applied from the pushed payload (fallback: full roster sync),
  `ClubUpdated` level/name, board updates record claims. Batched 10 s by `ClubEventBatcher`, planned by
  the pure `ClubEventPlanner`, applied by `ApplyClubEventsCommand`. Every membership writer holds
  `IClubMemberSyncGate` from roster read to save. The club frames were read from GeoGuessr's client
  code, not observed — verify with the API probe's `socket` command. See
  [`Documentation/GeoGuessrSocket.md`](Documentation/GeoGuessrSocket.md).
- **Club chat forwarding** (optional, `ClubChatForwarding:Enabled`): the message command "📢 Send to club
  chat" (hidden from non-administrators; `AdminRoleIds` re-checked in `ClubChatForwardingAccess`) opens a
  form built per message with `ModalBuilder`: the text as plain text (`DiscordTextFlattener`, pure) put
  into `Template`, a checkbox per club (`ForwardChat: false` leaves a club out), how many messages it
  takes and earlier forwards of the message (`ClubChatForwards`). GeoGuessr cuts chat messages to 300
  characters and keeps only 4 line breaks (later ones become spaces, #502), so `ClubChatTextSplitter`
  numbers parts `(1/n)` within both limits, and echoes are matched with whitespace collapsed. The send is a `ChatMessage` frame on
  `chat:Club:TextMessages:<clubId>` with the club's own token, on its live socket (`ClubChatChannels`)
  or a connection of its own; each part waits for GeoGuessr's echo and nothing is ever resent. The club
  topic is unverified live. See [`Documentation/GeoGuessrSocket.md`](Documentation/GeoGuessrSocket.md).
- **Club applications** (optional, `ClubApplicationNotifications:Enabled`): `CheckClubApplicationsCommand`
  polls `GET /v4/clubs/{id}/applications` with each club's own token (GeoGuessr answers **404** unless that
  account has `ManageApplications`) and posts new applicants to one channel, pinging only the configured role.
  Items carry no application id, date or message, so `(ClubId, UserId)` is the identity: the record is
  deleted once the applicant leaves the pending list, which makes a re-application announce again. A failed
  read prunes nothing. Clubs opt out with `NotifyApplications: false` on their `GeoGuessr:Clubs` entry.
  Notify-only: the bot never accepts or rejects.
- **Weekly activity rules**: the check reads the activity feed for its window (last check → now,
  capped by `ActivityChecker:MaxFeedLookback`) and judges it with `ActivityRules`/`ActivityRuleEvaluator`
  (`Application/UseCases/ClubMemberActivity/Rules/`): per-kind minimum counts (`Requirements`, e.g.
  6 streak days + 2 board missions) plus an optional minimum **rule XP** (`RuleXp`: excluded kinds and
  per-week caps, so the board bonus and missions beyond 3 don't count). Targets scale down for members
  who joined mid-week or were excused. Each new history snapshot records the interval's rule XP, and
  averages (report, dashboard leaderboard, swap suggestions, MVP) use it, falling back to the raw XP
  difference for older snapshots. Kind names in config are validated at start-up.
  The report mentions (and may ping) only linked members who got a strike in this check; the formatter
  splits it with `ListMessages` and names the allowed ids per message.
- **Strike messages** (#635): `NewStrikeNotifier` tells a linked member about a new strike (weekly check, `AddStrikeCommand`)
  in their private channel, mentioning them, or by DM when they have none, are in no club or the post fails,
  naming the missed requirements as the reason, always after an explicit `SaveChangesAsync` and never throwing; `GetMemberStrikesAndExcusesQuery` is what members see of
  themselves (`/my-activity strikes`, `GET me/strikes`).
- **Result type**: Use cases return `Result<T>` / `Error` (`Utilities/Result.cs`) instead of throwing for expected failures. `Error.Type` (`ErrorType.NotFound`, `Validation`, `Conflict`, `Forbidden`, `Unauthorized`, `Unexpected`) is mapped to HTTP status codes by the `ResultExtensions` middleware in `GeoClubBot.API/Middleware/`.
- **AI assistant** (optional, `AI:Active`): retrieval first, then optional tool calls. The question goes
  out with its retrieved excerpts and three tools declared — `search_guides`, `read_guide`,
  `species_range` (`Application/UseCases/AI/Tools/`). The loop is `AiAnswerLoop` (scoped): tools only on
  a tool-capable chain without the fallback router, one embedding per round's searches, each further
  call claimed from `IAiBudgetRepository` before it is made, at most `AI:Tools:MaxToolRounds` (2)
  rounds, then a call with `tool_choice: none` plus an "answer now" user message. A reply that writes a
  tool call as text (`ToolCallMarkupDetector`, `ai.tool_call_markup`) is never posted: it goes to the
  no-tools rescue (every excerpt gathered, single-shot prompt), as does a failed later call. Tool
  excerpts go into `ExcerptLedger` (capped at [99], what `CitationResolver` reads), so they are cited
  like retrieved ones. `AnswerToolbox` (singleton) never throws: bad arguments become a message to the
  model (`ToolArguments`). species_range is `ISpeciesRangeReader` → `GbifSpeciesRangeReader` (named
  HttpClient `Gbif`, successes cached 24 h). Each tool's "when to call" lives in its description;
  `AnswerTools.SystemPrompt` holds only what applies to all of them. Because the model never called
  species_range on its own, `PlantRangeLookAhead` (singleton) asks GBIF up front, in parallel with
  retrieval, when `PlantRangeQuestion` reads a question as "where is X found", and puts the plant's
  countries first among the excerpts; a question naming one country ("where in the US…") is counted
  within it when GBIF holds `MinRecordsInCountry` records there, and that excerpt follows the guides.
  Either comes with a map (`ISpeciesRangeMap` → `GbifSpeciesRangeMap`: GBIF's base and density tiles
  composed with SkiaSharp, framed by `SpeciesMapPlan`/`CountryBounds`, stored in the image relay), which
  makes the excerpt a picture. A common name that is no species falls back to its genus ("cholla").
  A screenshot's plant is named by **Pl@ntNet** (`IPlantIdentifier` → `PlantNetPlantIdentifier`, named
  HttpClient `PlantNet`, free 500/day, nothing sent without `AI:Tools:PlantIdentification:ApiKey`) through
  `PlantIdentificationLookAhead`, only when `PlantIdentificationQuestion` reads the question as "what
  plant is this" and a picture is at hand (the message's — up to 5, as views of one plant — or the
  branch's latest); the candidates lead the excerpts, a best match over `MinConfidence` goes on to the
  GBIF range and map, "no plant" becomes an excerpt saying so, and a spent allowance becomes an
  `AiAnswer.Notices` line under the answer. Where the member says the screenshot was taken (#485) weighs
  the candidates: `ScreenshotPlaceReader` (pure) reads coordinates/Maps links, towns (GeoNames
  `cities15000`, `GeoNamesPlaceDirectory`, downloaded once), regions (Natural Earth) and countries
  (`IsoCountries.Gazetteer`, not the index's) from the question, then the branch; `GbifPlantRecordCounter`
  counts all 30 candidates in one search by a `taxonKey` facet (synonym keys included — not `speciesKey`);
  `PlantLocationWeighting` (pure) multiplies each image score by (records near + 1)^0.5, ×0.1 when the
  country never recorded it. Pl@ntNet's own regional floras are deliberately not used: they only filter
  the same scores and omit planted trees (no eucalyptus in Brazil). A follow-up that only says where
  is weighed again (identification cached by picture). Probe: `plant <pictures> --question …`.
  While an answer is made, each step reports to the ambient `AiProgressLog` (`AiProgress.Step`, an
  `AsyncLocal` set by `AiProgress.Track`, a no-op when nothing tracks), which `AiProgressReporter` shows
  as a status reply under the question, deleted once the answer is posted (`/ai review`: its ephemeral
  reply); `AI:Progress`, #481.
  After an answer, `RegionLocator` finds the first-level regions it names (`RegionMention`, pure; the
  country from the gazetteer) in Natural Earth's admin-1 boundaries (`NaturalEarthRegionBoundaries`,
  40 MB GeoJSON downloaded once into `AI:Tools:RegionMap:DataDirectory`, warmed at start-up) and
  `RegionMapDrawer` attaches a map of the country with them coloured in (GBIF tiles, framed by
  `SpeciesMapPlan.ForCountry`), numbered after the last source; the model's own `region_map` tool
  shades regions by a share per region. `/ai review [link] [private]` (`ReviewRoundsCommand`, `AI:RoundReview`; public unless `private`, #651)
  reads what `ReviewLinks` (pure) finds: a challenge (highscores read with the main club's account, the
  member's game by their linked account), any single game (`IGeoGuessrClient.ReadGameAsync`,
  `/v3/games/{token}`, readable by any account; a `results/` link or bare token is tried as a game first),
  or a Google Maps Street View place (`StreetViewLink`, pure; `maps.app.goo.gl` followed by
  `GoogleMapsLinkResolver`, Google hosts only). A game not `finished` is refused (its last round is on
  screen). It places rounds and guesses (`streakLocationCode`, else `IRegionBoundaries.LocateAsync` point in
  polygon, the nearest region within 0.1° for a point off the coarse coastline; a guess's own code is
  always null), searches the guides for each round's clues (`RoundClueFinder`: country, roads, poles, the
  contrast with the guess, the region; one embedding request), and has a free vision model check each
  round's views against them (#480, `ClueSightCheck` + `ClueSightPrompt`, pure: a numbered checklist, one
  request per round, all claimed up front because the budget's DbContext takes no parallel writes; views
  from Google's free thumbnail endpoint, `GoogleStreetViewImagery`, browser User-Agent, the fixed view for
  NMPZ else four quarter-turns, `StreetViewAngles`). `ReviewExcerpts` (pure) offers only what each round was
  seen to show plus a few clues to look for, and the model is asked once through `AiAnswerLoop` **without
  tools** (`AnswerRequest.AllowTools`), told easy country-wide clues first for a missed round
  (`RoundReviewPrompt`, pure); each round's best view is posted, linked to Google Maps. A Street View link
  in a question goes through the same check (`StreetViewLinkLookAhead`, after the search, not beside it).
  The highscores' round/guess fields were read live on 2026-11-13 (`ChallengeResultRoundDto`, `panoId`
  hex-encoded → `GeoGuessrPanoId`), `/v3/games` on 2026-11-21 (same shape). Optionally **GeoNN**
  (`AI:RoundReview:StreetViewGuesser:BaseUrl`, empty = off; `IStreetViewGuesser` → `GeoNnStreetViewGuesser`,
  `POST /api/predict` of GeoNN's `play.py` on a GPU machine) reads each round's panorama as the game showed
  it, and its likeliest countries tell the model how plainly the round showed its country, never a source.
  Close-ups for the check (#696, both off until measured): `SightCheck:RoadCloseUps` (fixed) and `StreetViewGuesser:Areas`
  (where GeoNN's guess rests; rounds then asked one by one), kept inside a no-rotate round's view by `StreetViewAngles.CloseUps`. The **clue of the day** (`AI:ClueOfTheDay`, off until a channel
  is set; `AiClueOfTheDayJob` on `AI:ClueOfTheDaySchedule`/`TimeZone`, `/ai clue-now`) posts one
  `ClueSampler` draw not posted within `NoRepeatDays` (`AiCluePosts`), the first a free vision model approves
(`ClueOfTheDayCheck` + `ClueOfTheDayCheckPrompt`, pure, #555: no icon, shape or map alone; it writes an
explanation posted above the guide's quoted words; rejections recorded with `RejectedReason`; at most
`Check:MaxCandidates`; posted unchecked when no model or allowance; an
explanation giving a road number the guide does not, usually Google's overlay label, is dropped, and the guide's
other pictures of the same words come along, `ClueCompanions`, #606), as an `AiAnswer`
  (`ClueOfTheDayPost`, pure) through `IAiChannelPublisher` → `DiscordAiChannelPublisher`, which reuses
  `AiConversationGateway.PostAsync` without a message to reply to. Weak retrievals (`WeakRetrieval`, pure:
  nothing found, nothing from the one country the question names, nothing cited) are recorded as asked in
  `AiRetrievalGaps`; `/ai gaps` (`ReadKnowledgeGapReportQuery`, `AI:KnowledgeGaps`) groups them with 👎
  answers by country and topic, and `AiKnowledgeGapReportJob` prunes them and optionally posts the report.
  `/ai quiz [country] [difficulty] [lesser-known]` (`StartQuizRoundCommand`, `AI:Quiz`, #491) posts a
  picture with four answer buttons. Each picture was rated once by a free vision model
  (`QuizPictureRater`/`QuizRatingPrompt`, pure: giveaway or too vague → no question; difficulty; the model
  writes the 3 wrong answers), stored in `AiQuizItems` by chunk id and content hash, by
  `AiQuizRatingJob` (own budget share) or on the spot when nothing rated fits. The model also flags maps
  (never asked), copies the picture's writing and names the guide's lesson (country/region/neither, #538) and writes a "how to tell" line per question, shown above the guide's words (#583), and a line per wrong answer on what would have pointed to it, shown in a wrong verdict and the reveal (#584), and tags its topic from a fixed list (`AiQuizTopic`, `/ai quiz topic:`, #581);
  the bot checks the writing itself (`QuizPictureText`, pure: any country, the domain, the country's own
  towns and regions via `KnownPlaceDirectory`, million-cities) and asks only what the lesson is about.
  A small map set over the photo's edge (most PlonkIt regional pictures, #625) is found by its transparent margin without
  a model (`IInsetMapDetector` → `SkiaInsetMapDetector`; one inside the photo by the model's *Inset map* line): only the
  clue question is asked, such pictures are rated last, and rated ones lose the other questions when drawn (`WithholdAsync`). No
  country chosen draws "which country" and "where in X" together; a country chosen asks "where in X"
  (regional clue) else "what here is typical of X". Difficulty follows the share of right guesses once
  `AI:Quiz:Learning:MinGuesses` were made (`AiQuizDifficultyLearning`, counted from the stored guesses).
  Everyone guesses once (`AiQuizRounds`, `AiQuizGuesses`, points 10/20/30 by difficulty, a wrong one −3/−7/−10, `AiQuizScoring`, #588; a right one falls to half by the reveal after `Speed:FullPointsSeconds`, `AiQuizSpeedRule` stored per round, #578; the answer reaching 5/10/20 right in a row scores half again, each guess storing its `Streak`, #587); 🚩 reports retire a question for good (`AiQuizRetiredQuestions`, apart from the rating) at an admin's or `Reports:MembersToRetire` members' word, #582; `/ai quiz-admin review` walks reported then unreviewed questions (Keep / Retire / Next) or the retired ones (Reinstate), #585; `/ai quiz count:N` runs a series (`AiQuizSeries`, drawn up front, later rounds `IsQueued`; `AiQuizSeriesJob` every 5 s reveals each after `Series:QuestionSeconds` and posts the next, then a series scoreboard; one per channel, stopped by its starter or an admin), #576; the daily question (`AI:Quiz:Daily:ChannelId`, `AiQuizDailyJob` on `AI:QuizDailySchedule`/`TimeZone`, `DailyDate` unique, revealed when the next is due, medium else easy, daily streak computed by `AiQuizDailyStreak`), #577; `/ai quiz-stats [user]` (`QuizStats.Of`, pure: accuracy by country, region, topic, most missed, confusions), #586; `/ai quiz-practice` (ephemeral rounds with `PracticeUserId`, no guesses stored; `AiQuizPracticeCards` queue fed by every miss, back after 1/3/7/21 days, `QuizPractice.RecordAsync`), #579; `/ai quiz kind:which one` (`QuizLookAlikeQuestion`: a rated picture of X and its 3 nearest of other countries by the stored image vector, `IKnowledgeIndex.ReadLookAlikesAsync`, composed 2×2 A–D by `SkiaQuizPictureComposer`, confirmed by one vision request `QuizLookAlikeCheckPrompt`, never practised), #580; the asker/admins
  reveal, or `AiQuizRevealJob` after `RevealAfterMinutes`; `/ai quiz-scores` is the leaderboard (all time
  + rolling days).
  A question asking for something new (`LesserKnownQuestion`: "not on PlonkIt", "a clue I don't know
  yet", and follow-ups on such a branch) is searched without PlonkIt (`KnowledgeQuery.ExcludedSourceType`),
  and `MainGuideOverlap` marks every excerpt PlonkIt has a tip like, by the index's stored vectors
  (`IKnowledgeIndex.ReadNearestOfSourceAsync`, no embedding request; the bar was measured, see the guide).
  One that names nothing to look for (`LesserKnownQuestion.NamesNoSubject`: every word is one a request
  is made of) is led by picture clues drawn at random (`ClueSampler` → `IKnowledgeIndex.SampleAsync`),
  since a search has only its wording to go by. Ports live in
  `Application/OutputPorts/AI/` (`IChatModelClient`, `IEmbedder`, `IKnowledgeIndex`,
  `ISourceExtractor`), adapters in `Infrastructure/OutputAdapters/AI/`. Conversations are a tree of
  Discord reply edges, so sibling branches stay independent; each answer turn stores the chunk ids it
  was offered and cited and its tool calls, and a follow-up is re-offered the excerpts its parent cited
  first (`CarriedExcerpts`, read back by id). Chat services and the vector index are registered **even when the feature
  is off** — MediatR's assembly scan picks up every Application handler regardless, so the container
  must be able to construct their dependencies or start-up validation fails. Guide images from hosts
  that refuse unattended clients are copied during indexing and served from
  `/api/v1/ai/images/{hash}` — content-addressed, anonymous, and strictly not a proxy — but are sent
  to the embedder **inline**, so indexing never depends on the provider reaching this host. Answers
  likewise **upload** relayed pictures found on disk (`AiAnswerPicturePlanner`, pure; embeds point at
  `attachment://` files; at most 10, with per-answer and per-picture caps; a failed upload falls back to
  links) instead of linking them. A relayed link still shown (file missing, over a cap) is rebased onto
  the current `PublicBaseUrl` (`RelayedImageUrl.Rebase`). The relay route and URL parsing live in
  `RelayedImageUrl` (Application/OutputPorts/AI), shared by the relay, `AiImageController` and the
  Discord side; keep them off `IImageRelay`, whose substitute in the integration host would answer `""`. In the
  OpenRouter resilience pipeline, retry must stay *outside* the rate limiter (every attempt takes a
  token); `OpenRouterResiliencePipelineTests` pins this. Refit takes a response at its headers, and
  OpenRouter opens a completion's at once and pads it while the model works, so no timeout bounded the
  body (57 minutes, once): `ResponseBodyDeadlineHandler` (Infrastructure/OutputAdapters/Http) reads it
  inside the client, *outside* that pipeline so it is never retried, and gives up
  `AI:ResponseTimeoutSeconds` (90, the user's choice) after the headers — `ai.model_timed_out`, the
  head's failure alone, retried against other models however slow it was; `OpenRouterHttpClientsTests`
  pins the registration. The fallback router `openrouter/free` picks a
  **random** free model (safety classifiers and 2B models included) and cannot exclude any, so chains
  reach it only when too few vetted models qualify; every answer is screened
  (`GuardrailVerdictDetector`, `IChatModelCatalog.IsUnfitToAnswer`, `ToolCallMarkupDetector`,
  `GarbledTextDetector` for token soup: words that change alphabet half-way, which never marks the
  model unfit) and a failed or unusable first chain is retried once against untried models. The ranking
  (`ChatModelSelector`) leads with effective model size, √(total × active), parsed by
  `ModelParameterCountParser`; it drops models below `MinEffectiveParametersBillions` and models whose
  provider uptime (public `/models/{id}/endpoints`, read through the separate `OpenRouterHealth` client
  with no circuit breaker) is below `MinProviderUptimePercent`. `OpenRouterFailureClassifier` reads
  error bodies: a 403 "agentic harness" on the head is `ModelGated` (excluded until restart), an
  upstream shared-pool 429 is `ModelRateLimited` (head demoted, never waited out). A 403 "not available in your
  region" names only the provider (#557): the client finds the chain model served by that provider alone
  (public endpoints route), keeps it out until restart (`IChatModelClient.RefusingModelIds`, read by the
  catalog) and reports `RequestFailed`, so untried models are asked. Model citations are
  rewritten by `CitationResolver` into one `[n]` numbering, pictures included; each cited excerpt's
  pictures are a gallery of their own in `AiAnswerFormatter` (Discord merges embeds sharing a link into
  one of at most four, so galleries are told apart by `?_=n` before the fragment), titled by the
  excerpt's label and captioned by `PictureCaption`; text is numbered per link
  **and** section label (`KeyOf`), labels are cleaned at answer time by `SectionLabel` (which the Docs
  extractor also uses to reject non-headings), and `CarriedExcerpts` recovers the reader's numbers by the
  same rule. Retrieval fuses its per-vector searches client-side
  (`KnowledgeHitFusion`: weighted RRF plus collapsing of identical texts, a copy's picture kept only from
  the same link and section) because Qdrant 1.15 cannot weight RRF; the weights were measured on
  production — see the guide before changing them. Retrieval follows the conversation:
  `RetrievalQueryComposer` (Application/UseCases/AI/Retrieval/) searches a follow-up by its branch too,
  all wordings in one embedding request; countries named (matched by `CountryGazetteer` against the
  index's country names, cached by the singleton `KnowledgeCountryDirectory`) are a soft boost through
  country-filtered twin lists, while `KnowledgeQuery.Country` stays `/ai search`'s hard filter. The
  optional query planner (`RetrievalQueryPlanner`, `AI:Retrieval:QueryPlanner`, **off** by default,
  paused after a timeout by the singleton `QueryPlannerPause`) costs one chat request. Google Docs are
  read from their mobile page (`GoogleDocSourceExtractor` → `GoogleDocHtml`, pure): pictures fetched one
  by one, sections nested as the headings are, a picture captioned by the words around it, which are
  then no chunk of their own; the archive and text exports are only its stand-ins. Ingestion
  classifies fetch failures through `SourceFetch` (codes in `SourceExtractionErrorCodes`): 404/410 and
  Google's 401/403 become `KnowledgeSourceStatus.Unavailable`, rechecked after
  `AI:Ingestion:UnavailableRecheckDays` (a second "gone" sweeps the chunks); a guide site's 401/403, a
  429 or an open circuit (`HostRefusedRequestException`) leave the source untouched and skip that host
  for the run. An embedding failure that is not a rejection (unreachable, overloaded, open circuit) leaves the
  source untouched too, and `AI:Ingestion:MaxConsecutiveEmbeddingFailures` (3) such texts in a row end the run;
  the first open-circuit refusal of a run's text is waited out (`OpenRouterConfiguration.CircuitBreakDuration`)
  and sent again. Pictures never end it: one refused unsent (`EmbeddingErrorCodes.NotSent`), or that many sources
  in a row with every picture failed, makes the rest of the run index text only, pictures owed, passing over
  sources due only for pictures (`IsDueOnlyForPictures`). The queue takes sources missing from the collection
  searched (never indexed, Pending, another model) before those owed pictures. A run the provider cut short is
  run again the same day by `KnowledgeIngestionRetryJob` (`AI:IngestionRetrySchedule`, `MaxRetryRunsPerDay`,
  in-memory `IngestionRetryTracker`). The schedule lives in one place, `KnowledgeSource.NextAttemptAtUtc`, read by the queue
  and `/ai sources`; `/ai source-retry` re-queues. Answers
  can be rated (👍/👎 reaction, or a message context menu for a written comment); a rated conversation
  is **copied** into `AiAnswerFeedbacks`/`AiFeedbackTurns`, which the conversation retention sweep
  never touches — that copy is the only permanently stored conversation. Pictures whose only words
  are a heading (`PictureWords.IsOnlyAHeading`, stored as `captionWanted`) are described by a free
  vision model (`CaptionPicturesCommand`, `PictureCaptionJob` before the ingestion run,
  `/ai describe-pictures`; own share `AI:Captions:MaxDailyBudgetPercent`, resumable, re-done when
  `AI:Captions:Version` rises): the description is stored as `generatedCaption`, embedded with the
  text, shown to the model marked as not the guide's words, to members only under a picture the guide
  says nothing of (`ShowToMembers`), and kept across a re-ingest. `KnowledgeHit.IsUndescribedPicture`
  is the test for "the model can say nothing about this picture"; `IsHeadingOnlyPicture` only says
  what the guide wrote. See [`Documentation/AiGuide.md`](Documentation/AiGuide.md).
- **Country challenges** (optional, `CountryChallenges:Enabled`): themed weekday challenges configured in
  a hand-edited JSON file (`CountryChallengesConfig.example.json`) that is re-read on every run.
  `CountryChallengePlanResolver` fills inherited values (built-in → file → challenge → pool entry) and
  reports every problem with its path; a disabled challenge's problems are only warnings. Unknown JSON
  properties are errors, never ignored. `CountryChallengeMessages` renders every text for both the run and
  `/country-challenges-admin preview`, so keep them on one path. Allowed mentions are taken from the raw
  templates, never the rendered text, so GeoGuessr nicknames cannot ping. Each run phase commits before
  posting, and each is idempotent per day (unique `(ChallengeName, Date, Country)`, since `Picks` lets a challenge play several countries a day; `EvaluatedAt`; one leaderboard
  post per date), which is what makes `post-now` safe to repeat. `results-now` evaluates every pending challenge ahead of
  its due day; it and the runs share `CountryChallengeRunLock`. `ConfiguredCronJobAttribute` takes an
  optional time-zone key for this job; every other job stays on UTC. See
  [`Documentation/CountryChallengesGuide.md`](Documentation/CountryChallengesGuide.md).
- **Website stats** (optional, `Website:Enabled`, else 404): `GET /api/v1/stats` (`StatsController` →
  `GetWebsiteStatsQuery`) is the club website's only endpoint — anonymous, per-IP rate-limited
  (`website-stats`). It reads the main club and `Website:SecondClubId` live through
  `IGeoGuessrClubReader` (club's own client and Polly pipeline, `GeoGuessr:ClubCacheTimeToLive`; rank,
  total clubs and XP come from the club's `stats`) and the online count through
  `IDiscordOnlineCountReader` (REST `approximate_presence_count`, so no presence intent;
  `Discord:OnlineCountCacheTimeToLive`). Failed reads are **not** cached; a source that cannot be read
  makes its section `null`, but keys are never omitted. The body is checked by the website against a
  JSON schema (no extra keys, times ending in `Z`), so the DTOs pin every name and `updatedAt` is a UTC
  `DateTime`. There is no CORS middleware: the action sets `Access-Control-Allow-Origin: *` itself,
  because the middleware only answers requests carrying `Origin` and a CDN copy would lack it.
- **Activity guides** (`DiscordActivity:Guides`, empty by default; `GeoClubBot.API/Guides/`): each entry is a web
  app in a container only the bot reaches, shown as a tab (an iframe, `GuideView.vue`) to holders of its `RoleIds` and
  administrators; everyone else gets 404 and no tab. An iframe cannot send the bearer token, so the address holds
  an encrypted ticket (`GuideTickets`, who and which guide, 12 h) while `GuideAccess` checks the roles at every
  request. `GuideTransformer` strips the member's secrets, sets `X-Guide-User-Id` and forces `Cache-Control:
  private` (Discord's proxy is a CDN). A guide's content and name are private: never put them in this repository.
  See [`Documentation/ActivityGuides.md`](Documentation/ActivityGuides.md).
- **Release notes** (optional, `ReleaseNotes:Enabled`, #573): images carry their tag as `BOT_VERSION`
  (`IBotBuildInfo`; `/help`'s footer shows it). On the first start of a new **stable** SemVer version
  (`ReleaseNotesStartupService`, 30 s after Discord is ready, then `ReleaseNotesJob` every 30 min)
  `PrepareReleaseNotesCommand` drafts notes from the last notes published or discarded (else the previous
  tag) up to the running version: `GitHubReleaseHistoryReader` reads the public repo's `/compare`, each
  squash commit's pull request (`(#n)`) and the issues it closes (60 reads/h without `GitHubToken`; each
  pull request cached 6 h, so a big range is read over several hours), `ReleaseChangeSet` folds dependency
  bumps into a count and drops `Release x.y.z`, and the AI writes intro + New / Improved / Fixed / Behind the
  scenes (`ReleaseNotesPrompt`; commands and turned-off features from `IBotFeatureDirectory`,
  read off the bot manual). An attempt makes up to `Ai:MaxRequestsPerAttempt` (3) requests, each to a model that has
  not failed for these notes (`ReleaseAnnouncement.FailedModels`, forgiven once only the random router is left), and
  each with a time limit of its own (`Ai:TimeoutSeconds`, 240, as `AiChatRequest.Timeout`: it replaces both
  `AI:ResponseTimeoutSeconds` and `AI:OverallTimeoutSeconds`, #693). A failed attempt waits 30 min, doubling to 8 h; after `PlainDraftAfterHours`
  (24), or at once with the AI off, the draft lists the changes' titles (`ReleaseNotesText.TitleList`).
  Nothing reaches members unapproved: the draft goes to `DraftChannelId` with Publish / Edit (form) /
  Regenerate / Discard, each checked by `ReleaseNotesAccess` (admins + `AdminRoleIds`). Publishing posts the
  embed in `ChannelId` (pinging `PingRoleId` only), commands made clickable by `ReleaseNotesFormatter`.
  Discard skips the versions for good; a newer version's draft replaces an open one and covers its changes
  (`ReleaseAnnouncements`, one row per draft). `/release-notes-admin draft [from] [to]` drafts on demand
  or redoes a range. All of it runs under the static `ReleaseNotesLock`.
- **Observability**: OpenTelemetry traces + metrics (custom meters like `HandlerMetrics`). The OTLP exporter is opt-in via the `OpenTelemetry:Endpoint` config key; absent that, telemetry stays in-process. Wired in `Program.cs`. The image sets `DOTNET_EnableCrashReport=1`: a crash writes .NET 11's
  crash report (every thread's managed stack, modules, signal) to stderr, so it shows in `docker logs`.

### DI Registration

- Config options: `Configuration/DependencyInjectionExtensions.cs` → `AddClubBotOptions()`
- Discord services: `GeoClubBot.Discord/DependencyInjection/DiscordServices.cs` → `AddDiscordServices()`
- All other services: `GeoClubBot.API/DependencyInjection/ClubBotServices.cs` → `AddClubBotServices()`
- MediatR: registered from the use cases assembly via `IUseCasesAssemblyMarker`

### Database

- PostgreSQL via `Npgsql.EntityFrameworkCore.PostgreSQL`
- DbContext: `GeoClubBotDbContext` in `Infrastructure/OutputAdapters/DataAccess/`
- Migrations auto-apply on startup when `SQL:Migrate` is `true`
- Connection string key: `ConnectionStrings:PostgresDb`

### External Integrations

- **GeoGuessr API** (`https://www.geoguessr.com/api`): authenticated via `_ncfa` cookie token
- **Discord** (Discord.Net 3.20.1): bot token, slash commands, role/channel management
- **OpenRouter** (optional): chat *and* embeddings for the AI assistant, with the free model chosen
  automatically from whatever is available that day. The only external AI dependency.
- **GBIF** (optional, `AI:Tools:SpeciesRange`): the free public species/occurrence API, no key;
  read-only GETs for the `species_range` tool.
- **Embedding model switch** (#503): OpenRouter withdraws free embedding models without notice.
  `EmbeddingModelSelector` picks `EmbeddingModelId`, then `FallbackEmbeddingModels`, then (with
  `AutoSelectEmbeddingModel`) any free text+image model from `/api/v1/embeddings/models`. It moves on when a
  model answers 404 or is left out of that catalog, and learns a width of 0 with one request. The Qdrant
  collection follows the model (`IKnowledgeCollectionSource`). `KnowledgeSource.EmbeddingModel` makes
  every source indexed with another model due at once and not "unchanged". See the AI guide.
- **Qdrant** (optional): vector store for indexed guide content, using named `text`/`image` vectors
  merged with reciprocal-rank fusion. Both are gated behind the `AI:Active` flag — see
  [`Documentation/AiGuide.md`](Documentation/AiGuide.md), which also explains the free-tier request
  allowance that shapes most of the design.

## Branches and releases

- Every pull request targets `dev` (`gh pr create --base dev`), hotfixes included. `master` only
  receives `dev` through a release PR merged with a merge commit; releases are cut by pushing a
  SemVer tag. The required **Release guard** check (`.github/workflows/release-guard.yml`) fails any
  PR into `master` that would leave it different from `dev`, because `dev`'s linear history means
  anything that reaches `master` another way conflicts every later release. Recovery steps:
  *Branches and releases* in [`Documentation/DeveloperGuide.md`](Documentation/DeveloperGuide.md).

## C# Conventions

- .NET 11.0, C# 15, nullable reference types enabled, implicit usings enabled
- Closed sets of records (`ClubPushEvent`, `MemberChange`, `AiContentPart`, `EmbeddingInput`, `RecordArea`, `DecodedClubFrame`, `SocketSignal`, `AnswerToolbox.CallData`) are `closed`: a switch *expression* over one needs no `_ =>` arm, and a new case is a compile error (CS8509) wherever it is not handled. Switch *statements* are not checked, so prefer expressions. A closed type is implicitly abstract and only derivable in its own assembly.
- .NET 11 ships the `Microsoft.Extensions.*.Abstractions`, `Options` and `Hosting.Abstractions` packages in the base framework: referencing them is NU1510, an error here. Reference only what is not pruned (`Configuration.Binder`, `Options.DataAnnotations`, …).
- Conventions are enforced by `.editorconfig` (no `Directory.Build.props`): file-scoped namespaces, `using` directives **outside** the namespace, `_camelCase` private fields, 4-space indent (2 for JSON/YAML), Allman braces, `var` when the type is apparent.

## graphify

This project has a knowledge graph at graphify-out/ with god nodes, community structure, and cross-file relationships.

Rules:
- For codebase questions, first run `graphify query "<question>"` when graphify-out/graph.json exists. Use `graphify path "<A>" "<B>"` for relationships and `graphify explain "<concept>"` for focused concepts. These return a scoped subgraph, usually much smaller than GRAPH_REPORT.md or raw grep output.
- If graphify-out/wiki/index.md exists, use it for broad navigation instead of raw source browsing.
- Read graphify-out/GRAPH_REPORT.md only for broad architecture review or when query/path/explain do not surface enough context.
- After modifying code, run `graphify update .` to keep the graph current (AST-only, no API cost).
