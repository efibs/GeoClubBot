# Developer Guide — navigating GeoClubBot

This is the **"where does X go?"** guide for the GeoClubBot solution. It complements
[`CLAUDE.md`](../CLAUDE.md) (architecture overview, build/test commands) and
[`ResultConventions.md`](ResultConventions.md) (error handling).

> TL;DR: features are **vertical slices**. The code for one feature is split across
> layers by design (Clean Architecture), but within each layer it lives in a
> **folder named after the feature**. Find the slice folder, and everything for that
> feature is one of its siblings.

---

## Solution map

| Project | What lives here |
|---|---|
| **GeoClubBot.API** | ASP.NET Core host, `Program.cs`, controllers, **DI composition root** (`DependencyInjection/`) |
| **GeoClubBot.Discord** | Discord.Net slash-command modules (`InputAdapters/Interactions/`) + Discord output adapters (`OutputAdapters/`) |
| **GeoClubBot.Application** | Use cases (`UseCases/<Feature>/`) and port interfaces (`OutputPorts/`). The heart of the app |
| **GeoClubBot.Domain** | Entities + domain events. No framework dependencies |
| **GeoClubBot.Infrastructure** | EF Core repositories (`OutputAdapters/Repositories/`), Quartz jobs (`InputAdapters/Jobs/`), GeoGuessr's club socket (`InputAdapters/GeoGuessrSocket/`), DbContext, AI adapters (`OutputAdapters/AI/`) |
| **Configuration** | Strongly-typed `*Configuration` option classes |
| **Constants** | `ConfigKeys`, component IDs, string constants |
| **QuartzExtensions** | `[ConfiguredCronJob]` attribute + assembly scanning for jobs |
| **Extensions / Utilities** | Small shared helpers (`Result<T>` lives in `Utilities`) |
| **GeoClubBot.MockGeoGuessr** | In-process fake GeoGuessr API for local dev (`GeoGuessr:UseMock=true`) |
| **GeoClubBot.Tests** | xUnit unit + Testcontainers integration tests |
| **Tools/GeoClubBot.ApiProbe** | Read-only console tool that dumps raw GeoGuessr API responses ([README](../Tools/GeoClubBot.ApiProbe/README.md)) |
| **Tools/GeoClubBot.RetrievalProbe** | Read-only console tool that replays rated questions through the bot's own retrieval against the real index ([README](../Tools/GeoClubBot.RetrievalProbe/README.md)) |

### "I want to change X → go here"

| Goal | Start here |
|---|---|
| Add / edit a **slash command** | `GeoClubBot.Discord/InputAdapters/Interactions/<Feature>/` + a use case in `GeoClubBot.Application/UseCases/<Feature>/` |
| Add a **use case** (business operation) | `GeoClubBot.Application/UseCases/<Feature>/` |
| Add a **repository** (data access) | interface in `GeoClubBot.Application/OutputPorts/Repositories/`, impl in `GeoClubBot.Infrastructure/OutputAdapters/Repositories/` |
| Add a **scheduled job** | `GeoClubBot.Infrastructure/InputAdapters/Jobs/` |
| Add a **config option** | `Configuration/<Feature>Configuration.cs` |
| Add an **entity / domain event** | `GeoClubBot.Domain/` (events under `Events/`) |
| Change **error → user message** mapping | see [`ResultConventions.md`](ResultConventions.md) |
| Add a **guide source** the AI can read | `GeoClubBot.Infrastructure/OutputAdapters/AI/Extractors/` — see recipe 6 |
| Change **how the AI answers** | `GeoClubBot.Application/UseCases/AI/Conversations/` (prompt, context, orchestration) |
| Change **what the AI retrieves** | `GeoClubBot.Infrastructure/OutputAdapters/AI/QdrantKnowledgeIndex.cs` — measure first with `Tools/GeoClubBot.RetrievalProbe` (`replay`, `compare`) ([README](../Tools/GeoClubBot.RetrievalProbe/README.md)) |
| Change **how club XP activity is classified** | `GeoClubBot.Domain/ClubXpActivityKind.cs` + `GeoClubBot.Application/OutputPorts/GeoGuessr/ClubActivityKindClassifier.cs` — never compare `XpReward` at a call site: the daily challenge / duel and a board mission are both 20 XP |
| Change **the weekly activity rules** (requirements, rule XP) | `GeoClubBot.Application/UseCases/ClubMemberActivity/Rules/` (`ActivityRules` resolves config + club overrides, `ActivityRuleEvaluator` judges a member's feed entries); the check itself is `CheckGeoGuessrPlayerActivityCommand` + `ActivityCheckPhases/ActivityStatusCalculator.cs` |
| Change **anything about the club mission board** | Domain model `GeoClubBot.Domain/ClubMissionBoardWeek.cs` (claim cycle, free/open missions), read through `IClubMissionBoardReader` (`GeoClubBot.API/DependencyInjection/CachingClubMissionBoardReader.cs`, per-club token). Use cases in `GeoClubBot.Application/UseCases/MissionBoard/` (board query, stuck-mission alerts) |
| Change **the country challenges** (what the file allows, how runs behave) | `GeoClubBot.Application/UseCases/CountryChallenges/` — the file's rules live in `Configuration/CountryChallengePlanResolver.cs`, every posted text in `Rendering/CountryChallengeMessages.cs`, which the admin preview shares. See [`CountryChallengesGuide.md`](CountryChallengesGuide.md) |
| Change **what the club website gets** (`GET /api/v1/stats`) | `GeoClubBot.Application/UseCases/Website/GetWebsiteStatsQuery.cs`, wire format in `GeoClubBot.API/DTOs/WebsiteStatsDtos.cs` — the website checks it against a JSON schema, so no extra or renamed keys. Reads go through `CachingGeoGuessrClubReader` / `CachingDiscordOnlineCountReader` (`GeoClubBot.API/DependencyInjection/`) |
| Find out **what the GeoGuessr API actually returns** | `dotnet run --project Tools/GeoClubBot.ApiProbe -- activities` ([README](../Tools/GeoClubBot.ApiProbe/README.md)) — the typed DTOs drop undeclared fields, so don't read them for this |
| Change **how pushed club events are handled** (joins, leaves, club and board updates over GeoGuessr's socket) | Connection and frame decoding in `GeoClubBot.Infrastructure/InputAdapters/GeoGuessrSocket/`, what a batch does in `GeoClubBot.Application/UseCases/ClubEvents/` (`ClubEventPlanner` is pure). Check what GeoGuessr really sends with `ApiProbe -- socket`. See [`GeoGuessrSocket.md`](GeoGuessrSocket.md) |

> The AI feature has its own document: [`AiGuide.md`](AiGuide.md) covers how it works, what it costs
> to run, and what it deliberately does not do. Read it before changing anything under `AI/`.

---

## Namespace ↔ folder gotcha (read this once)

Several projects set a **short `RootNamespace`** that does **not** match the assembly /
folder name. Match the existing `using`s, not the directory:

| Project (folder) | RootNamespace | Example file → namespace |
|---|---|---|
| `GeoClubBot.Application` | `UseCases` | `UseCases/Strikes/AddStrikeCommand.cs` → `UseCases.UseCases.Strikes` |
| `GeoClubBot.Domain` | `Entities` | `Club.cs` → `Entities` |
| `GeoClubBot.Infrastructure` | `Infrastructure` | `OutputAdapters/Repositories/EfClubRepository.cs` → `Infrastructure.OutputAdapters.Repositories` |
| `GeoClubBot.Discord` | *(default)* | `InputAdapters/Interactions/Club/ClubStatsModule.cs` → `GeoClubBot.Discord.InputAdapters.Interactions.Club` |
| `GeoClubBot.API` | `GeoClubBot` | `DependencyInjection/ClubBotServices.cs` → `GeoClubBot.DependencyInjection` |

Yes — `UseCases.UseCases.<Feature>` (doubled) is correct and intentional for the
Application project.

---

## What is auto-wired (don't register it manually)

The codebase leans on assembly scanning. **You do not register these by hand:**

| Thing | How it's discovered | Marker / mechanism |
|---|---|---|
| **MediatR handlers** (`IRequestHandler<,>`) | assembly scan in `Program.cs` | `IUseCasesAssemblyMarker` |
| **FluentValidation validators** (`AbstractValidator<>`) | assembly scan in `Program.cs` | `IUseCasesAssemblyMarker` |
| **Discord modules** (`: ClubBotInteractionModule`) | `InteractionService.AddModulesAsync(assembly)` | `InteractionsAssemblyMarker` (`InteractionHandler.cs`) |
| **Quartz jobs** (`: IJob` + `[ConfiguredCronJob]`) | `q.AddCronJobs(assembly)` | `JobAssemblyMarker` (`QuartzModule.cs`) |

**What you still register by hand** (intentional — these are explicit composition seams):

- **Repositories / output-port adapters** → `GeoClubBot.API/DependencyInjection/Modules/`
  (`PersistenceModule` for repos, `DiscordAdaptersModule` for Discord adapters, etc.)
- **Config options** → `Configuration/DependencyInjectionExtensions.cs`

---

## Recipes

### 1. Add a Discord slash command

A command is a thin Discord adapter that sends a MediatR request into the Application layer.

1. **Use case** — in `GeoClubBot.Application/UseCases/<Feature>/`:
   - a request record implementing `IQuery<Result<T>>` (read) or
     `ICommand<Result<T>>` / `ICommand` (write — `ICommand` returns `Unit`), and
   - a handler implementing `IRequestHandler<TRequest, TResponse>`.
   - *(Auto-wired — no DI edit.)* Return `Result<T>` for expected failures
     (see [`ResultConventions.md`](ResultConventions.md)).
2. **(Optional) validator** — `UseCases/<Feature>/Validators/<Request>Validator.cs`
   extending `AbstractValidator<TRequest>`. *(Auto-wired.)*
3. **Module** — in `GeoClubBot.Discord/InputAdapters/Interactions/<Feature>/`:
   create or extend a class that `: ClubBotInteractionModule(mediator, logger)`,
   add a `[SlashCommand(...)]` method that calls `Mediator.Send(...)` inside the
   `ExecuteAsync(...)` helper, and sends its own errors with `FollowupErrorAsync` /
   `FollowupFailureAsync` so that only the member sees them. *(Auto-discovered — no DI edit, no manual command
   registration.)*
4. **Manual** — `/help` is read from the commands, so describe it there, not in a document:
   a clear `[SlashCommand]` description and a `[Summary(description: …)]` on every parameter
   (defaults and "optional" are shown automatically), `[HelpDetail("…")]` for what does not fit 100
   characters, and `[HelpFeature("<key>")]` on a new module (one module per key also gives `Emoji`,
   `Title`, `Summary`, `Order`, and `ShownWhen` if a setting switches the feature off). A subcommand
   that only admins may run needs `[RequireUserPermission(GuildPermission.Administrator)]`: Discord
   ignores a subcommand's own `[DefaultMemberPermissions]`. Members still see such a command in Discord's
   list, so start its description with `Admin: ` (`/help` leaves the prefix out). `BotManualTests` and
   `InteractionModuleLoadingTests` fail until all of this holds; review the wording in the former's two
   `*.verified.txt` snapshots.

Model it on `Interactions/Users/UserInfoModule.cs` or `Interactions/Club/ClubStatsModule.cs`.
**Folder choice:** put the module in the subfolder matching the use-case slice. If you only
need a new subcommand on an existing group, add a method to that group's existing module
instead of a new file.

`scripts/new-usecase.sh` scaffolds steps 1–3 for you (see [Scaffolding](#scaffolding) below).

### 2. Add a use case (no Discord command)

Same as step 1 above, minus the module — e.g. a use case triggered by a job or a
domain event. The handler is auto-registered.

### 3. Add a repository / output port

1. **Interface** → `GeoClubBot.Application/OutputPorts/Repositories/I<Name>Repository.cs`
   (namespace `UseCases.OutputPorts.Repositories`).
2. **Implementation** → `GeoClubBot.Infrastructure/OutputAdapters/Repositories/Ef<Name>Repository.cs`
   (namespace `Infrastructure.OutputAdapters.Repositories`), taking
   `GeoClubBotDbContext` via the constructor.
3. **Register it** → add one line to
   `GeoClubBot.API/DependencyInjection/Modules/PersistenceModule.cs`:
   `services.AddTransient<I<Name>Repository, Ef<Name>Repository>();`

Handlers inject the repository interface directly via the constructor.
**Note:** `IUnitOfWork` only exposes `SaveChangesAsync()` — it does **not** aggregate
repositories, so there's nothing to add there.

### 4. Add a scheduled (cron) job

1. **Job** → `GeoClubBot.Infrastructure/InputAdapters/Jobs/<Name>Job.cs`:
   `: IJob`, annotate with `[DisallowConcurrentExecution]` and
   `[ConfiguredCronJob(ConfigKeys.<Name>CronScheduleConfigurationKey)]`. Inject
   `ISender` and delegate to a MediatR command in
   `Execute(IJobExecutionContext context, CancellationToken cancellationToken)`, which returns
   `ValueTask` since Quartz 4.
2. **Config key** → add the key constant in `Constants/ConfigKeys.cs` and a cron
   expression under that key in `appsettings*.json`.
3. *(Auto-wired — `QuartzModule` scans the Jobs assembly.)* Model on
   `Jobs/DailyMissionReminderJob.cs`.

### 5. Add a config option

1. **Class** → `Configuration/<Feature>Configuration.cs` with a `public const string
   SectionName` and `[Required]`/data-annotation attributes.
2. **Bind it** → add an `AddOptions<...>().Bind(...).ValidateDataAnnotations().ValidateOnStart()`
   block in `Configuration/DependencyInjectionExtensions.cs`.
3. Inject `IOptions<<Feature>Configuration>` where needed.

### 6. Add a guide source for the AI to read

Each source family is one extractor plus one DI line. Nothing else in the ingestion pipeline changes.

1. **Extractor** → `GeoClubBot.Infrastructure/OutputAdapters/AI/Extractors/<Family>SourceExtractor.cs`,
   implementing `ISourceExtractor`: a `SourceType`, a `CanHandle(Uri)`, and an `ExtractAsync` returning
   `ExtractedChunk`s.
2. **Classify its links** → add a branch to `SourceLinkClassifier` so links of that shape are
   recognised. Refusals go through it too: returning an `UnsupportedReason` records the link with an
   explanation instead of dropping it, which is what keeps coverage reporting honest.
3. **Register it** → one `services.AddSingleton<ISourceExtractor, …>()` in
   `GeoClubBot.API/DependencyInjection/AiServices.cs`. The registry resolves by URL or by stored type.
4. **Optionally list sources** → implement `ISourceCatalog` as well if the family publishes an index of
   its own (a sitemap, a spreadsheet), so new sources are discovered rather than added by hand.

Three rules that are easy to get wrong and expensive to get wrong:

- **Local keys must be stable across re-extraction.** Point ids derive from them, so a positional key
  that shifts when the source gains a paragraph turns the next re-ingest into duplicates. Prefer an id
  the source itself publishes.
- **Keep an image attached to the prose that describes it.** A written question reaches an image
  through its caption, scoring far higher than against the pixels — see the measurements in
  [`AiGuide.md`](AiGuide.md). An image with no caption should inherit its section heading.
- **Return a `Validation` error for anything permanently unreadable** — a private document, a listing
  page, a deleted album. The pipeline records those as skipped and never retries them. An `Unexpected`
  error means "worth retrying" and is put on an exponential backoff.

Test it against a **captured response** in `GeoClubBot.Tests/Fixtures/AI/` with a substituted
`HttpMessageHandler`; extractor tests never touch the network.

---

## Scaffolding

`scripts/new-usecase.sh` generates a use case (request record + handler), an optional
validator, and a Discord command module — in the correct folders with the correct
(short-RootNamespace) namespaces.

```bash
# scripts/new-usecase.sh <Feature> <Name> <command|query> [--no-module] [--validator]
scripts/new-usecase.sh Strikes ArchiveStrike command --validator
```

After generating, fill in the request fields, the handler body, and the slash-command
signature, then `dotnet build`. See the script's `--help` for details.

---

## Naming conventions (per layer)

| Layer | Pattern | Example |
|---|---|---|
| Use case request | `<Verb><Noun>Command` / `<Verb><Noun>Query` | `AddStrikeCommand`, `ReadAllStrikesQuery` |
| Use case handler | `<Request-without-suffix>Handler` | `AddStrikeHandler` |
| Validator | `<Request>Validator` | `AddStrikeCommandValidator` |
| Repository port | `I<Aggregate>Repository` | `IStrikesRepository` |
| EF implementation | `Ef<Aggregate>Repository` | `EfStrikesRepository` |
| Caching decorator | `Caching<Aggregate>Repository` | `CachingClubRepository` |
| Discord module | `<Feature>Module` (or `<Action>Modal`) | `ClubStatsModule` |
| Quartz job | `<Feature>Job` | `DailyMissionReminderJob` |
| Config | `<Feature>Configuration` | `SelfRolesConfiguration` |

C# style is enforced by `.editorconfig`: file-scoped namespaces, `using`s **outside**
the namespace (System first), `_camelCase` private fields, Allman braces, `var` when
the type is apparent, 4-space indent.

---

## Branches and releases

Every pull request targets **`dev`** — features, fixes, hotfixes and Dependabot alike. `master`
only ever receives `dev` (a release), merged with **Create a merge commit**; the release itself
is cut by pushing a SemVer tag (`.github/workflows/release.yml`).

Why so strict: `dev` requires linear history, so it can never contain one of `master`'s merge
commits. Releases only merge cleanly while `master`'s tree equals a `dev` commit that `master`
already contains. Anything that reaches `master` another way — a hotfix PR into `master`, a
squashed release, a release branch carrying extra changes — conflicts with every later release
that touches the same lines, and a squash back-merge into `dev` does not fix that.

The tag is also the bot's version: the release workflow builds the image with
`BOT_VERSION=<tag>` (the dev image with `dev-<sha>`), which the Dockerfile stamps into the API
assembly (`AssemblyMetadata("BotVersion")`, read by `AssemblyBotBuildInfo`). `/help` shows it, and
with `ReleaseNotes:Enabled` the first start of a new **stable** tag drafts release notes for
members from the pull requests and issues since the last notes (#573). So write pull request
titles, and the issues they close, so a member could understand what changed: they are what the
AI reads. Dependency bumps are only counted, and a `Release x.y.z` pull request is ignored.
Pre-release tags (`1.0.0-rc.1`) and builds without a version announce nothing; their changes
go into the next stable release's notes.

This is enforced, not just a convention: the **Release guard** check
(`.github/workflows/release-guard.yml`) is required by the `master` ruleset and fails any pull
request that would leave `master` different from `dev`, and the ruleset allows only merge
commits into `master`.

**If the guard reports that `master` has diverged** (only possible if the ruleset was bypassed):

1. Make sure every change `master` has is also on `dev` (open a PR into `dev` if not).
2. Branch `release/<version>` off `origin/dev`, `git merge origin/master`, and resolve every
   conflict to `dev`'s version — `git diff --quiet origin/dev` must then succeed.
3. Open that branch as the release PR into `master` and merge it with a merge commit. No
   back-merge is needed; `master` now equals `dev` again.
