# AI Guide — the GeoGuessr assistant

The bot can answer GeoGuessr questions from an indexed library of community guides, hold a
conversation about its answer, and show the guide images that answer a question better than prose
does. Everything here is gated behind `AI:Active`, which is **off by default**.

This document covers what it is, what it costs, how to turn it on, and what it deliberately does not do.

---

## What it looks like in Discord

- **@-mention the bot** with a question to start a conversation. You can attach a screenshot.
- **Reply to its answer** to ask a follow-up. No mention needed.
- Several people can reply to the same answer. Each reply starts an independent branch, so two people
  digging into the same answer never see each other's follow-ups.
- Answers cite the guides they used and attach the guide images they relied on, each under its
  number and heading with a line saying what it shows. Pictures the bot has copied are uploaded with
  the answer, so they show even when the bot's public address does not.
- A question about where a plant grows gets a map of where it is recorded (see
  [Tools](#tools-when-the-excerpts-are-not-enough)).
- "What tree is this?" with a screenshot is answered by Pl@ntNet, an image-based plant identifier.
  **Say where it was taken** — "just south of Boston", "this is Bulgaria", or paste a Google Maps link —
  and the candidates are weighed by what grows there; a close crop of one plant helps most. Several
  pictures of the same plant (leaves, bark, the whole tree) can go in one message. See
  [Naming the plant in a screenshot](#naming-the-plant-in-a-screenshot).
- When the guides it was given only answer part of a question, the model can search them again in
  other words, read more of a guide, or look up where a plant grows (see [Tools](#tools-when-the-excerpts-are-not-enough)).
- Each answer's footer names the model that produced it.
- **While it works**, a small reply under the question lists what it is doing — searching the guides,
  looking up a plant, thinking — and is deleted once the answer is posted. See
  [Progress while it answers](#progress-while-it-answers).
- **Rate an answer** with the 👍 / 👎 the bot puts on it, or right-click it → Apps →
  **👍 Good AI answer** / **👎 Bad AI answer** to add a comment. See [Feedback](#feedback).

Every command, the admin and diagnostic ones included, is described in the bot itself: `/help` → 🤖 AI assistant.

---

## Before you turn it on

Three prerequisites, in order of how badly each one bites.

### 1. Enable the Message Content intent

In the Discord Developer Portal: your application → **Bot** → **Privileged Gateway Intents** →
**Message Content Intent**.

Without it the bot cannot read the text of a reply that does not mention it, so follow-up questions
arrive empty and silently do nothing. Below 100 servers this is a checkbox with no review.

The bot only *requests* the intent when `AI:Active` is true, because requesting a privileged intent
that is not enabled in the portal drops the **entire gateway connection** with close code `4014` — the
whole bot goes offline, not just this feature. Turn the portal switch on before setting the flag.

### 2. Get an OpenRouter API key

Create one at [openrouter.ai](https://openrouter.ai). It is the only external AI dependency: it serves
both chat and embeddings.

### 3. Understand the free-tier allowance

This is the single biggest operational constraint, so it is worth being blunt about.

| Lifetime credit purchased | Requests per day |
|---|---|
| under $10 | **50** |
| $10 or more | **1000** |

A question costs **two** requests (embedding the query, then generating the answer) when the model
answers straight away. It costs more when:
- the model calls [tools](#tools-when-the-excerpts-are-not-enough): each further round is one chat
  request, plus one embedding request when it searches. That is six at most with the default two
  rounds, and 3.2 on average over the 49 rated questions replayed on 2026-10-30;
- the first models fail, or answer with something that is not an answer, and the question is retried
  (see [Model selection](#model-selection));
- the optional query planner runs (one request; off by default, see
  [How a question becomes searches](#how-a-question-becomes-searches-measured-on-the-2026-10-23-feedback)).

Every further call is claimed from the allowance before it is made, and tools are offered only while
the day can pay for a round. Indexing a source costs one or two. At 50/day the bot answers roughly 10
to 15 questions and indexes a dozen sources — enough to evaluate, not enough to run. **A one-time $10
purchase is effectively a prerequisite for real use.**

Check which tier you are on:

```bash
curl -s https://openrouter.ai/api/v1/key -H "Authorization: Bearer $OPENROUTER_API_KEY" | jq .data.is_free_tier
```

---

## Configuration

The key goes in `AI:OpenRouter:ApiKey`. Locally that means `appsettings.Development.json`, which is
gitignored; in production it is the environment variable `AI__OpenRouter__ApiKey`. **Never
`appsettings.json` — that one is committed.**

```json
"AI": {
  "Active": true,
  "OpenRouter": { "ApiKey": "sk-or-v1-…", "DailyRequestBudget": 45 },
  "Ingestion": { "MetaLibrarySheetId": "" }
}
```

Everything else has a working default in `appsettings.json`, where each setting is commented. The ones
worth knowing:

| Setting | Default | Why you would change it |
|---|---|---|
| `AI:ResponseTimeoutSeconds` | 90 | Longest a model may take to write one reply once the provider has started answering. One still going is cut off and demoted for a while, and other models are asked. Of 385 replayed replies that answered, the slowest ordinary one took 68 s; the two beyond that were a runaway of 63,000 tokens (145 s) and one of 180 s. Lower it to recover from a stalled model sooner (at 60 s the fallback nemotron-3.5-lightning, which needs 64–65 s, never answers); raise it to wait for slow models, keeping `AI:OverallTimeoutSeconds` well above it |
| `AI:OpenRouter:DailyRequestBudget` | 45 | Raise to ~950 after the $10 top-up |
| `AI:OpenRouter:PreferredModelPrefixes` | `["nvidia/nemotron-3-ultra", "nvidia/nemotron-3.5-super-vl"]` | Families to put first, **best first**: an earlier prefix outranks a later one. A preference orders the models that qualify; it never lets in one the size or uptime bar keeps out, and a preferred model that keeps failing still falls behind |
| `AI:OpenRouter:BlockedModelIds` | the two Inkling models | Exclude a model that answers badly or refuses the bot, or one `/ai status` lists as excluded until restart |
| `AI:OpenRouter:MinEffectiveParametersBillions` | 8 | Smallest model asked, in billions of effective parameters (√(total × active)) |
| `AI:OpenRouter:MinProviderUptimePercent` | 50 | Models whose best provider served less of the last day's requests are not asked |
| `AI:OpenRouter:HealthCheckModelCount` | 10 | How many models each catalog refresh reads provider health for (max 20, 0 turns it off) |
| `AI:Ingestion:MaxDailyBudgetPercent` | 60 | Share of the allowance indexing may spend |
| `AI:Ingestion:MaxSourcesPerRun` | 25 | Raise after the $10 top-up — a run stops here whatever the allowance |
| `AI:Ingestion:MetaLibrarySheetId` | empty | Google Sheets id of a community library to sync |
| `AI:Ingestion:SourceOverallTimeoutSeconds` | 300 | Lower only if a guide host should be given up on sooner; it bounds a whole fetch, the download included |
| `AI:Ingestion:MaxDocumentExportBytes` | 32 MB | Past this a Google Docs export is abandoned and the text-only export indexed instead |
| `AI:Ingestion:MaxDeckExportBytes` | 512 MB | Past this a slide deck's text export is indexed instead (no pictures, notes or slide links). Decks are far heavier than documents: a median of 19 MB across the library's 41 indexed decks, 339 MB for the largest. A deck is held in memory while it is read |
| `AI:Ingestion:DocumentPicturePixels` | 1600 | Longest side a Google document's pictures are downloaded at. Lower it to save disk (about 270 kB a picture at 1600) |
| `AI:Ingestion:UnavailableRecheckDays` | 30 | How long a deleted or no-longer-shared source waits before it is checked again. The second check in a row that still finds it deleted removes its chunks |
| `AI:Ingestion:MaxFailingRetriesPerRun` | 5 | How many sources whose last attempt failed one run retries. They are taken last, fewest failures first |
| `AI:Ingestion:MaxConsecutiveEmbeddingFailures` | 3 | Sources in a row whose text the embedding provider failed to embed on its side (unreachable, overloaded, timed out, open circuit) before the run stops. Such sources are left as they were, never marked failed. The same number of sources in a row whose every picture failed makes the rest of the run index text only (as does one refusal by the open circuit) |
| `AI:Ingestion:MaxRetryRunsPerDay` | 3 | Runs `AI:IngestionRetrySchedule` may make in a UTC day after the provider cut that day's run short (stopped it, rate-limited it, left sources or pictures). Same `MaxDailyBudgetPercent` of the same day's counter, so a retry spends only what the cut-short run left. 0 never retries |
| `AI:IngestionRetrySchedule` | `0 0 9,13,17,21 * * ?` | When to look whether today's run was cut short, and run again if so. Does nothing on a day whose run went through, or whose run the bot did not see (restarted since) |
| `AI:Ingestion:RemovedSourceGraceDays` | 30 | Days a source can go unlisted by every catalogue before its chunks leave the index; 0 keeps them |
| `AI:CaptionSchedule` | `0 30 4 * * ?` | When a free vision model describes indexed pictures that have no words of their own. Before `IngestionSchedule`, so its share of the allowance is claimed first |
| `AI:Captions:Enabled` | true | Turn describing off without touching what is stored |
| `AI:Captions:MaxDailyBudgetPercent` | 20 | Ceiling on the shared daily counter while describing: one chat request a picture plus one embedding request a batch |
| `AI:Captions:MaxPicturesPerRun` | 60 | Pictures described per run, whatever the allowance |
| `AI:Captions:Version` | 1 | The generation of descriptions that is current. Raise it to describe everything again over the following runs |
| `AI:Captions:MaxCaptionLength` | 400 | Longest description kept, in characters |
| `AI:Captions:TimeoutSeconds` | 90 | How long one picture may take the model before the next model is asked |
| `AI:Captions:ShowToMembers` | true | Show a description, marked "AI description", under a picture whose guide says nothing of it. Off, descriptions only serve search and the model |
| `AI:Captions:MaxConsecutiveFailures` | 3 | Unusable or failed replies in a row before a run stops |
| `AI:Tools:PlantIdentification:Enabled` | true | Name the plant in a screenshot with Pl@ntNet when the question asks what plant it shows. Does nothing without a key |
| `AI:Tools:PlantIdentification:ApiKey` | empty | A free Pl@ntNet key (my.plantnet.org). **Set it in the stack**; empty leaves the feature off |
| `AI:Tools:PlantIdentification:MinConfidence` | 0.25 | Score from which the best candidate is taken for the plant and looked up in GBIF; below it the candidates are offered as guesses |
| `AI:Tools:PlantIdentification:MaxCandidates` | 3 | Candidates offered to the model |
| `AI:Tools:PlantIdentification:MaxRequestsPerDay` | 450 | This bot's identifications a day, under Pl@ntNet's 500; counted in memory |
| `AI:Tools:PlantIdentification:CacheHours` | 24 | How long an identification is kept by the screenshot's link |
| `AI:Tools:PlantIdentification:RequestTimeoutSeconds` | 15 | Per request, the screenshot's download included |
| `AI:Tools:PlantIdentification:MaxImageBytes` | 10 MB | Largest screenshot sent |
| `AI:Tools:PlantIdentification:Project` / `Language` | `all` / `en` | Pl@ntNet's flora project and the language of the common names |
| `AI:Tools:PlantIdentification:CandidatesConsidered` | 30 | Candidates asked of Pl@ntNet (no extra cost); where the screenshot was taken re-orders them |
| `AI:Tools:PlantIdentification:MaxPictures` | 5 | Pictures of one message sent together as views of one plant, for one identification |
| `AI:Tools:PlantIdentification:MinImageScore` | 0.05 | Image score a candidate needs to be named as the plant once the place re-ordered the candidates |
| `AI:Tools:PlantIdentification:Location:Enabled` | true | Read where the member says the screenshot was taken and weigh the candidates by GBIF's records there |
| `AI:Tools:PlantIdentification:Location:RadiusKm` | 50 | Kilometres around a town or coordinates in which records count as near |
| `AI:Tools:PlantIdentification:Location:RecordsWeight` | 0.5 | Image score × (records near + 1) to this power |
| `AI:Tools:PlantIdentification:Location:UnrecordedFactor` | 0.1 | Score multiplier for a candidate never recorded in the country |
| `AI:Tools:PlantIdentification:Location:TownsUrl` | GeoNames `cities15000.zip` | The towns, downloaded once into `AI:Tools:RegionMap:DataDirectory` |
| `AI:Tools:RegionMap:Enabled` | true | Attach a map of the regions an answer names. Needs the image relay |
| `AI:Tools:RegionMap:ToolEnabled` | true | Let the model ask for a shaded map itself (`region_map`) |
| `AI:Tools:RegionMap:BoundariesUrl` | Natural Earth 10m admin-1 GeoJSON | Downloaded once (about 40 MB) into `DataDirectory` |
| `AI:Tools:RegionMap:DataDirectory` | `ai-data` | Where the boundaries file is kept (`/app/ai-data` in the container, the `ai-data` volume); delete the file to fetch it again |
| `AI:Tools:RegionMap:SimplifyToleranceDegrees` | 0.01 | How far a boundary may be straightened when read |
| `AI:Tools:RegionMap:MaxRegions` | 15 | Most regions on one map |
| `AI:Tools:RegionMap:TimeoutSeconds` | 8 | Seconds the map after an answer may take |
| `AI:Tools:RegionMap:CacheHours` | 24 | How long a drawn map is kept |
| `AI:RoundReview:Enabled` | true | `/ai review`: a played challenge's or game's rounds, or a Street View place, with the clues each showed |
| `AI:RoundReview:MaxRounds` / `MaxExcerpts` | 10 / 30 | Rounds reviewed; excerpts offered in all (the rounds take turns) |
| `AI:RoundReview:WellPlayedPoints` | 4500 | A right-country round with this many points gets one line |
| `AI:RoundReview:ShowRoundViews` | true | Post each round's most telling view (needs the image relay's `PublicBaseUrl`) |
| `AI:RoundReview:StreetViewLinksInQuestions` | true | A Street View link in a question is checked like a round (two requests) |
| `AI:RoundReview:SightCheck:Enabled` / `CluesPerRound` / `ExcerptsPerSearch` | true / 14 / 5 | A free vision model checks each round's views against the guides' clues for it |
| `AI:RoundReview:SightCheck:TimeoutSeconds` / `UnseenCluesForMissedRounds` | 90 / 2 | One round's deadline; clues to look for offered for a missed round that showed none |
| `AI:RoundReview:SightCheck:RoadCloseUps` | false | Adds three 30° close-ups to a round's views: down the road and along its edges (not measured yet, #696) |
| `AI:RoundReview:HighscoresLimit` | 100 | Places of the highscores read to find the player |
| `AI:RoundReview:StreetViewGuesser:BaseUrl` | "" | GeoNN's `play.py` (`http://host:8765`); empty, reviews do without it |
| `AI:RoundReview:StreetViewGuesser:Model` / `TimeoutSeconds` / `CountriesShown` | "" / 30 / 3 | GeoNN's model folder (name `v2_mixed`; empty: the last by name, which need not be the best), one round's deadline, countries shown per round |
| `AI:RoundReview:StreetViewGuesser:Areas` | 0 | Areas (0–5) GeoNN's country guess rests on, looked at as close-ups; about 4 s more a round (not measured yet, #696) |
| `AI:KnowledgeGapsSchedule` | `0 0 8 ? * MON` | When old weak retrievals are forgotten and, with `PostReport`, the knowledge-gap report is posted |
| `AI:KnowledgeGaps:RecordWeakRetrievals` | true | Record questions with a weak retrieval as they are asked |
| `AI:KnowledgeGaps:RetentionDays` / `ReportDays` | 90 / 30 | How long a weak retrieval is kept; the period the report covers |
| `AI:KnowledgeGaps:MaxGroups` / `ExamplesPerGroup` | 15 / 2 | Country-and-topic groups listed; example questions each |
| `AI:KnowledgeGaps:PostReport` / `TextChannelId` | false / empty | Post the report weekly to a channel (needs the channel) |
| `AI:ClueOfTheDaySchedule` | `0 0 17 * * ?` | When the clue of the day is posted, in `AI:ClueOfTheDayTimeZone` (`Europe/Berlin`; empty is UTC) |
| `AI:ClueOfTheDay:Enabled` | false | Post a lesser-known clue with its picture on the schedule. Needs `TextChannelId` |
| `AI:ClueOfTheDay:TextChannelId` | empty | The channel it is posted to |
| `AI:ClueOfTheDay:NoRepeatDays` | 180 | Days before the same clue may be posted again |
| `AI:ClueOfTheDay:ExcludeMainGuideClues` | true | Leave out clues PlonkIt has a tip like |
| `AI:ClueOfTheDay:Draws` | 8 | Clues drawn per post to choose from |
| `AI:ClueOfTheDay:Heading` | `🧭 **Clue of the day** — from *{{guide}}*` | What the post opens with |
| `AI:ClueOfTheDay:Check:Enabled` | true | A free vision model looks at each candidate first: turns down pictures that are no clue, writes an explanation for one that is (#555) |
| `AI:ClueOfTheDay:Check:MaxCandidates` | 5 | Candidates looked at per post, one request each from the day's whole allowance; all turned down → nothing posted |
| `AI:ClueOfTheDay:Check:TimeoutSeconds` / `Reasoning` / `MaxReplyTokens` | 90 / `low` / 8000 | As for the quiz's ratings |
| `AI:Quiz:Enabled` | true | `/ai quiz`: a rated guide picture with four answers; everyone guesses once and scores points |
| `AI:Quiz:Draws` | 24 | Pictures drawn from the index when no rated one fits, to rate some on the spot |
| `AI:Quiz:OnlyInAllowedChannels` | true | Keep the quiz to `AI:AllowedChannelIds` when that list is set |
| `AI:Quiz:RevealAfterMinutes` | 10 | The answer is shown to everyone after this long, unless revealed sooner |
| `AI:Quiz:OnTheSpotRatings` | 1 | Unrated pictures rated while a member waits (about 30 s each), from the day's whole allowance; 0 for none |
| `AI:Quiz:LeaderboardSize` | 10 | Members per board of `/ai quiz-scores` |
| `AI:Quiz:LeaderboardRecentDays` | 7 | The rolling window of the leaderboard's second board |
| `AI:Quiz:Rating:Enabled` | true | The nightly rating run (`AI:QuizRatingSchedule`, 04:45 UTC) |
| `AI:Quiz:Rating:MaxDailyBudgetPercent` | 20 | Ceiling on the day's shared counter while rating |
| `AI:Quiz:Rating:MaxPicturesPerRun` | 60 | Pictures rated per run |
| `AI:Quiz:Rating:Version` | 5 | Raise after a prompt change: every picture is rated again (2: maps, writing and lesson, #538; 3: "how to tell", #583; 4: why the wrong answers are wrong, #584; 5: topic, #581) |
| `AI:Quiz:Rating:TimeoutSeconds` | 90 | How long one picture may take the model |
| `AI:Quiz:Rating:Reasoning` | `low` | How much a reasoning model thinks first: `off`, `low`, `medium`, `high`, `default` |
| `AI:Quiz:Rating:MaxReplyTokens` | 8000 | Reply budget, thinking included |
| `AI:Quiz:Rating:MaxConsecutiveFailures` | 3 | Unusable or failed replies in a row before a run stops |
| `AI:Quiz:Learning:MinGuesses` | 5 | Guesses before a question's difficulty follows the members' share right; 0 keeps the model's |
| `AI:Quiz:Learning:EasyAtPercent` | 70 | At least this share right makes a question easy |
| `AI:Quiz:Learning:MediumAtPercent` | 40 | At least this share right makes it medium; less is hard |
| `AI:Quiz:Speed:Enabled` | true | Speed points (#578): right answers lose points with time; off, they score in full |
| `AI:Quiz:Speed:FullPointsSeconds` | 30 | Seconds after posting a right answer still scores in full |
| `AI:Quiz:Speed:LowestPercent` | 50 | Share of its value a right answer scores at the reveal |
| `AI:Quiz:Streaks:Milestones` | `[5, 10, 20]` | Runs of right answers whose answer earns the streak bonus (#587); `[]` pays none |
| `AI:Quiz:Streaks:BonusPercent` | 50 | The bonus, as a share of what the milestone answer scored |
| `AI:Quiz:Reports:ChannelId` | null | Where 🚩 reports are posted for admins, with Retire / Reinstate (#582); null posts nowhere |
| `AI:Quiz:Reports:MembersToRetire` | 2 | Different members whose reports retire a question; an admin's alone does |
| `AI:Quiz:Series:QuestionSeconds` | 60 | How long each question of a series stays open (15–600); speed points fall to their lowest by then |
| `AI:Quiz:Series:MaxQuestions` | 20 | The most questions one series asks (2–20) |
| `AI:Quiz:Daily:ChannelId` | null | The channel the daily question is posted in; null leaves it off |
| `AI:QuizDailySchedule` | `0 0 18 * * ?` | When the daily question is posted, in `AI:QuizDailyTimeZone`; each is revealed as the next is due |
| `AI:QuizDailyTimeZone` | `Europe/Berlin` | IANA or Windows id the daily schedule and its dates are read in; empty means UTC |
| `AI:QuizSeriesSchedule` | `0/5 * * * * ?` | How often running series are moved on: how late a series question may be revealed. Reads nothing while none runs |
| `AI:AllowedChannelIds` | `[]` (all) | Restrict which channels the bot answers in |
| `AI:Retrieval:ExcerptLimit` | 10 | Guide excerpts offered per question |
| `AI:Retrieval:MaxCarriedExcerpts` | 6 | Excerpts a follow-up carries over from the answer it replies to; 0 carries none |
| `AI:Retrieval:QueryPlanner:Enabled` | `false` | Turn on to spend one more request per question on rewriting it; see [How a question becomes searches](#how-a-question-becomes-searches-measured-on-the-2026-10-23-feedback) |
| `AI:Retrieval:CountryBoost:Weight` | 2 | How strongly a named country's guides are preferred |
| `AI:Retrieval:CountryBoost:Aliases` | `{}` | Extra names for a country or region, e.g. `{ "sabah": ["Malaysia"] }` |
| `AI:Retrieval:LesserKnown:Enabled` | `true` | Off treats "a clue I don't know yet" like any other question; see [Questions asking for something new](#questions-asking-for-something-new) |
| `AI:Retrieval:LesserKnown:SameClueSimilarity` | 0.57 | How alike an excerpt and a PlonkIt tip must be to count as the same clue. Lower marks more |
| `AI:Retrieval:LesserKnown:RandomPicks` | 6 | Picture clues drawn at random for a question asking for something new that names nothing to look for; they lead the excerpts. 0 draws none |
| `AI:Tools:Enabled` | `true` | Off answers every question in one call |
| `AI:Tools:MaxToolRounds` | 2 | Rounds of tool calls per answer; the call after the last one has to answer (1–6) |
| `AI:Tools:MaxToolCallsPerRound` | 4 | Calls run per round; more are answered "not run" (1–8) |
| `AI:Tools:AnswerDeadlineSeconds` | 90 | After this many seconds from the question, no more tools are offered (10–600) |
| `AI:Tools:SpeciesRange:Enabled` | `true` | The GBIF plant-range tool (free, no key, no AI request) |
| `AI:Tools:SpeciesRange:LookUpWhereQuestions` | `true` | Look the plant up before answering when a question asks where in the world it is found, rather than waiting for the model to call the tool |
| `AI:Tools:SpeciesRange:MinRecordsInCountry` | 500 | Fewest records a plant needs in one country before its records there are offered for a question about that country |
| `AI:Tools:SpeciesRange:Map:Enabled` | `true` | Draws the plant's records as a map and attaches it. Needs the image relay |
| `AI:Tools:SpeciesRange:Map:BaseMapStyle` | `osm-bright-en` | GBIF's base-map style. This one names states and provinces; `gbif-light` is calmer and names nothing |
| `AI:Tools:SpeciesRange:Map:TimeoutSeconds` | 8 | How long an answer waits for the map before going out without it |
| `AI:ImageRelay:PublicBaseUrl` | empty | **Required for images from blocked hosts** — see below |
| `AI:ImageRelay:MaxUploadBytesPerAnswer` | 8 MiB | Bytes of relayed pictures uploaded with one answer; pictures past it are linked. Keep it below the server's upload limit (10 MiB without boosts). 0 links every picture |
| `AI:ImageRelay:MaxUploadBytesPerPicture` | 8 MiB | Largest single picture uploaded; a bigger one is linked |
| `AI:ImageRelay:ReachabilityTimeoutSeconds` | 5 | How long `/ai status` waits for `{PublicBaseUrl}/health` |
| `AI:Conversation:RetentionDays` | 30 | How long stored questions are kept |
| `AI:Feedback:Enabled` | `true` | Collect 👍/👎 on answers at all |
| `AI:Feedback:PrefillReactions` | `true` | Whether the bot puts 👍/👎 on its own answers |
| `AI:Feedback:ConfirmWithReaction` | `true` | Whether a rated answer gets a ✅ |
| `AI:Feedback:RetentionDays` | 0 (forever) | How long rated conversations are kept |
| `AI:Feedback:MaxExportRecords` | 2000 | Cap on one `/ai feedback-export` |

`AI:Active` requires a running Qdrant (`docker compose up qdrant`) and PostgreSQL.

---

## How it works

```
 message ─► conversation context ─► [plan search] ─► embed wordings ─► search index ─► ask model ─► reply + pictures
              (reply-chain walk,     (optional,       (one request)        │           │  ▲
               carried excerpts)      off by default)                      │           ▼  │
                                                                           │     tool rounds (optional):
                                                                           │     search_guides / read_guide /
                                                                           │     species_range → ask again
                                                                           ▲
 guide sites ─► extract ─► chunk ─► embed ─► Qdrant ───────────────────────┘
              (nightly, paced)
```

### Model selection

Free models on OpenRouter appear and are retired continuously — many carry an explicit expiry date —
so no model id is pinned. A background job reads the roster every six hours and ranks the free models.
The ranking was reworked against the roster of 2026-10-23. Before that, context carried the most
weight although every candidate offered 256k or more, and structured-output support (which the bot
never uses) was rewarded. The resulting chain gave two of its three slots to models that answer this
bot with 403.

**Size leads.** The roster has no size field, so parameter counts are read from the id (`550b-a55b`,
`31b`), then the name, then the description ("16B active parameters out of 280B total"). Only phrases
in which a provider states its own size are used. A mixture of experts is compared by its effective
size, √(total × active): Nemotron 3 Ultra (550B, 55B active) counts as about 174B. Asked the same
grounded question, Ultra gave the best answer of the day, while the 30B/3B Nemotron Lightning spent its
whole 4,096-token allowance reasoning and returned nothing.

| Factor | Weight |
|---|---|
| size (log scale: 8B scores nothing, 256B full marks; unknown is neutral) | 0.40 |
| distance from retirement | 0.15 |
| provider uptime | 0.10 |
| release age | 0.10 |
| context (full marks at 128k) | 0.10 |
| capability (tools 0.6 + images 0.4) | 0.10 |
| max completion tokens | 0.05 |

Models below `MinEffectiveParametersBillions` (8B) are left out. Coding-agent models are demoted by
0.5: their description says "coding agent" or "agentic coding model", or their id ends `-code` or
`-coder`. A family's small members (nano, mini, lightning, flash) are demoted by 0.2.

**Provider health.** The roster lists a model whether or not anything behind it answers. On 2026-10-23
it listed Nemotron 3 Super, whose only provider had served 0% of the day's requests. So each refresh
also reads the public `GET /api/v1/models/{author}/{slug}/endpoints`, which needs no key and no chat
allowance. It does this for the head of the text and vision rankings (`HealthCheckModelCount`, at most
20), one read at a time through the same limiter as questions but without the chat circuit breaker.
Models whose best endpoint's `uptime_last_1d` is below `MinProviderUptimePercent` (50) are left out. A
failed read counts as healthy. The size and uptime bars are both dropped when no model that could serve
the request clears them; models the question already tried do not count towards that, so a retry falls
to the router rather than to a 2B model or one that is down.

**Preferences** are ordered: each prefix is worth one whole score step more than the next one listed.
A failure costs a preferred model its preference in proportion, so one that keeps failing still drops
back. With the shipped settings, the roster of 2026-10-30 gives the text chain
`nemotron-3-ultra-550b-a55b` → `nemotron-3.5-super-vl` → `dots-3-note-preview`.

Each request names `AI:OpenRouter:ChainLength` vetted models — three by default — and OpenRouter
fails over between them server-side within a single call. OpenRouter rejects a request naming more
than three with a plain `400`, so the catalog clamps the chain to three whatever the configuration
says. The models a request names are then exactly the ones it sends, which matters below.

A model that fails is demoted temporarily rather than blocked, so a transient outage does not
blacklist the best model. OpenRouter reports only the model that finally answered, so every entry
ahead of it in the chain must have failed. Those entries are demoted too, and the next question starts
with a model that is working. Nothing is inferred from an answering id that cannot be matched to the
chain or the roster: a model reported under a slightly different name must never cost the model that
actually answered its rank.

#### The fallback router, and why it is a last resort

`openrouter/free` is a router: it picks a free model **at random** from everything that supports the
request's features, and there is no parameter to exclude any. It used to end every chain. In the
first beta-test feedback, every answer from a model that should never have been asked came through
it, after the ranked models ahead of it had failed upstream:
- a safety classifier answering "User Safety: safe", three times;
- a 2.6B model calling a Douglas fir a pine;
- a small reasoning model inventing script features in a screenshot.

The router now appears only when too few vetted models qualify to fill the chain, for example a
roster that is empty because it could not be read. It is used at most once per question.

#### Screening and the one retry

Every completion is screened before it is used. An answer is discarded when:
- its text is a safety classifier's verdict and nothing else, such as `User Safety: safe` (NVIDIA),
  `Safety: Safe` / `Categories: None` (Qwen3Guard), `safe` / `unsafe` + `S1` (Llama Guard), or
  WildGuard's `Harmful request: no`. A real answer that merely mentions road safety is never caught;
  or
- the model that gave it is one the roster says is not a chat model, or one that is blocked.

A classifier caught by its answer rather than its description is then excluded **until restart**.
`/ai status` lists it, and the log names it at Warning, as a candidate for `BlockedModelIds`.

A reply that writes a tool call out as text (`<tool_call>`, `<function=…>`, `[TOOL_CALLS]`, or nothing
but a JSON call of one of the bot's tools) is not an answer either, and is never posted
(`ToolCallMarkupDetector`, `ai.tool_call_markup`). It never marks the model unfit: it is a good model
mis-formatting, see [Tools](#tools-when-the-excerpts-are-not-enough).

Nor is a reply that is no language at all (`GarbledTextDetector`). A provider serving a broken copy of
a model returns a valid completion made of tokens from everywhere at once: on 2026-11-11
nemotron-3-ultra, the model that answers most questions, replied
`.reurs(.तuotfrac────ζ Beliaufu … ├── tomon0première WedługNuméroθ` three seconds after being asked
for a clue. Nothing failed, so it would have been posted. The sign looked for is one no language
produces: words whose letters change alphabet half-way ("तuotfrac", "WedługNuméroθ"). A reply with two
or more of them, at least one word in twenty-five, is discarded and other models are asked; the model
is **not** excluded, since the day before it had answered the same question well. A real answer quoting
a Cyrillic place name or a Greek sign is untouched: those are words of their own, and scripts written
without spaces (Chinese, Japanese, Korean, Thai, Lao, Khmer, Burmese) never count, since "JR東日本" runs
Latin letters into them as a matter of course.

Three failures look like a refused request or our own rate limit, but belong to one model. The response
body tells them apart (`OpenRouterFailureClassifier`):
- **403 "only available on agentic harnesses".** OpenRouter reserves some free models (the Inkling
  models, October 2026) for coding agents. When the error names the chain's first model, that model is
  excluded until restart and logged at Warning as a candidate for `BlockedModelIds`. The retry goes to
  other models.
- **429 from the provider's shared pool** (`metadata.limit_source = upstream_provider_shared_pool`,
  "rate-limited upstream"). The pool is shared by every free user; this is not our key's allowance.
  Only the first model is demoted, the retry goes to other models, and the resilience pipeline does not
  wait out the window for it.
- **403 "This model is not available in your region"** (#557). `stealth/tinsel-alpha`, a free model of
  unstated size, refused the bot's host on every request in December 2026. OpenRouter fails over to the
  models after it, so the 403 is the *last* model's error — the earlier ones sit in `previous_errors`,
  and a model filtered out before trying (an agentic-harness gate) leaves no entry at all, so neither
  the text nor the position names the model. The error names its provider (`metadata.provider_name`),
  so the client reads each chain model's public endpoints and keeps out, until restart, every model
  served by that provider alone (logged at Warning). The request counts as a failed chain
  (`ai.chat_request_failed`), and untried models are asked. Read as a refused request it ended the
  answer instead.

A third belongs to one model and looks like nothing at all: **a completion that opens and never ends**
(`ai.model_timed_out`). OpenRouter answers a chat request at once — status and headers — and keeps the
response open with blank padding while the model works. Refit takes a response at its headers and reads
the body afterwards, so neither the client's timeout nor the pipeline's attempt timeout was still
counting: on 2026-11-11 nemotron-3-ultra stalled mid-request and the response stayed open for 57
minutes, then ended empty. In Discord that is "is typing" for an hour, with one of the
`MaxConcurrentRequests` answer slots held throughout. `ResponseBodyDeadlineHandler` now reads every
response from OpenRouter to its end inside the HTTP pipeline and gives up on a body that has not arrived
`AI:ResponseTimeoutSeconds` (90) after its headers. It sits outside the resilience pipeline on purpose: the
client's overall timeout still counts while the body is read, and the pipeline never sends the request
again, which would only wait on the same model while spending the provider's daily requests. Only the
first model is demoted — OpenRouter moves down the chain on an error, not on silence — and the question
goes to other models, slow attempt or not. A later call of a tool-using answer that stalls is replaced
by the last call without tools, asked of a chain without that model.

When the first chain fails, or its answer is discarded, the question is retried once against models
it has not tried yet. A chain whose first model gave a verdict still has two untried models, so they
stay in play. The retry claims its own request from the daily allowance. It is skipped when:
- the provider could not be reached, or rate-limited every model: all models sit behind the same
  provider and the same key;
- the provider refused the request as sent (a 4xx other than 408 or 429, such as a replayed
  screenshot whose Discord link has expired, but not the agentic-harness 403 above): it would fail the
  same way against any model. For the same reason the models are not demoted for it;
- the first attempt was slow: a struggling provider would only double the wait (a model cut off for
  not finishing is the exception, see above: the provider had answered at once);
- no untried model remains: this costs nothing, because the retry chain is read before its request is
  claimed.

**Not every free entry is a chat model.** OpenRouter lists music and image generators on the same
roster as chat models. They are billed per second of audio or per picture rather than per token, so
both `pricing.prompt` and `pricing.completion` read `"0"` and a free-price filter admits them — and
with context windows of 1M they rank near the top. They are excluded by output modality: a genuine
chat model declares `output_modalities: ["text"]` and nothing else, while a generator declares text
*and* audio or image. The rule is therefore text-only output, not text-among-others —
`google/lyria-3-pro-preview` advertises `["text", "audio"]` and would slip past a "contains text" check.

**Safety classifiers are the harder case.** A guardrail model like
`nvidia/nemotron-3.5-content-safety:free` moderates other models' traffic, and answers a question
with a verdict on it — `User Safety: safe` — instead of a reply. Structurally it is indistinguishable
from an assistant: text in, text out, free, 128k of context, so it ranks *well*. There is no category
or flag on the roster to sort it by, and the failure tracker cannot learn it either, because the
request succeeds and the completion is valid. The only signal the provider gives is its own prose, so
a model whose description says **guardrail**, **content safety** or **safeguard** is skipped. Measured
against the full 446-model roster those three terms catch all four classifiers and nothing else; the
rule is kept narrow on purpose, since a missed guardrail costs one odd answer somebody can thumbs-down
while a wrongly excluded model is silently never used again. A classifier the description misses is
caught by its answer instead (see screening above), and `AI:OpenRouter:BlockedModelIds` keeps it out
for good.

### Citations

Excerpts are numbered in the prompt, and the model cites them inline as `[2]`. An excerpt that comes
with a picture is marked `(picture)`, or `(N pictures)`, and cited the same way; citing it attaches its
pictures. A PlonkIt picture is marked "usually with a distribution map": about 70% of them carry one, an
inset drawn into the tip's picture (measured on 973 pictures from 15 guides), yet only 4 of 642 such
tips say "map" in their text. Shown only "(picture)", the model told a user asking for the distribution
"I don't have the actual distribution image" while it cited one. A bare number is useless to a reader,
so every citation in the answer is resolved back to its excerpt and listed under the reply as a named,
clickable link:

```
Roads starting with MR are exclusive to Eswatini [1], and the MR9 is lined with pine [2].

-# [1] [Eswatini > Identifying](https://www.plonkit.net/eswatini#m1jr)
-# [2] 🖼️ [Eswatini > Regional clues](https://www.plonkit.net/eswatini#1chu)
```

Masked links work here because Discord honours them in what a **bot** posts through the API; it
blocks them in messages people type, to stop a friendly label hiding a hostile URL. The number stays
outside the link so it still anchors the `[1]` in the prose.

**Numbers are the reader's, not the retriever's.** The model cites excerpts by retrieval rank, which
reads as `[6] [1] [4]`. So citations are renumbered in order of first mention, and the list under the
answer always runs 1, 2, 3. A cited picture takes its place in that sequence: it is listed with 🖼️,
attached as an embed titled with the same number, and linked to its guide. Up to
`AI:MaxImagesInReply` pictures are attached, the first of each cited excerpt first; any beyond that are
still listed. Text is numbered by link **and** section: two chunks of one section share a number, but
two sections of one Google Doc, which share one link with no anchor, are two source lines
("[2] USA › Front Plate Requirements", "[3] USA › Counties"). Before 2026-10-30 a whole Doc was one
number, and an answer listing nine states cited all of them to one "[2] … Counties (33) ->". Two
pictures from one album are two attachments with two numbers.

An excerpt can carry several pictures: identical text captioning several pictures of one slide is one
excerpt. Its pictures are folded together only when they come from the same link and section; a
picture whose text merely matches another guide's is dropped, never shown under the wrong guide.

**Each cited excerpt's pictures are a gallery of their own.** Discord draws embeds that share a link
as one embed, under the first one's title, with at most four pictures. Pictures used to be grouped by
their guide's link and titled as the group they became: five clues cited from one Google Doc stood
under "[2][3][4][5][6] 28 Secret US Metas (5 pictures)" — "it is hard to understand which image is
which clue" — and the fifth was not drawn at all (2026-11-09). Now:
- every excerpt's pictures get a link no other gallery has: the guide's, told apart by a `_=n` query
  parameter placed before the fragment, so the link still opens at the section it names;
- a gallery is titled with its number and the heading it is listed under beneath the answer
  ("[2] USA · 28 Secret US Metas › Useful metas"), never the document's name alone, and with
  "(3 pictures)" when it shows several;
- under the title stands what the guide says the pictures show (`PictureCaption`: the start of the
  excerpt's text, at most 200 characters, as plain text);
- an excerpt with more than four pictures takes a second gallery ("pictures 5–7 of 7").

Discord adds up the titles and descriptions of a message's embeds and refuses the whole message past
6,000 characters. Every embed of a gallery carries the title, so ten pictures under long headings use
a good part of that before any caption. Captions are therefore given in reading order while they fit;
one that no longer fits is left out whole, and its pictures still stand under their heading.

**Models cite in every style going, and all of them are understood**: `[2]`, `[image 2]`,
`**[image 2]**`, `【image 2】` and `【2】`, `[1, 3, 5]`, `[7-8]`, `[^2]`, `【4:0†source】`, and a citation
put in backticks. Each is rewritten as plain `[n]`.
- Parentheses or emphasis holding only citations go with them.
- A line holding only citations is dropped, since the list already says it.
- A number that was never offered is removed along with the space before it.
- Two citations joined by a dash (`[1]–[6]`, each optionally in its own emphasis) are a range, expanded
  before renumbering when ascending and spanning at most 10; otherwise only the ends count. Renumbered
  separately, `([1]–[6])` once reached a reader as `([5]–[4])`.
- The prompt's own notes copied into the answer — `(picture)`, `(N pictures)`, "usually with a
  distribution map", "(the user saw this as N)" — are removed before citations are resolved.
- Markdown links, `[2019]` and code are left alone.

The previous handling knew two styles, and deleted image markers outright. Beta testers were shown
what that left: "see the plate in ****", "(, )", and a literal "image 1" with no picture.

Answers replayed as conversation history lose their citations. Their numbers pointed at an earlier
turn's excerpts, and the new turn numbers its own from one again. What a follow-up keeps instead is the
excerpts themselves: see [Conversations](#conversations).

**Attribution does not depend on the model complying.** Free models cite inconsistently — the same
question cites on one run and not the next — so when an answer cites nothing at all, the guides it
was given are credited on its behalf:

```
-# This answer cites no guide. Closest matches:
-# [Eswatini > Identifying](https://www.plonkit.net/eswatini#m1jr)
```

These carry no numbers, because there is no marker in the prose for one to anchor. The heading says
outright that they are not backing for the answer. What the model did with the excerpts is unknown,
and a reader otherwise takes the list for sources ("I can't confirm if it is actually correct since
there is no source"). The list credits what was found for *this* question; the guides a follow-up
carries over from the previous answer are credited only when nothing else was found, or an Indonesia
follow-up would list the Malaysia guides. When retrieval found nothing, nothing is credited.

#### What the model is told

The system prompt (`AiPromptBuilder.SystemPrompt`) carries one instruction per failure testers
reported, in the first round of feedback and in the 49 rated answers of 2026-10-23:
- **One citation style**, and no source list of its own.
- **Show pictures.** For "where" and distribution questions, cite a picture that shows the distribution;
  when the user asks to see something, cite a picture of it. Never say it cannot display images.
- **It cannot see the guide pictures.** It knows only their text, so it may say what a picture is for
  but not describe it. "Describe what it shows" had it inventing their contents.
- **Lead with the direct answer**, then the specifics, without generic filler.
- **Keep the guides' qualifiers.** "Mainly" never becomes "only", and "rare in the Northeast" never
  becomes a list of nine states.
- **Say when the guides describe something else.** Asked about snake traps, it answered about possum
  guards; asked about snow bollards, it answered about road bollards.
- **Stay in the asked country**, and mention another only to rule out a look-alike. A guide's region is
  not the user's: a cactus found in a California guide turned into an answer about California.
- **A follow-up keeps the earlier turns' topic and country** ("How can I identify Sabah?" after a
  Malaysia question means within Malaysia).
- **Describe only what is visible in a user's screenshot**, judge it against the country the user
  names, and say when it does not match.
- **Licence plates are blurred** in Street View, so plate letters are rarely usable.
- **Answer the whole question, and mark what is not from the guides.** Each such claim is a sentence
  of its own starting "Not from the guides:". "Say which part is not from the guides" alone was
  ignored: on 2026-10-29 unflagged claims ("Philippine roads typically have solid white outer edge
  lines") read as the guides' own; on 2026-10-30, 9 tools-on answers used the marker.

The feedback of 2026-11-09 added four, which took the prompt from 510 to about 660 words:
- **Show a clue, and never explain it from its name.** "Ohio gap" was answered as "a telltale gap in
  pavement or road markings"; the guide says a gap in a road line at a raised pavement marker.
- **Name the plant in a screenshot yourself.** Asked what cactus a screenshot showed, the model
  answered with the Brazilian cactus of a look-alike slide: "it was South Africa", and "it did not
  mention the species". A look-alike is a candidate, and its country is not the screenshot's.
- **PlonkIt is what a player already knows**: see
  [Questions asking for something new](#questions-asking-for-something-new).
- **Practice maps.** Guides name GeoGuessr maps to practise on; their links are the one kind the
  model may write.

With tools offered, a short paragraph (`AnswerTools.SystemPrompt`) is added: see
[Tools](#tools-when-the-excerpts-are-not-enough).

### The knowledge index

One Qdrant collection whose name encodes the embedding model and its dimensions, so changing either
starts a fresh collection instead of mixing incomparable vectors into the existing one.

#### When the embedding model is withdrawn

Free embedding models disappear without notice. The first default,
`nvidia/llama-nemotron-embed-vl-1b-v2:free`, answered 404 "No endpoints found" for every request from
2026-11-16, and every question and ingestion run failed until the configuration changed (#503).
`EmbeddingModelSelector` (Infrastructure, singleton) now picks the model and moves on when one goes:

- **Order of preference:** `AI:OpenRouter:EmbeddingModelId`, then `FallbackEmbeddingModels` in order,
  then, with `AutoSelectEmbeddingModel` (on), any free model in OpenRouter's embedding catalog
  (`GET /api/v1/embeddings/models`) that takes text **and** images. A text-only model would leave every
  picture without its vector. A width of 0 is learned with one embedding request.
- **When it is chosen:** on first use, with one catalog read; a model the catalog leaves out is passed
  over. An unreadable catalog leaves it out of the decision. When a request answers 404 the model is
  marked gone until restart, the next one is chosen and the call is made again once with it. A whole
  call is repeated, so no request mixes two models' vectors.
- **What follows a switch:** `QdrantKnowledgeIndex` reads its collection from the selector on every
  call, so it moves to the new model's collection, which starts empty. Each `KnowledgeSource` records the
  model it was indexed with (`EmbeddingModel`, "model/width"). A source indexed with another model is due
  at once, and its unchanged content is not skipped, so the library is indexed again over the following
  runs, within the daily allowance. Until then answers have fewer excerpts. Pictures' generated
  descriptions live in the old collection and are made again.
- **Switching back** to a model whose collection still exists re-indexes the sources recorded under the
  other model into it, because that collection was not kept up to date in the meantime.

The probe reads the collection of the *configured* model. After a switch, point it at the model in use
with `--set AI:OpenRouter:EmbeddingModelId=… --set AI:OpenRouter:EmbeddingDimensions=…`.

Every chunk carries a **text** vector. Image chunks carry an **image** vector as well, and the two are
searched separately and merged by reciprocal-rank fusion. That is not over-engineering — it follows
from measurement. For a real question against a real infographic:

```
question vs the image's CAPTION      0.7305
question vs the IMAGE pixels         0.1910
question vs a BLENDED caption+image  0.3153
two UNRELATED pieces of text         0.5830   ← beats the correct text-image match
```

Two consequences the design depends on. Blending text and image into one vector is dominated by the
image and loses the text. And because text-to-text similarity sits on a higher scale than
text-to-image, a single mixed search would rank every paragraph above every image regardless of
relevance — fusion compares *positions*, not scores, which is what lets an image surface at all.

The practical upshot: **an image is found through its caption**, so extractors keep images attached to
the prose that describes them.

#### How the lists are weighted, and why (measured on production)

A written question runs two searches: against chunk text, and against image pixels. A screenshot adds
a third, against image pixels. The lists are fused here (`KnowledgeHitFusion`) rather than by Qdrant,
because they must count differently and Qdrant 1.15 cannot weight them. The weights came from
replaying the beta testers' 18 written questions read-only against the production index. That's
144 top-8 slots. A slot counts as on-target when its text is about what the question asks:

| Retrieval | On-target | Picture found only by its pixels | Same text twice |
|---|---|---|---|
| Before: both lists at full weight | 73 | 53 | 21 |
| Question-against-pixels at **0.25**, copies collapsed | **88** | 13 | 0 |
| Question-against-pixels left out | 97 | 0 | 0 |

- **Pixel-only pictures are weighted to a quarter.** A picture found only by its pixels has a caption
  unrelated to the question, or it would have ranked by text, so the model can say nothing about it.
  At full weight such pictures took over a third of the slots. On "where can I find Khasi pines?"
  three pictures of Ugandan forest pushed out the two Vietnam guides that answer the rest of the
  question, which is exactly what the tester reported as missing.
- **Not zero, because agreement still counts.** "White car long antenna" ranks only 39th by its text
  but first by its picture, and together that makes it the answer. Dropping the list would lose it.
  A screenshot's own search keeps full weight: for "where is this?" it is the signal.
- **The same text is offered once.** Two authors' copies of one guide, or one paragraph captioning
  several pictures, took up to three of eight slots. When one copy carries a picture, that copy is
  the one kept, so the model can still attach it.
- **Searches are exact, not approximate.** The approximate index missed the chunk that answers "is
  pampa's grass a real meta?". It scored 0.372 against a tenth place of 0.359, yet was not among the
  first 300 returned. A full scan of the 35k points costs 22 ms for both lists on the production
  server, against 9 ms, which a question that then spends seconds with the model does not notice.
  Exact search alone changed little in the top 8 overall; it removes misses like that one.

To measure a change to any of this, re-run the replay rather than reasoning about it:
`Tools/GeoClubBot.RetrievalProbe`'s `compare` counts these same columns for any feedback export, and
`replay` shows what every rated question is offered today
([README](../Tools/GeoClubBot.RetrievalProbe/README.md)).

#### How a question becomes searches (measured on the 2026-10-23 feedback)

`RetrievalQueryComposer` (`Application/UseCases/AI/Retrieval/`) turns a question into the searches
above. All of its wordings are embedded in **one** request, so none of this costs an extra request
unless the planner runs. The probe's measured table for each step is in its
[README](../Tools/GeoClubBot.RetrievalProbe/README.md).

- **Follow-ups are searched by their branch.** A follow-up is searched by the previous question joined
  to it (weight 1) and by its own words (×0.5). Every bad follow-up in the export had been searched by
  its own words alone. "What about corn?" found its tip 8th before and 1st now; the A-type guardrail
  tips went from 28th and not found to 1st and 2nd.
- **Countries are a soft boost, never a filter.** Countries are matched against the index's own
  country names by `CountryGazetteer`. It merges spellings (usa/united states, czechia/czech republic),
  adjectives, typos ("Philippenes") and regions (Sabah, Kyushu, Scandinavia). The names are read by a
  full scroll and cached for 6 h by `KnowledgeCountryDirectory`. Every text wording is searched again
  within those countries, as extra lists at ×2 in the same query batch. Five or more countries means a
  question about many places, and gets no boost. The share of excerpts from the named country went from
  72% to 94%. `/ai search country:` stays a hard filter.
  - A follow-up adds the branch's countries only when it names none itself, or refers back ("it",
    "this", "same"), and never for "which countries…" questions. A screenshot follow-up asking "where"
    adds none.
  - When the question itself names a country, the screenshot's own pixel list counts ×0.5. With a
    stand-in screenshot, "Is this bollard a meta in Australia?" went from 2 to 8 Australian excerpts.
- **Pictures whose only text is a heading** ("Svalbard — Identifying Svalbard", "Distribution") count
  ×0.25, which cut them from 29 of the offered slots to 6–9. This does not apply to screenshot
  questions.
- **Ten excerpts instead of eight** (`ExcerptLimit`).
- **The query planner** (`AI:Retrieval:QueryPlanner`, **off** by default) is one chat call to the
  answer chain's head at temperature 0.1. It returns a standalone question, up to 3 searches in the
  guides' own terms ("snow poles", not "snow bollards"), the countries the question is about, and up
  to 3 literal key phrases. It never fails a question: when its allowance share
  (`MaxDailyBudgetPercent`, 75%) is spent, or the call fails, times out or returns an unreadable reply,
  the question is searched without a plan. After a timeout it is skipped for 30 minutes.
  - With nemotron-3-ultra at the head it offered 16 of 24 named excerpts against 14 without it, at a
    4.4 s median. Behind dots-3-note-preview (34 s median) only 11 of 49 plans arrived within the 20 s
    timeout.
  - It ships off because at 45 requests a day it costs about 5 of 22 questions, and the
    [tools](#tools-when-the-excerpts-are-not-enough) now cover much the same ground. With a
    1000-a-day key and a fast head model, measure it with the probe's `compare --allow-chat` before
    turning it on.
  - Key phrases search the chunks that contain the phrase literally. Without a full-text index that is
    a case-sensitive substring match, so their effect is small.

#### Questions asking for something new

"Tell me a reliable clue I don't know yet", "a good USA clue that is not on PlonkIt". To a player,
"a clue I don't know" means one PlonkIt does not carry: it is the guide everybody has read. Asked
exactly that on 2026-11-09, the bot was offered nine PlonkIt tips of ten, and answered three times
running with clues PlonkIt has: Sikkim's metal poles, then two Ukrainian car metas ("Both Ukraine car
metas are again on PlonkIt and I knew them very well"). The model is shown ten excerpts, not a guide,
so it could not have known.

- **`LesserKnownQuestion`** reads such a question by its shape ("not on PlonkIt", "I don't know yet",
  "lesser-known", "obscure", "niche", "secret" …), and a follow-up keeps asking it: "give me another
  one, maybe outside India" counts when one of the three questions before it on its branch did.
- **PlonkIt's own tips are left out** of the search (`KnowledgeQuery.ExcludedSourceType`), and of the
  model's tool searches unless it asks for `source: "plonkit"`.
- **What other guides tell that PlonkIt tells too is marked** (`MainGuideOverlap`). Each excerpt is
  compared with PlonkIt's tips for its country, under every spelling of the country, by the text
  vector it already has: one read of the index, no embedding request. An excerpt at or above
  `SameClueSimilarity` reads "(also on PlonkIt)" in the prompt, and the model is told to pass those
  over. The excerpts carried from the previous answer are marked too.
- **A question that names nothing to look for gets picture clues drawn at random** (`ClueSampler`,
  `RandomPicks`). "Tell me a reliable clue I don't know yet" gives a search only its wording to go by,
  and what is worded like it is no clue: replayed on 2026-11-11 it was offered a document's legend and
  answered "the guide maps each meta by region, using dark red for where it's most common" — no clue,
  and no picture, which the member had asked for. So when every word of the question is one a request
  for a clue is made of (`LesserKnownQuestion.NamesNoSubject`: no country, no "bollard", no number, no
  screenshot), the index draws picture chunks at random from every guide but PlonkIt
  (`IKnowledgeIndex.SampleAsync`, Qdrant's own random sample). Kept are pictures with words of their
  own — not a bare heading — one per guide, and not those PlonkIt has a tip like; `RandomPicks` of them
  lead the excerpts, and what the search found fills the places left. The same question then got
  raised lane-line tabs in Florida and Texas, with their picture. It costs no AI request, differs
  each time it is asked, and a failed draw only means the question is answered from its search. A
  follow-up ("another one please") is drawn for only when the questions before it named nothing
  either: after "any lesser-known bollard clues?" it is still about bollards, and is searched.

The bar was read off real pairs with the probe's `overlap` command (2026-11-10):

| Pair | Similarity |
|---|---|
| Meghalaya's taxis, in a document and on PlonkIt | 0.83 |
| Oregon's bollard ("28 Secret US Metas") | 0.69 |
| Sikkim's metal poles | 0.61 |
| Ukraine's flag car / leaf car (a slide's five-word caption) | 0.59 / 0.58 |
| Two different tips of one country | up to about 0.55, the odd one-line remark 0.61 |

At 0.57 about a ninth of one India document's chunks are marked, nearly all of them clues PlonkIt does
carry. It errs towards marking: a clue wrongly passed over costs one candidate of many.

### Tools: when the excerpts are not enough

The question is still retrieved and sent with its excerpts first. Alongside it, the model is offered
three tools (`Application/UseCases/AI/Tools/`). They used to be ruled out because requiring tool
support would exclude most free models; on 2026-10-23 all 17 free text-only, non-guardrail models
advertised `tools`.

- **`search_guides(query, country?, pictures_only?, source?)`** runs the bot's own search (the same
  lists, fusion and country boost) in the model's words. A named country is preferred, never required.
  `source` reads PlonkIt alone (`"plonkit"`, to check whether it carries a clue) or every other guide
  (`"other"`). It returns up to 6 new excerpts.
- **`read_guide(excerpt)`** reads more of the guide excerpt n came from: the same section first, then
  sibling sections, then the sections it sits in, then the rest. It returns at most 8 chunks or 6,000
  characters, and skips pictures whose only text is a heading. "Neighbours" are exact only for Google
  Docs and Slides, whose local keys are paragraph ordinals.
- **`species_range(name, country?)`** says where a plant, tree or crop is recorded, from GBIF (free, no
  key, no AI request). A scientific name is matched first, and a common name falls back to GBIF's
  vernacular names ("khasi pine" → *Pinus kesiya*). Records are counted per country, or per state or
  province when a country is given (Yucca filifera in Mexico: Nuevo León 384, Zacatecas 247 …). The
  result is one citable excerpt linking `gbif.org/species/{key}`, and its text says these are
  occurrence records, not abundance. It comes with a **map** of the records, attached when the answer
  cites it (below).
  - A common name that is no one species is read as the genus most species carrying it belong to:
    "cholla" is 49 species of *Cylindropuntia* against 16 of *Grusonia*. A genus is taken with at
    least 3 species and 60 % of those carrying the name, which leaves "pine", "bamboo" and "cactus"
    unanswered, as they should be.

**Plants are also looked up before the model answers** (`PlantRangeLookAhead`). Left to the model, the
tool was called in none of the 49 replayed answers on 2026-10-30, through two rewordings of its
description: given guides on India and Vietnam, the model took them for the answer, and "Khasi pines are
also found outside of India" stayed the rated complaint. So when a question asks where in the world
something is found — "where can I find Khasi pines?", "where does agave lechuguilla grow?", "which
countries have baobabs?" — `PlantRangeQuestion` reads the thing it asks about, and GBIF is asked while
the question is searched. A plant it can stand behind leads the excerpts found for the question. This
costs no AI request, needs no tool calling (it works with `AI:Tools:Enabled` off), and a question about
something else costs only a GBIF read or two.
- **Names are tried in the forms GBIF knows**: as written, with a binomial's epithet lower-cased
  ("Agave Lechuguilla" matches the genus *Agave* alone); in the singular ("Khasi pines" is unknown,
  "Khasi pine" is *Pinus kesiya*); and without a word like "trees". A lone word left that way is taken
  only by its scientific name: "dragon" is a common name of tarragon.
- **A question about one place is left to the model and the guides.** Within a country GBIF counts
  where people recorded a plant, not where it grows: 308 records of sugar cane in the Philippines, 21 in
  the top province, and none of the top eight in Negros, which grows most of it. Across the world the
  same counts do say where a plant is: Khasi pine in the Philippines, China, Thailand, India, Vietnam and
  Myanmar.
- **A question about one country is looked up within it** ("where in the US can you see cholla?",
  "where can I find tree yucca in Mexico?"), when the place is a country and GBIF holds at least
  `MinRecordsInCountry` (500) records of the plant there. Below that the records say where somebody
  looked: 308 of sugar cane in the Philippines, none of the top eight provinces in Negros, which grows
  most of it. Such an excerpt follows the guides instead of leading them. Until 2026-11-10 a question
  with the country between "where" and the verb was not read as a plant question at all.
- A taxon with fewer than 25 records is not offered, and the lookup gives up after 6 s. GBIF failing
  never fails the question.

**The map** (`GbifSpeciesRangeMap`). Members asked for it twice: "Please show the GBIF distribution",
"I would have liked a distribution map". It is drawn from GBIF's own tiles, free and without a key:
its base map (`tile.gbif.org`, from OpenStreetMap data, credited in the picture's footer) and over it
the density of the species' records in hexagons, purple for few and yellow for many, a little
translucent so the names under them still read.
- The frame is the country counted (its mainland: the lower 48 states for the US, from
  `CountryBounds`, computed from Natural Earth's public-domain outlines), or the countries holding at
  least 5 % of the records each. A range that keeps to one part of the world is then cut down to
  where its records are, and drawn again at a finer zoom when that leaves less than 1,000 pixels; the
  world and a single country are shown whole.
- GBIF's density tiles take one filter, and it is the species. A map framed on one country therefore
  shows the neighbours' records within the frame too — cholla's map of the United States is purple
  well into Mexico — and its title says "records in and around United States". The counts in the
  excerpt's text are the country's alone.
- The picture is stored in the image relay and uploaded with the answer like any relayed picture, so
  it needs `AI:ImageRelay:PublicBaseUrl`. Maps are kept as long as the counts (`CacheHours`).
- It takes about a second (12 to 30 small tile requests) and has `Map:TimeoutSeconds` (8); whatever
  goes wrong, the range is offered in words.
- Look at one with the probe: `map "khasi pine"`, `map cholla --country US`.

Tool results are numbered excerpts that continue after the last number, in the prompt's own format.
Anything already offered is skipped. They are cited, listed and attached like any other excerpt, and
the list stops at [99], the highest number the citation resolver reads; the model is told when it is
full. When each tool is worth calling is said once, in that tool's description: a *partial* answer is
the reason (a question asking for every or exactly which places when the excerpts name some; a list cut
short; a user saying the guide says more; where a plant grows). The system prompt's tools paragraph
(about 100 words) says only what holds for all of them: several calls can go in one round, the user's
own words are searched first when the excerpts describe something related but different, and searching
comes before "the guides don't cover this".

**The loop** (`AiAnswerLoop`):
- Tools are offered only on a chain of tool-capable models, never to the fallback router, which picks
  a model at random. With no such chain, the question is answered in one call as before.
- A round's calls run together, and its searches share one embedding request.
- A search that offers nothing new says so. One that offers nothing from the country it was about (its
  `country` argument, or the countries its words name) is prefixed "None of these new excerpts is from
  X. If it is X you need, the guides seem to have nothing more on it than you have: answer with what
  you have." It is logged as `OffTarget`. A search naming no country is never judged by the question's
  country, because comparisons need the other countries' excerpts.
- After `MaxToolRounds` (2), after `AnswerDeadlineSeconds` (90) from the question's arrival, when the
  excerpt list is full, or when the allowance cannot pay for another round, the next call has to
  answer. It is sent with `tool_choice: "none"`, the tools still declared (some providers refuse a
  conversation holding tool calls once none are), and a last user message saying in words that no
  more tool calls are possible.
- **A tool call written as text is never posted.** With `tool_choice: "none"` alone, nemotron-3-ultra
  wrote the call out (`<tool_call><function=search_guides>…`) instead of answering in 6 of 49 replayed
  answers on 2026-10-29, and the bot posted it. Such a reply now goes to the rescue below, with the
  same model allowed; without tools it answered those questions correctly.
- **The rescue.** If a later call fails or does not answer, one last call is made without tools, with
  every excerpt gathered put into the single-shot prompt. It is not made when the provider can't be
  reached or is throttling our key.
- A provider that refuses tools ("No endpoints found that support tool use") gets the question again
  without them, from the same models, on the retry too. A retry after the deadline goes out without
  tools.

**Two rounds, because a third never helped.** In the 2026-10-29 replay with three rounds allowed, 11
answers took a third round and none cited what it found; six of them then wrote the call as text. The
second round was cited in 5 of the 12 answers that reached it on 2026-10-30.

#### Measuring whole answers

Replaying retrieval tells you what a question is offered; the probe's `answer` command tells you what
it is answered. Every rated answer of a feedback export runs through `AskAiHandler` and its real
collaborators: the embedder, the read-only index, the live model roster, the tool loop and GBIF. Only
these are replaced:
- the conversation store: one branch is rebuilt from the export, with the excerpts the previous answer
  cited where the export kept their chunk ids;
- the allowance, which is unlimited and fresh per answer;
- Discord: nothing is posted or stored, and relayed pictures are listed by their link;
- the HTTP resilience pipeline, which `PacedRetryHandler` mirrors.

`--judge` has a free model compare the old and new answer. Use one from another family than the model
that wrote the answers. On 2026-10-29 the judge was nemotron-3-ultra, which had written 47 of the 49
answers, and it never once said "same". Treat verdicts as indicative and read the answers. Discord
screenshot links expire within about a day, so screenshot questions cannot be replayed fairly.

Measured on 2026-10-30, all 49 rated answers of the 2026-10-23 export, judged by dots-3-note-preview:

| | Tools on (2 rounds) | Tools off |
|---|---|---|
| judged better than the rated answer (41 without screenshots) | 37 | 38 |
| tool call posted as text | 0 (6 on 2026-10-29) | – |
| answers with a picture | 44 | 42 |
| requests per answer | 3.16 | 2.00 |
| median time; answers that used tools | 14.4 s; 43.7 s | 10.8 s |

The judge could not tell them apart. Reading the answers can: tools won clearly on questions asking for
every place or comparing two countries (12 Gen 2 and 13 shitcam countries against 2 and 7; a full
Thailand–Philippines table against "no Philippine markers in these guides"). They lost in 2 of 17,
where a long prompt led the model to misread an excerpt it already had. `species_range` was not called
once, not even for the Khasi pine questions, although its description names that case; that is why
plants are now [looked up before the model answers](#tools-when-the-excerpts-are-not-enough).

### Naming the plant in a screenshot

Asked "what kind of cactus is this?" with a screenshot, the free chat models named the species of a
look-alike guide picture and gave that guide's country (2026-11-09 feedback). They cannot identify a
plant reliably and cannot say how sure they are. **Pl@ntNet** can: an image-based plant identification
service, free up to 500 identifications a day per account (reset at 00:00 UTC), commercial use allowed
within that, attribution appreciated rather than required (their pricing FAQ and terms, read
2026-11-12). The excerpt's source line reads "Pl@ntNet" and links to the service, which is the credit.

`PlantIdentificationLookAhead` runs beside retrieval, like the GBIF look-ahead, when three things hold:
`AI:Tools:PlantIdentification` is on **and has a key** (nothing is ever sent without one), the question
comes with a picture — its own attachment, or the branch's latest screenshot for a follow-up like "and
what tree is that?" — and the question asks what plant it shows (`PlantIdentificationQuestion`: a plant
word plus "what … is this", "identify", "is this a …"). A question about bollards is not sent because a
tree stands in the frame; each identification is one of the day's 500.

`PlantNetPlantIdentifier` downloads the screenshots — the question's pictures, up to `MaxPictures` (5),
sent together as views of one plant for one identification — as JPEG or PNG (a WebP, GIF or BMP is
converted to JPEG with SkiaSharp), up to `MaxImageBytes` each, posts them as files to
`POST /v2/identify/{Project}` with the key in the query, `nb-results=CandidatesConsidered` (30) and
`detailed=true`, and reads the candidates with their scores, common names and GBIF keys, and the genera
scored on their own. A picture it cannot send is left out and the rest go. What comes back is offered first among the excerpts
(`PlantIdentificationExcerpt`): the best candidate as *the* identification with its confidence when its
score clears `MinConfidence` (0.25 — a Street View frame is a poor photograph, so a clear match scores
0.3–0.6), as a guess below it, and the runners-up either way, so a member can tell a sure identification
from a toss-up. A best candidate over the bar is also looked up in GBIF by its scientific name and its
countries and map follow as a second excerpt, exactly as a "where" question gets them. The service's
"Species not found" becomes an excerpt saying so, so the model does not name a look-alike. The system
prompt tells the model to take the excerpt's identification and cite it.

Answers are cached by the screenshot's link without its signature (`CacheHours`, 24), so the usual
follow-up costs nothing. The adapter stops at its own `MaxRequestsPerDay` (450, counted in memory) before
Pl@ntNet's 500, and once the service answers 429 it asks nothing more that day. In both cases the member
is told beneath the answer (`AiAnswer.Notices`: "Plant identification (Pl@ntNet) has used today's
allowance; the plant was judged from the picture alone."), as they are when the service cannot be
reached; a guess must never pass for a lookup. A picture that cannot be sent at all (an SVG, too large)
is only logged. Pl@ntNet keeps the picture in memory for the identification and logs the request, not
the image.

#### Where the screenshot was taken (#485)

Pl@ntNet sees only the picture, and its world flora is learned mostly from European photographs: asked
about a screenshot from "just south of Boston", it offered European trees, and a Bulgarian screenshot of
black pines came back as red pine, a North American tree Bulgaria has never recorded (2026-11-15). So
when the member says where the screenshot was taken, the candidates are weighed by what grows there.

- **Reading the place** (`ScreenshotPlaceReader`, pure): coordinates or a Google Maps / Street View link
  (`@42.25,-71.00`; a bare pair needs three decimals or N/S/E/W, so scores are never places), a town
  (GeoNames' towns of 15,000 people or more — `GeoNamesPlaceDirectory`, `cities15000.zip`, CC BY 4.0,
  downloaded once into the data directory — with other names such as Saigon or Bombay for towns of half
  a million or more), a state or province (Natural Earth's admin-1, as the region maps read it), or a
  country (`IsoCountries.Gazetteer`: every country, with the gazetteer's adjectives and short forms — not
  the guide index's, so a country no guide covers is still a place). The question is read first, then
  the member's earlier messages in the branch, latest first. A town counts only after a word that places
  it ("in", "near", "south of", "outside", "it's") or before "area"; a region also when capitalised; a
  name followed by a plant word is a plant ("Norway spruce", "Aleppo pine", "Mexican fan palm"); a few
  dozen everyday words are never places ("taken in spring"), or only with a capital ("near Reading").
  The most exact place the rest of the text agrees with wins: "Quincy, MA" over Quincy, Illinois;
  "Georgia" the country, "Georgia, USA" the state; "in montana" the state, not the Bulgarian town, unless
  the branch said Bulgaria. Two countries and nothing more exact ("Bulgaria or Romania?") is no place.
- **Counting the records** (`GbifPlantRecordCounter`): one occurrence search per area for all candidates
  at once, counted by a `taxonKey` facet (about 0.3 s for 30 species). The facet is over `taxonKey`, not
  `speciesKey`, because about one key in thirty that Pl@ntNet gives is a GBIF synonym (Monterey cypress
  as *Hesperocyparis macrocarpa*), whose records only that facet counts under its own key. Near a town or
  coordinates means within `Location:RadiusKm` (50); a region counts its rectangle; a country the whole
  country, which is also asked separately for a point or region, for the next rule.
- **Weighing** (`PlantLocationWeighting`, pure): each image score times (records near + 1) to
  `RecordsWeight` (0.5), times `UnrecordedFactor` (0.1) when the country has no record of the plant at
  all. On the five screenshots of #485 this put eastern white pine first on a hazy frame near Boston where
  every candidate scored about 1 % (7,267 records within 50 km against 209 for American elm, the
  picture's favourite), native Scots and black pine over a planted white pine and the unrecorded red
  pine in Bulgaria, and left a 52 % Norway spruce first near Boston — Norway spruce is planted all over
  New England (385 records within 50 km), so that European answer was right. With a place, the best
  candidate is named as *the* plant only when its share of the weighed scores clears `MinConfidence` and
  its own image score clears `MinImageScore` (0.05): records can lift a candidate the picture barely
  supports, and that is a likelihood, offered as "the likeliest there", not an identification.
- **Why not Pl@ntNet's own regional floras**: `/v2/projects?lat&lon` names the region's flora
  (`k-northeastern-u-s-a`, free and unlimited), but identifying against it only filters the same scores
  (measured: Picea abies 0.523 in both), and its lists leave out what is only planted — no *Eucalyptus*
  in `k-brazil`, no *Pinus radiata* in `k-new-zealand` or `k-southern-africa` — the clues a player most
  needs. Its species lists are also too slow to read at answer time (about 60 s per 1,000 species).
- **The excerpt** says where the member placed the screenshot, the records of each candidate there, the
  genus when Pl@ntNet is sure of it (on a Street View frame it often is when the species is a toss-up:
  *Pinus* 83 % against 13 % for the best pine), and names the picture's favourite as unlikely there when
  the country has never recorded it. Beneath the answer the member reads what the candidates were weighed
  by ("Plant candidates weighed by GBIF records within 50 km of Boston (Boston, Massachusetts, United
  States).") — so a misread place shows — and, when no plant could be named, how to get a surer answer: a
  close crop of one plant, and where it was taken if they did not say.
- **A follow-up that only says where** ("it's near Boston though") under a plant question weighs the
  branch's screenshot again for that place. It costs no identification: Pl@ntNet's answer never depends
  on the place, and is cached by the pictures. A follow-up asking about something else ("what about the
  bollards in Bulgaria?") is left alone (`PlantIdentificationQuestion.MayBeAboutThePlant`: a plant word,
  or a statement rather than a question).

The places are read at start-up (`RegionBoundariesWarmup`) when plant identification has a key; a
question asked before they are read, or that waits on them for more than 3 s, goes without its place.
To see every step for a screenshot — the place, Pl@ntNet's order and the weighed one with the records,
the excerpt — run the probe's `plant` command (see [its README](../Tools/GeoClubBot.RetrievalProbe/README.md));
its answers are cached, so trying other weights with `--set` costs no identification.

### A map of the regions an answer names

Answers often name first-level regions — "far north-eastern Vietnam: Lạng Sơn and Quảng Ninh" — and a
player who does not know where those are learns little from the names. After the answer is written,
`RegionLocator` reads it for region names and attaches a small map of their country with them coloured
in, numbered after the last source and listed with the sources as a picture.

- **Boundaries**: Natural Earth's 1:10m admin-1 states and provinces (public domain; the 1:50m file
  covers only a dozen large countries). `NaturalEarthRegionBoundaries` downloads the GeoJSON (about
  40 MB) once into `AI:Tools:RegionMap:DataDirectory` (`ai-data`), reads it on a background task
  started at host start-up (`RegionBoundariesWarmup`) and keeps each region's names (English, local,
  alternatives, the geonames one) and its outline, straightened by `SimplifyToleranceDegrees` (0.01°,
  invisible on a country map, a tenth of the points). A country's ISO code comes from `iso_a2`, or from
  the `iso_3166_2` prefix where Natural Earth writes `-1`. An answer never waits for the file: while it
  loads, there is no map.
- **Matching** (`RegionMention`, pure): the answer's and the question's countries come from the
  guides' gazetteer, as retrieval finds them; for each (at most three) the answer's text is searched
  for the country's region names — accents and case aside, whole words, the longest name winning
  ("North Sumatra" is not Sumatra). Names that are plain words (Ghana's *Central*, *Northern*, many a
  *Capital*) count only beside "region", "province" and the like. The country with the most regions
  named gets the map; one map an answer, at most `MaxRegions` (15) regions on it.
- **Drawing** (`RegionMapDrawer`): GBIF's base-map tiles framed on the country exactly as a species map
  is (`SpeciesMapPlan.ForCountry`, the same `CountryBounds`), the outlines filled red over them, each
  region labelled at Natural Earth's label point, the title and the credits (OpenStreetMap, OpenMapTiles,
  GBIF, Natural Earth) underneath; stored in the image relay like the species maps, so it needs
  `AI:ImageRelay:PublicBaseUrl`. Cached by country and regions for `CacheHours`.
- **Shades for how common something is**: the model can ask for a map itself through the `region_map`
  tool (`ToolEnabled`), giving each region a share from 0 to 1; the map shades them, darker where the
  share is higher, labels each with its percentage, and its title says so. Its description tells the
  model to call it when a clue is more common in some regions than in others, and not for regions named
  in passing, which the map after the answer covers without a call. When the model asked for one, the
  map after the answer is not drawn again.

Everything here costs no AI request. The map after an answer has `TimeoutSeconds` (8); whatever fails,
the answer goes out without it.

### The clue of the day

The lesser-known clues in the indexed guides are only seen when someone happens to ask the right
question. `AiClueOfTheDayJob` (`AI:ClueOfTheDaySchedule`, read in `AI:ClueOfTheDayTimeZone`) posts one to
`AI:ClueOfTheDay:TextChannelId` on a schedule; `/ai clue-now` posts one at once, in the configured channel
or — `here: true` — in the channel the command is given in, which works before the feature is turned on.

`PostClueOfTheDayCommand` draws clues the way a question for "a clue I don't know yet" does
(`ClueSampler.DrawAsync(count, excludeMainGuideClues)`: random picture chunks of the guides other than
PlonkIt, with words of their own, one per guide, those PlonkIt has a tip like left out while
`ExcludeMainGuideClues` is on), takes the first not posted within `NoRepeatDays` (180; the posts are kept
in `AiCluePosts`), and posts it shaped like an answer (`ClueOfTheDayPost`, pure): the `Heading` with the
guide's title, the guide's own words of the picture (cut at a sentence past 900 characters), the picture
as **[1]**, uploaded from the relay exactly as an answer's pictures are, and the guide cited beneath. The
posting goes through `IAiChannelPublisher` → `DiscordAiChannelPublisher`, which reuses the gateway's
answer-posting code without a message to reply to. The post is recorded whether or not the message went
out, so a failed post does not make the same clue the next day's.

**The vision check (#555).** Drawn by their words alone, the posts showed whatever picture came with them:
a bar-chart icon, an orange triangle, an arrow, a difficulty badge, a heat map of where a roof ornament is
found with no roof in sight; and the guide's words copied as they stood rested on what only the guide
held ("double the size of a normal one", a village described without its name, which only the heading
gave). With `Check:Enabled`, `ClueOfTheDayCheck` shows a free vision model each candidate in turn, at most
`Check:MaxCandidates` — the picture (inline from the relay), the country, the guide's headings and words
(prompt and checks in `ClueOfTheDayCheckPrompt`, pure). It answers whether the picture shows the clue as a
player would see it (not an icon, shape, badge, chart, map alone, title card or text) and whether a clue
that stands alone can be told, and for one that passes writes one to three sentences: what to look for,
and where. The first approved is posted with that explanation first and the guide's words beneath as a
quote (`> *The guide:*`), the model named in the "via" line. Those turned down are recorded in
`AiCluePosts` with `RejectedReason` and no message, so they are not looked at again within `NoRepeatDays`.
Each look claims one request from the day's whole allowance before it is made. When no look can be had
— no free vision model (the request is given back), the allowance spent, the provider rate-limiting, or
requests that fail — the first candidate not turned down is posted **unchecked**, as before the check (the
user's choice); when every candidate looked at was turned down, nothing is posted that day
(`ai.clue_of_the_day_all_rejected`), and `/ai clue-now` draws again.

**Held to the guide's clue, with all its pictures (#606).** One explanation told members to look for "M41
painted on the road": the road's name, which Google draws over a Street View picture and the game never
shows. The prompt now lists what Google draws and has only the clue the guide's words name explained. The
bot also checks: an explanation giving a road number (`M41`, `BR-101`) that is not in the guide's words,
headings or title is dropped, and the clue is posted with the guide's words alone. The same post showed the
river but not the map the guide sets beside it. A picture is a chunk of its own, so a draw brings one of
them; `ClueCompanions` (pure) now adds the guide's other pictures with the same link, section and words, in
the guide's order, at most `AI:MaxImagesInReply` in all. Every one of these chunks is recorded in
`AiCluePosts`, so the same words do not come back with the next picture. The check still looks only at the
picture drawn.

Off by default: a channel has to be chosen first (`Enabled` with no `TextChannelId` fails start-up
validation). The schedule key must be present even while the feature is off, as every job's must.
### `/ai quiz`

A way to practise with the pictures the club has chosen to index, as a game (#491).
`/ai quiz [country] [difficulty] [lesser-known]` posts one guide picture with **four answers** as
buttons. Without a country it asks what the picture's clue tells (#538): *"Which country is this?"* of a
picture whose guide tells the country, *"Where in Japan was this picture taken?"* of one whose guide
places it in part of the country (both kinds are drawn together, so each comes up as often as there are
pictures of it). With a country, asking which country would be no question, so it asks *"Where in X was
this picture taken?"* for a regional clue, and otherwise *"What in this picture is typical of X?"*.
`difficulty` is easy, medium or hard; left out, easy and medium are drawn.

**Rating.** The first quiz drew any captioned picture. It showed a guide's header card (flag, outline,
`.lv`), maps with the town names printed on them, and a car with nothing else in sight. Now a free vision
model looks at each picture once (`QuizPictureRater`, prompt and checks in `QuizRatingPrompt`, pure). It
is shown the picture and the guide's words (which the player never sees) and writes, for each kind of
question, *no* or a difficulty plus the right answer and three plausible wrong ones. "Country shown" and
"Region shown" lines come first and veto those questions. Wrong countries must resolve to three other real
countries (`IsoCountries`), and every answer must be distinct and short enough for a button. A picture
that makes no question is stored too, so it is never paid for twice.

The model's own "shown" lines were not enough (#538): a map of Oslo, labelled with the town, and a lamp
arm captioned *"These are basically not seen in Southern Lima"* were both asked as *"Which country is
this?"*, and a guy-wire the guide places in far northern Honshu was asked as *"Which country?"*, which
tests nothing the guide says. So the reply now also says whether the picture is a **map** (never asked),
copies out every word **written** on it, and names the **lesson** of the guide's words: *country*,
*region* or *neither*. The bot checks the writing itself (`QuizPictureText`, pure): a country named
anywhere (`IsoCountries.Gazetteer`), the country's internet domain, a town or region of the picture's own
country, or a city of a million people anywhere (GeoNames and Natural Earth through `KnownPlaceDirectory`,
the lists the plant identification reads, warmed at start-up while the quiz is on) withholds every
question. Towns abroad are left alone: "Most" is a Czech town and "Orange" a French one. Writing that spells
out a regional answer or half a clue's words withholds that question. The lesson decides the rest:
*country* allows the country and clue questions, *region* the regional and clue ones, *neither* none (a
reply without a lesson prefers the region). A picture with writing is left for a later run, unrated, while
the town lists cannot be read. Each withheld question is logged with its reason, and the probe's `quiz`
report shows the map flag, the writing, the lesson and what was withheld. Ratings live in Postgres
(`AiQuizItems`/`AiQuizItemQuestions`), keyed by chunk id with a hash of the picture and its words: a guide
re-indexed with other words is rated again, and `AI:Quiz:Rating:Version` re-rates everything.

**Inset maps** (#625). PlonkIt sets a small map into most of its regional pictures, with the region shaded
or pinned. Such a picture is a photo, not a map, and the inset carries no writing, so every check above
passed it and *"Where in Rwanda was this picture taken?"* showed the answer. Two checks now find it:

1. **By the margin** (`IInsetMapDetector` → `SkiaInsetMapDetector`, no request): these maps stick out past
   the photo, and the rest of that side is transparent. The picture is a photo solid up to one side, and a
   strip past it that is partly drawn on. On 995 of production's WebP pictures (2026-12-25) it found 616 of
   617; of 6,818 PNGs it took 32, among them maps and a few logos, which make poor questions anyway.
2. **By the model**, for a map lying wholly inside the photo: the *Inset map* line of its reply.

Either withholds the country and the regional question and keeps the clue question, which the map does not
answer. A picture found by its margin still costs its one request, since only the model can write the clue
question, but it is asked for that alone, and `QuizPictureDraw` puts such pictures **last**, so a night's
share goes to the others first. Nothing is rated on the spot from one unless a clue question is wanted.

Pictures rated before are checked by their margin when drawn: their country and regional questions are
deleted for good (`IAiQuizItemRepository.WithholdAsync`) and the draw repeated, so the rating version did
not have to rise. One of those with a map wholly inside the photo stays until it is reported (🚩).
Practice drops such a question from the member's queue, and *which one is from X* never uses such a picture.

**How to tell** (#583). For each question it judges fair the model also writes one short line on how to
tell the right answer from the picture (*"bottle-shaped guy-wire guards → far northern Honshu"*), from the
guide's words only, or "no". The guide's words are often long and cut off, or say more than the picture
shows. The line is read by `QuizRatingPrompt` (one sentence, at most `MaxTellLength` characters, else
left out), stored on the question (`AiQuizItemQuestion.HowToTell`) and the round, and shown as
*💡 How to tell* above the guide's quote and link, in the verdict and at the reveal. It costs no request.

**Why not** (#584). With the wrong answers the model writes, per wrong answer, one short line on what
would have pointed to it instead (*"Latvia: bollards there have a white reflector"*), told to leave out
any it cannot back and that fewer lines beat a guess. The lines are not checked against the guides: that
would cost an embedding request per wrong answer, and the user chose the model's word alone. A line is
kept only when it names one of that question's wrong answers (countries by any of their names), so it
always sits under the answer it is about (`AiQuizItemQuestion.DecoyNotes`, in the order of the wrong
answers; `AiQuizRound.OptionNotes`, in the order shown). A wrong guess's verdict shows the line on the
answer picked (*🔎 Why not Latvia*), and the reveal shows all of them.
`AiQuizRatingJob` (`AI:QuizRatingSchedule`, after the caption job) rates pictures within its own share,
drawn a random country at a time (`QuizPictureDraw`), so a country with a large guide does not fill the
quiz. When no rated picture fits a member's choice, `StartQuizRoundCommand` rates up to
`OnTheSpotRatings` drawn pictures from the day's whole allowance while they wait. If those requests aren't
available, it says the choice is not ready yet.

**Topics** (#581). The model also tags each picture with one topic from a fixed list — bollards, utility
poles, road signs, licence plates, road lines, vegetation, architecture, landscape, cars & vehicles,
Google car & camera, writing & language, other — with the guide's section as a hint (`AiQuizTopics.Parse`
also reads common words such as "trees" or "license plates"; anything else is *other*). `/ai quiz topic:`
draws only that topic, from the stored ratings or a picture rated on the spot; the topic is shown in the
question's heading and kept by ▶️ *Another* (its button id carries `t{n}:` before the country). Pictures
rated before version 5 have no topic and are never drawn for one until rated again.

Measured with the probe on 2026-11-21 (`quiz`, about 70 production pictures). The only free vision
model that day, `nvidia/nemotron-3.5-super-vl:free`, reasons before answering. With no bound on that, it
spent a 400-token budget thinking and wrote nothing, every time. With reasoning `off` it answered in about
8 s but ignored the rules for wrong answers: they were often the guide's real clues, or printed road
numbers. On `low` it follows them, thinking for 2,300–4,000+ tokens (about 30 s). With an 8,000-token
budget about one reply in five is still lost to thinking and retried another night. The chat request
carries this as `AiChatRequest.Reasoning`, sent as OpenRouter's `reasoning` object; every other caller
leaves it null, which keeps the model's default. With the tightened rules, about half the pictures make
a country question, and a few make none.

**Playing.** A round (`AiQuizRounds`, options in the order shown) is recorded before the message is
posted, and the message id after. Anyone may guess once (`AiQuizGuesses`, keyed by round and member).
The guesser privately sees whether they were right, the guide's explanation and their score. The public
message shows a running count ("5 guessed · 3 right"). The answer is shown to everyone when the asker or
someone with Administrator or Manage Messages presses *Reveal*, or after `RevealAfterMinutes`
(`AiQuizRevealJob` every minute → `IAiQuizMessages`, so a restart catches up). Then the right button
turns green and the rest are disabled. Rated pictures never asked come first, then those asked longest
ago. With `lesser-known`, PlonkIt's pictures and the clues PlonkIt has a tip like are left out.

**Learned difficulty.** The model's difficulty is a first guess: it rated the Monaco harbour hard (#538).
Each question keeps the model's rating (`RatedDifficulty`) beside the one it is asked at (`Difficulty`).
Once `AI:Quiz:Learning:MinGuesses` (5) members have guessed a picture's question of a kind, over every time
it was asked, the share right decides: at least `EasyAtPercent` (70) is easy, at least `MediumAtPercent`
(40) medium, less hard (`AiQuizDifficultyLearning`, Domain). It is judged again on every guess, counted from
the stored guesses (`IAiQuizRoundRepository.ReadTalliesAsync`) rather than kept as a counter, so two
guesses at once lose nothing for good, and a re-rated picture starts with what members made of it. The
draw filters on the learned difficulty. A round keeps the points it was posted with.

**Scores.** A right answer scores 10, 20 or 30 for easy, medium or hard; a wrong one loses a third of
that, 3, 7 or 10 (`AiQuizScoring`, Domain, #588), so blind guessing among four breaks even instead of
earning free points. Scores from before #588 (1/2/3, nothing lost) were multiplied by ten, keeping the
leaderboard's order. A total can be negative.

**Speed points** (#578). A right answer scores in full for `AI:Quiz:Speed:FullPointsSeconds` (30) after
the question is posted, then less, evenly, down to `LowestPercent` (50) of its value at the reveal
(`AiQuizSpeedRule`, Domain); a wrong answer's cost does not change with time. Each round stores the rule it
was posted with (`SpeedFullSeconds`, `SpeedLowestPercent`; none for rounds from before), so a settings
change never rescores a round under way, and the question says the rule. The verdict says what a slow
answer scored of its value and when it came; the reveal names the three fastest right answers.

**Answer streaks** (#587). Each guess stores the member's run of right answers with it (`Streak`, 0 for a
wrong one) and any bonus (`BonusPoints`, included in `Points`). The answer that brings a run to one of
`AI:Quiz:Streaks:Milestones` (5, 10, 20) scores `BonusPercent` (50) more of what it scored
(`AiQuizStreakBonus`, Domain); a run reaches each milestone once, so each pays once per run. A member's
current streak is their latest guess's, their best the longest (`ReadStreaksAsync`). The verdict shows the
run and the next milestone, or that a wrong answer ended it; `/ai quiz-scores` shows runs of 2 or more
beside each member, and the member's own current and best. Migration `AddQuizAnswerStreaks` worked out the
runs of the guesses made before it (`BackfillStreaksSql`); no bonus was paid for them.

**Reports** (#582). Each question has a 🚩 *Report* button, which offers four reasons privately (gives the
answer away, wrong answer, too easy, unclear). Each report is kept (`AiQuizReports`, one per member and
question, for improving the rating prompt later). An admin's report (Administrator or Manage Messages)
retires the question at once; otherwise `AI:Quiz:Reports:MembersToRetire` (2) different members' do
(`AiQuizReportRule`, Domain). A retired question (`AiQuizRetiredQuestions`, keyed by picture and kind, apart
from the rating so it outlives a re-rating) is never drawn: the draw leaves it out, and the handler skips
it among a picture's questions, rated on the spot too. With `Reports:ChannelId` set, every report is posted
there with the picture and a Retire or Reinstate button for admins. Reinstating dismisses the reports so
far, so only new ones count.

**Review** (#585). `/ai quiz-admin review` (Manage Messages) shows admins one question at a time,
privately: the picture and the question as it would be asked, the answer and wrong answers, the rated and
learned difficulty, the writing the model copied off the picture and why questions were withheld (both
stored on the rating since #585; older ratings show neither), the model, members' guesses and the reports.
The list (`IAiQuizItemRepository.ReadReviewAsync`) puts questions with open reports first, most reports
first, then questions of the current rating no admin has looked at, newest first. **Keep** marks the
question reviewed (`AiQuizItemQuestion.ReviewedAtUtc`) and answers its reports; **Retire** retires it; both
take it off the list until it is reported again. `list: retired` walks the retired questions, newest first,
to **Reinstate**. A re-rating replaces the question, so it is reviewable again.

**Series** (#576). `/ai quiz count:N` (2–`Series:MaxQuestions`) runs a quiz night: `StartQuizSeriesCommand`
draws every question at once through the single question's own handler, with the same filters and each
picture left out of the next draws (`StartQuizRoundCommand.ExcludedChunkIds`, also passed to the database
draw, which would otherwise keep offering never-asked pictures first). It stops at the first draw that finds
nothing, since each may rate a picture on the spot, and asks what it found. The rounds carry the series
(`AiQuizSeries`, `SeriesId`, `SeriesPosition`, `SeriesSize`); all but the first wait `IsQueued`, unseen and
unguessable. Each is open `Series:QuestionSeconds`, and speed points fall over that time (full for 30 s,
half by a minute). `AiQuizSeriesJob` (`AI:QuizSeriesSchedule`, every 5 s) sends `AdvanceQuizSeriesCommand`:
a question whose time is up is revealed and the next posted in the channel (`IAiQuizMessages.PostRoundAsync`);
after the last, the series ends with a scoreboard of itself alone (`QuizSeriesScoreboard`,
`PostSeriesEndAsync`). A question its starter or an admin revealed early is followed at once. The job reads
the database only while `QuizSeriesActivity` says a series may run: set when one starts and at start-up,
cleared when a look finds none, so a restart carries a series on. The minute reveal job leaves series
questions alone. One series runs per channel; ⏹️ *Stop series* (its starter or an admin) reveals the open
question, deletes the queued ones and posts the scoreboard. Series answers count on the leaderboard and
for streaks like any other.

**Practice** (#579). `/ai quiz-practice` asks one member privately (ephemeral, ▶️ *Next* keeps going):
`StartQuizPracticeCommand` takes a question of their queue that is due (`AiQuizPracticeCards`, keyed by
member, picture and kind), else draws a new one through the single question's handler, leaving out every
picture already in their queue. The round is an `AiQuizRound` with `PracticeUserId`: never posted, no
guess stored, so it counts towards no points, streak, stats or learned difficulty; the answer
(`AnswerQuizPracticeCommand`) reveals it, and the reveal job leaves it be. `QuizPractice.RecordAsync` moves
the queue for every answer, public ones included: a miss joins it or starts again at a day; a right answer
to a due question moves it on, 1 → 3 → 7 → 21 days (`AiQuizPracticeCard.Intervals`), then it is learnt. A
due question whose picture left the index or whose question was retired leaves the queue. No reminders.

**Which one is from X** (#580). `/ai quiz kind:which one` (also for a series, and ▶️ *Another* keeps the
kind) shows four pictures lettered A–D and asks which is from the country. `QuizLookAlikeQuestion` draws a
rated picture of X (any of its questions, the topic and lesser-known filters applied), then its 40 nearest
pictures of other countries by the stored image vector (`IKnowledgeIndex.ReadLookAlikesAsync`: a Qdrant
query by point id, no embedding request), keeping the closest of three different countries among those
rated askable in the current rating (`ReadAskableAsync`, so no giveaway or map). The four, shuffled, are
drawn 2×2 by `SkiaQuizPictureComposer` (cover-cropped, lettered badges), and a free vision model asked once
(`QuizLookAlikeCheckPrompt`, pure) must answer that they show the same kind of thing and that none gives its
country away; else the next picture of X is tried (3 at most). Without a model or allowance it is not asked
at all. The composed picture is stored in the image relay; each wrong letter's note names its country and
quotes that picture's guide words. The difficulty is the one asked for, else medium; such a question never
joins the practice queue, since it is put together when asked. A report retires the target picture as a
"which one" target; the review walk lists only rated questions, so it does not show these.

**Stats** (#586). `/ai quiz-stats` (ephemeral; admins may pass `user:`) reads every answer a member
gave (`ReadAnswersAsync`: the round's country, the region that was right for "where in X", the picture's
topic from `AiQuizItems`, the option picked) and folds them with `QuizStats.Of` (pure): accuracy by
country, by region and by topic (8 lines each, most answered first), the countries missed most and, from
"which country" questions, the countries taken for others; it ends with a `/ai quiz country:` hint for the
country missed most. Every answer counts, series and daily ones included.

**Daily question** (#577). With `Daily:ChannelId` set, `AiQuizDailyJob` (`AI:QuizDailySchedule` in
`AI:QuizDailyTimeZone`, 18:00 Berlin) sends `PostDailyQuizCommand`: a question drawn at medium, easy when
none is ready, from the whole pool, through the single question's handler, then made the day's
(`AiQuizRound.MakeDaily`: `DailyDate`, revealed when the next is due as `IQuizDailySchedule` reads the same
keys, no speed points since everyone gets the day). It is posted through `IAiQuizMessages.PostRoundAsync`;
a unique index on `DailyDate` and a check before drawing keep it to one a day, and a question whose post
failed is kept so the day is not drawn twice. The minute reveal job shows its answer. Nobody asked it, so
only admins may reveal it early; it offers no ▶️ *Another*. `/ai quiz-admin daily-now` posts today's
ahead of time. The **daily streak** is computed from the guesses (`AiQuizDailyStreak`, Domain,
`ReadDailyStreaksAsync` over the last 400 daily questions): days in a row answered right, back from the
latest; a wrong answer or a day left unanswered once revealed ends it, while today's open question neither
counts nor ends it until answered. The verdict shows it, or the run a wrong answer ended; `/ai quiz-scores`
shows runs of 2 or more (📅) and the member's own.
`/ai quiz-scores` shows the best members over all time and over the last `LeaderboardRecentDays`, ties
sharing a rank, with the member's own standing. Buttons of messages from before #491 still work:
*Another* draws a new question, and the old self-judged buttons say the old quiz kept no score.
`AI:Quiz:OnlyInAllowedChannels` keeps the quiz to `AI:AllowedChannelIds` when that list is set.

### Knowledge gaps: which guides to add

Admins could not see which questions the index answers badly. Every question is judged as it is answered
(`WeakRetrieval`, pure) and recorded in `AiRetrievalGaps` when its retrieval was weak, because the
conversation itself is swept by retention:

- **nothing found** — the index offered no excerpt at all;
- **nothing from the country** — the question names one country (the guides' gazetteer, every spelling
  the index files it under) and no excerpt offered was from it: the clearest sign a guide is missing;
- **nothing cited** — excerpts were offered and the answer cited none of them.

Fused scores are ranks, not similarities, so no score bar is used. Each record keeps the question (cut to
500 characters), its country and its topic (`ChunkTopicClassifier`, the ingestion's own reading of
"poles", "bollards", …). `/ai gaps [days]` (`ReadKnowledgeGapReportQuery`, admin) groups those records and
the answers rated 👎 in the feedback archive (with their comments) by country and topic, largest group
first, with a couple of example questions each (`KnowledgeGapReportText`, pure). `AiKnowledgeGapReportJob`
(`AI:KnowledgeGapsSchedule`) forgets records past `RetentionDays` and, with `PostReport` and a
`TextChannelId`, posts the same report weekly. Costs no AI request.

### `/ai review`: a played game, round by round — or one Street View place

After a game a player sees where they were wrong, but not which clues would have told them.
`/ai review [link] [private]` (`ReviewRoundsCommand`) posts its review in the channel, or with `private` as
ephemeral follow-ups only the member sees (`IAiPrivateAnswerPublisher`). It reviews one of (`ReviewLinks`, pure):

- **a challenge** (`geoguessr.com/challenge/…`), or with no link the club's latest daily challenges: their
  highscores are read with the main club's account (as the country challenges are evaluated), and the
  member's own game is found by their linked GeoGuessr account (`/gg-account link`);
- **any single game** (`geoguessr.com/game/…`): `GET /v3/games/{token}` (`IGeoGuessrClient.ReadGameAsync`)
  answers for any account that has the token, so no linked account is needed, and someone else's game is
  reviewed in the third person ("This is malta's game"). A `results/…` link or a bare token is either a
  game or a challenge — GeoGuessr shows both under that path — so it is read as a game first (one call; a
  challenge's token answers 404, which the Refit adapter turns into null), then as a challenge;
- **a Street View place** (`google.com/maps/@…`, or a `maps.app.goo.gl/…` short link that
  `GoogleMapsLinkResolver` follows one checked hop at a time, only ever to Google Maps):
  `StreetViewLink` (pure) reads the place, the panorama (`!1s<pano>!2e0`; `!2e10` is a photo sphere, which
  the thumbnail endpoint does not serve) and the view (`90y` field of view, `51.57h` heading, `92.16t`
  tilt, where 90 is the horizon). The place is explained as one round nobody played.

A game still being played is refused (`State` is not `finished`): its last round is the one on the
player's screen, and the review would give it away.

Then, per round:

- **Placed** in a country and region. A round carries GeoGuessr's own `streakLocationCode`; a guess never
  does (its field is always `null`), so the guess — and the round's region — come from the Natural Earth
  boundaries (`IRegionBoundaries.LocateAsync`, point in polygon over the admin-1 outlines the region maps
  use). Street View stands on the shore and the 10m outlines are coarser than that (a round on Sri Lanka's
  Mannar Island lay 2 km off them), so a point inside no outline goes to the nearest region within 0.1°
  (about 11 km); further out is the sea.
- **The guides' clues for it are searched** (`RoundClueFinder`): the country's most reliable clues, its
  road lines, bollards and guardrails, its poles and signs, what tells it from the country guessed (a
  missed round), and its region's (`RoundReviewPrompt.Searches`), each within the round's country under
  every spelling the index files it under, every search of the review in **one** embedding request (per
  32). A round's lists are merged taking turns, up to `SightCheck:CluesPerRound` (14).
- **Its panorama is looked at** (`ClueSightCheck`, #480). Told only a round's country, the model listed
  the country's clues, most of which "weren't even in the round"; and GeoNN, the only thing that saw the
  panorama, was not running in production. So the round's views are read free from the endpoint Google
  Maps draws its Street View thumbnails from (`GoogleStreetViewImagery`: no key, a browser's User-Agent or
  it answers 403, at most 1024 × 576, the field of view a whole number or it answers 400 — until #696 a
  no-rotate round at zoom 0 asked for 126.87 and got no picture — and a panorama it does not know comes
  back as a 2.4 KB black picture):
  the one view the player had for a no-rotating game, at the round's heading, pitch and zoom (zoom 0 is
  126.87° across, GeoNN's measurement), else four quarter-turns from where the round started
  (`StreetViewAngles`). One request to a free vision model (`ClueSightPrompt`) lists the round's clues one
  numbered line each and asks which it can point at — "1: yes — picture 2, right roadside: …", "no",
  "unclear" — plus "Seen:" lines for anything else telling and the best picture. A checklist a free model
  answers reliably; describing a panorama freely, it names what the country is known for. The rounds are
  looked at side by side, their requests claimed from the allowance together before any is made (the
  allowance lives in the one database context, which takes one operation at a time), one spare per round
  up to two for retries against untried models, and what was not spent is given back.
- **GeoNN** (optional, `AI:RoundReview:StreetViewGuesser`): the maintainer's own GeoGuessr model looks at
  each round's panorama (`IStreetViewGuesser` → `GeoNnStreetViewGuesser`, `POST {BaseUrl}/api/predict` of
  GeoNN's `scripts/play.py`, which fetches the panorama from Google itself), shown as the game showed it:
  one view at the round's heading, pitch and zoom when rotating was forbidden (`nmpz`), else the whole
  panorama (`nm`). Its likeliest countries go into the round's line ("GeoNN read the panorama as Kenya
  94%, …"), and the model is told to use them only to say how plainly the round showed its country — sure
  and right: the clues were there; unsure or wrong: a hard round — never as a source. A notice under the
  review says GeoNN looked. On 2026-11-13 (RTX A5000, model `v2`) a no-move challenge read 5 of 5
  countries right at 76–99 %, a pan-and-zoom NMPZ map 2 of 5 at under 40 %. About 0.7 s a round.
  Name the model: with `Model` empty, GeoNN takes the last folder name in alphabetical order, which can be
  a weaker one. **`v2_mixed`** is the one to use: about 2.1 GB of GPU memory instead of `v2`'s 3.2 GB, with
  no measurable loss (−5 ± 7 points NMPZ, −6 ± 9 NM).
- **Close-ups** (optional, both kinds off, #696): a distant bollard, sign or pole is a few pixels in a
  quarter-turn, so the vision model can be given 30° views besides, in the same one request, marked as
  close-ups with their direction. `StreetViewAngles.CloseUps` (pure) makes them:
  - `SightCheck:RoadCloseUps`: down the road and along its two edges, from the round's start heading, which
    follows the road (ten of ten rounds of two games within 10° of the car's axis). Needs no GeoNN, and
    applies to Street View links too.
  - `StreetViewGuesser:Areas`: up to that many areas GeoNN's likeliest country rests on (`"explain": n`,
    `PanoramaGuess.Areas`); played rounds only, as GeoNN is asked about no others. The check then waits for
    GeoNN, and the rounds are asked one after another: asked together they share the GPU and all finish last
    (`v2_mixed`, RTX A5000, 2026-12-25: one 4 s, five 19.5 s, ten 40 s, past the 30 s deadline). After a
    round GeoNN did not answer, the rest are asked together without areas. An older GeoNN answers without.

  For a no-rotate round every close-up is moved to lie wholly inside the view the player had, or left out.
  An area says where GeoNN looked, not that a clue is there, so neither the vision model nor the model that
  writes the review is told of them: only what the check sees against the guides is a clue. **Whether
  close-ups find more correct clues without more false ones is open**; compare the three ways as described in
  the [probe's README](../Tools/GeoClubBot.RetrievalProbe/README.md) before switching either on.

The excerpts offered (`ReviewExcerpts`, pure) are what each round was seen to show — the country's clues
before the region's, six at most — and only then what to look for next time: for a round with the wrong
country that showed no country-wide clue, the country's best two (`UnseenCluesForMissedRounds`); for one
in the right country that showed nothing of its region, the region's best; for a round no model could look
at, the country's best, since nothing is known of it. The rounds take turns up to `MaxExcerpts` (30). Each
round's line in the question (`RoundReviewPrompt`, pure) names them by number: "Seen in its panorama: [1]
picture 2, right roadside: concrete poles with a white band; [4] (regional) …", "Not seen in it, but clues
of Spain to look for: [6]", or "Its panorama could not be looked at". The model is told to say a round
showed a clue only when it is listed as seen; for a round with the wrong country, the one or two easiest,
most reliable country-wide clues first and how they tell it from the guess, then one regional at most
(asked with the Spain/Portugal round of #480, where yellow guardrail reflectors were in plain view and the
review gave "very regional and hard to remember clues"); one line for a right-country round of
`WellPlayedPoints` (4,500) or more; the clues that narrow the region for any other. A vision model's own
notes are used only after "Not from the guides:".

The model is asked once through the answer loop, **without tools** (`AnswerRequest.AllowTools`): a search
would bring back clues the round never showed. Citations, pictures and the source list come out as for an
answer, and with `ShowRoundViews` each round's most telling view is stored in the image relay and posted
after the guides' pictures ("Round 2: Spain (Valencian Community)"), its source line opening the round in
Google Maps (the documented `map_action=pano` URL); the guides' pictures give way so the message stays at
ten. Without a relay (`PublicBaseUrl`) no view is posted: Google's endpoint would refuse Discord as it
refuses the bot without a browser's name.

A question that carries a Street View link ("what gives this away? maps.app.goo.gl/…") is checked the same
way when `StreetViewLinksInQuestions` is on (`StreetViewLinkLookAhead`): the place, the clues it was seen to
show and those to look for lead the excerpts, the first an excerpt of its own whose picture is the view.
It runs after the question's search, not beside it, for the same database context.

Cost: the review's embedding request (one per 32 searches) and the chat request, claimed up front; one
vision request per round (plus at most two retries); a question's Street View link two (its embedding and
its vision request). At the 1000-a-day tier a five-round review is about eight requests. Street View's
thumbnails and GeoNN cost no request.

### What goes into a vector

A chunk is not embedded as written. It is prefixed with the country it applies to and what it is
about, because a paragraph that only ever says "the bollards here" cannot otherwise be reached by a
question naming the country. Measured against the embedding model on real guide text:

```
bare chunk text                        0.2602
+ a non-topical title                  0.2619
+ a topic, no source structure         0.2913
+ the source's own topical heading     0.3781
+ both                                 0.3824
```

Two things follow. A topical header is the **largest single influence on retrieval** — larger than any
other tuning available here. And filler costs nearly everything the topic gains: a slide number, a
deck title repeated on every chunk, an author's byline. So the header carries the source's own heading
where it has one, a keyword-derived topic where it does not, and nothing else — non-topical segments
are stripped rather than tolerated, and a chunk with no recognisable subject gets no topic at all
rather than a meaningless one.

The topic is derived by keyword rather than by asking a model. Classifying every chunk with an LLM is
affordable against a self-hosted model and completely unaffordable against a metered one — thousands
of chunks would be thousands of requests from an allowance of a few dozen a day.

`EmbeddingTextBuilder.RecipeVersion` is folded into each source's content hash, so changing how the
header is composed re-indexes everything on its next scheduled run instead of silently leaving old
vectors in place.

**Link targets are dropped.** A quarter of PlonkIt's tips link example locations and species pages.
In those tips the URLs are a fifth of the characters, and random strings like
`maps.app.goo.gl/szUNXBWMYPjJ6jMA6` say nothing a question would. The extractor keeps only the link
text. Measured against the embedding model, that raised each linked tip's similarity to the question
it answers by 0.04–0.06, which is enough to lift "white car long antenna" from 39th to about 8th. It
also shortens the excerpts the model reads, and nothing downstream needed the URLs.

Only PlonkIt carries such links, so only PlonkIt pages re-index. Their chunk text changed, so each
page is re-embedded when its 14-day re-check comes due. `/ai ingest source-type: plonkit force: true`
does it sooner.

**Guide headings are part of the section path.** PlonkIt's divider and subsection titles were ignored
until measured. 1,892 of 5,276 tips (36%) sit under one, and a source's own topical heading is the
largest single influence on retrieval: Mongolia's tent tips were not found for "four band tent" while
their "Car metas" heading was missing. Guides nest the two heading kinds both ways round, so the kind a
step uses first is the outer level, and the "Step 1.2 -" numbering is dropped. Captioned pictures and
the prose between tips (text, centred text, notes, such as what the colours on Mongolia's car-meta maps
mean) are indexed too, and a guide's opening picture is captioned as its summary infographic. This
changed the chunk text of 137 of the 138 guides and added 147 chunks. Each guide is re-embedded when
its re-check comes due: about 240 text requests and about 570 picture requests in all, since relayed
pictures travel inline at about 0.5 MB each and only about 11 fit in one 8 MiB request.

**Google Docs are read from their page.** Until 2026-11-10 a Doc was read from its archive export,
whose pictures are the originals: "A Learnable Colombia" exports 218 MB for 171 pictures, and past
`MaxDocumentExportBytes` (32 MB) the text export was indexed instead. Measured on production, that was
**86 of the 185 indexed Docs without a single picture** — "A Unique USA" with its 1,044 among them —
and it is what members rated down ("I would have liked an image", of a clue whose document had lost
all of them). The Doc's mobile page (`/mobilebasic`) is the same document as half a megabyte to two of
HTML, read in about a second, with each picture a link that serves it at the size asked for
(`DocumentPicturePixels`, as a JPEG of about 270 kB). The archive and the text export remain, in that
order, for a page that cannot be read. `GoogleDocHtml` reads either HTML:
- **Sections nest as the headings do**, up to three deep: "A Unique USA › 7.20 Maryland (MD) › 7.20.1
  Signs › State Route Shield". Filed under the nearest heading alone, the same "State Route Shield"
  of every state said nothing of which state. A heading above the document's first is held at its
  level (authors mixing two heading styles), and a bold line above a paragraph is a heading too
  ("4. Oil Palms:"), taking the place of an open heading numbered like it ("Chapter 2" after "Chapter
  1"). The text export knows headings only by a line's shape: where two stood together, the ocotillo's
  range was filed without its name, and answered as the range of the cholla, and of the tree yucca.
- **A picture takes the words around it, and they are no paragraphs of their own.** Guides are written
  as cards: a title line, the picture, what it shows. The caption is the line above and, when that
  only introduces the picture, the paragraph below if it speaks of the same thing or points back at
  it; credits under a picture go with it; in a table row, the row's words. Captioned by its title
  alone, a picture reached the model as "Ohio gap **", and the model made up the rest.
- **A heading that can be linked to is** (`#heading=h.…`), so each cited section is a link of its own.
- A picture under a heading three levels deep with no other words is described by the path, and no
  longer counts as a heading-only picture.

Look at how a Doc would be indexed, without indexing it, with the probe's `extract <link>`. **Every
Google Doc is re-embedded once** after this release (its chunks and keys change): about 900 embedding
requests in all for roughly 15,000 to 20,000 pictures, at 25 sources a night unless
`/ai ingest source-type: gdoc force: true` is run. Downloading the pictures is paced at two requests a
second, so the largest Doc takes about nine minutes. The relay's disk grows by a few gigabytes.

**Google Doc section names.** A Doc that marks its sections with three or more heading elements is read
by those alone, and a heading element is refused only when it is a URL, a credit or has no words. A Doc
without them is read by the shape of its lines: a short line standing alone is a heading unless it is a
list item, nothing but a link, a URL, a credit ("Image credit to…", "Research by…", "@handle"), a
pointer ("click here", "…in more detail here"), more than eight words outside brackets, or an
all-lower-case remark of two or three words. Before 2026-10-30 any short line was a heading, so labels
read "Counties (33) ->" or "You can view the flags in more detail here", and the chunks under them were
filed under the wrong section. The same rule (`SectionLabel`) cleans labels when they are shown, so
chunks indexed earlier read better before they are re-indexed; losing a real heading is worse than
keeping a poor one.

Text chunk keys are positional, so a line that changes between heading and text shifts every later
chunk and changes the Doc's hash. **Each affected Google Doc is therefore re-embedded in full, once,**
at its next scheduled check after the release, within `ReingestAfterDays` (14). For about 185 Docs that
is roughly 75–100 requests a night for about a week at `MaxSourcesPerRun` 25, against production's
570-request indexing share. A label that changes without any chunk changing is not caught: the section
path is not part of the content hash, so that needs `/ai ingest force: true`.

### Conversations

A conversation is a tree of Discord reply edges, not a list. The context for a turn is the path from
that message up to the root, which is what keeps sibling branches independent.

Limits live under `AI:Conversation`. Idle time is measured from the branch's most recent message
rather than from the root, so a long discussion that is still active is never cut off mid-thread.
Trimming only ever drops the oldest turns — removing from the middle would leave a hole in the reply
chain. Images are capped separately at 2, because an image costs roughly 1800 tokens against a context
window that free models keep small.

**A follow-up carries the previous answer's excerpts.** Each answer turn stores the chunk ids it was
offered and cited, and its tool calls. A follow-up is offered the excerpts the answer it replies to
cited first (up to `AI:Retrieval:MaxCarriedExcerpts`, 6), read back from the index by id, then what was
retrieved for it; what the new search finds again is offered once. That is what a follow-up most often
points at: "show me an image of the distribution?" meant the map the previous answer had cited, and was
answered "I don't have the actual distribution image" when its own search offered one Mongolian excerpt
of eight, not that one. When the numbers the reader saw differ from the carried ones (two chunks of
one section were one number to the reader), each carried excerpt says which it was ("the user saw this
as 2"), so "can you show [2] bigger?" reaches the right picture. If a cited chunk did not come back, the
numbering cannot be trusted and nothing is said.

Stored questions are personal data. Retention is bounded and swept nightly.

### Progress while it answers

An answer with tools, a plant lookup or a retry can take a minute, and the typing indicator alone says
nothing about whether anything is happening (#481). So each step reports itself to an `AiProgressLog`
(`Application/UseCases/AI/Progress/`): embedding the question or screenshot, the query planner, the
search, Pl@ntNet, each GBIF lookup and range map, every model call (first, retry, after a tool round,
the rescue), each tool call with its query, guide or country, the region map, and posting. The log is
**ambient** (`AiProgress.Track`, an `AsyncLocal`), because most of those steps run in singletons that
no request object reaches; without a tracked log a step is a no-op, so the clue of the day, the probes
and tests report to nobody.

`AiProgressReporter` (GeoClubBot.Discord/Services) shows the log through an `IAiProgressDisplay`,
rendered by `AiProgressFormatter` as small `-#` lines (✓ done, ⏳ running, the oldest folded once there
are more than ten):

- A question asked by message gets a **reply under it** (no ping, no notification) that is edited as
  the steps change and **deleted once the answer is posted**, or before the error is. Discord has no
  ephemeral reply to a message, so this is visible to the channel while the answer is made.
- `/ai review` shows the steps in its own deferred **ephemeral** reply, which is deleted once the
  follow-up saying the review was posted is sent, or just before a `private` review is shown.

Settings under `AI:Progress`: `Enabled` (true), `ShowAfterSeconds` (0: shown at once; raise it to skip
quick answers) and `MinEditIntervalSeconds` (2: Discord limits edits per channel, and steps running at
once would otherwise edit several times a second; changes in between are shown together). A Discord
request is never cancelled half-way, since a reply cancelled after Discord stored it could not be
deleted; a display that fails three times in a row is left alone and never costs the answer.

### Feedback

Answers can be rated, and **a rated conversation is the only kind that is kept permanently.**

Two ways to rate, both landing in the same place:

- **React 👍 or 👎.** The bot prefills both on its own answer, so the affordance is visible without
  anyone having to know about it. Anyone in the guild can rate; each person's verdict is stored
  separately, and reacting the other way corrects your own rather than adding a second.
- **Right-click the answer → Apps → 👍 Good AI answer / 👎 Bad AI answer.** Same verdict, plus a
  comment box. Two menu entries rather than one because a message command may take only the message,
  and modals have no dropdowns — so a single entry would cost an extra click before the comment box.

Once an answer carries a verdict the bot adds ✅ to it. That marks *the answer*, not any one
reviewer — several people can rate the same one. It exists because a click that silently did nothing,
on an answer that has already aged out of `AI:Conversation:RetentionDays`, otherwise looks exactly
like one that worked.

**What gets stored, and when.** Ordinary turns live in `AiConversationTurns` under the retention
sweep above. The first time someone rates an answer, the branch that produced it — root down to that
answer — is *copied* into `AiAnswerFeedbacks` and `AiFeedbackTurns`, which the sweep never touches.
Unrated conversations still disappear on schedule. Removing your reaction deletes the copy again,
comment included: the conversation was only kept because of the verdict.

The copy is frozen at the moment it was rated. A branch keeps growing afterwards, and those later
turns are not part of what was judged; changing your mind later reuses the snapshot rather than
rebuilding it, since a posted message's ancestors never change.

**What the record carries.** The transcript, the model, the verdict and the comment — plus the guides
that were **offered** to the model for that answer, in rank order, and the ones it actually **cited**.
That last pair is the reason the archive is worth having: a bad answer where the right guide was never
retrieved and a bad answer where it was retrieved and ignored read identically in the transcript, and
they need completely different fixes. Each answer turn also carries the chunk ids it was offered and
cited, its cited guides, and the tool calls the model made (name, arguments, outcome), so a replay can
rebuild what a follow-up was carried and see what the model searched for. The excerpt text itself is
not stored.

**Reading it back.** `/ai feedback [days]` shows the counts, a per-model split and recent comments.
`/ai feedback-export [rating] [days]` returns the archive as a JSONL attachment — one conversation per
line, ready to hand to whatever is analysing it. Both are admin-only. Note that the export carries
Discord user ids off the server.

A long answer arrives as several Discord messages, and only the last is the stored turn; a reaction on
any earlier part resolves to the same answer, so rating the first chunk works as expected.

### The image relay

Some guide sites answer unattended clients with 403 — plonkit.net's image CDN is one. Since the AI
provider fetches image URLs **server-side**, those images are unusable no matter how relevant they
are. The relay copies them once during indexing and serves them from this bot instead.

Relayed images are sent to the embedding provider **inline**, as bytes, never by their relay URL. It
used to fetch them back through the bot's public address, and that failed intermittently in a way no
daytime test reproduced: behind Tailscale Funnel, the provider's fetches during the 05:00 UTC run came
back as Cloudflare `525`s, while the same images — one, a batch of 32, six batches back to back —
fetched fine at midday. Sending the bytes removes the question. Pictures are uploaded with answers, see below.

It is off until you give it a public base URL:

```json
"AI": {
  "ImageRelay": {
    "PublicBaseUrl": "https://your-host.your-tailnet.ts.net",
    "RelayHosts": [ "plonkit.net" ]
  }
}
```

That URL **cannot be inferred**. Behind a tunnel or reverse proxy the bot only ever sees an internal
address, so it has to be told its public one. It must be reachable from the public internet, because
the fetcher is Discord's embed renderer — not a browser on your network — for the pictures that are
linked rather than uploaded.

If you expose the bot with Tailscale Funnel, this is the `https://<machine>.<tailnet>.ts.net` address
the funnel already serves; no extra routing is needed, since the funnel forwards everything to the
bot's port.

**On a dev machine**, tunnel the API the same way the Activity is tested (see the root `README.md`):

```bash
cloudflared tunnel --url http://localhost:5194
```

Put the `https://<random>.trycloudflare.com` hostname it prints into `PublicBaseUrl` and restart the
bot. A quick tunnel mints a **new** hostname every run, and a stored URL keeps the hostname it was
indexed under, but answers never show it as-is: a picture on disk is uploaded, and one whose file is
gone is linked under the `PublicBaseUrl` configured now. No re-index is needed after a hostname change.
(Embedding is unaffected too: the relay finds its copy by content hash, whatever host the stored URL
names.)

Turning the relay on does not by itself re-index anything: the change-detection hash is computed from
the source's own content, which has not changed, so already-indexed sources are judged unchanged and
keep whatever images they were indexed with. Use `/ai ingest force: true` once after enabling it.

#### Pictures are uploaded with answers

An answer uploads every relayed picture it cites and finds on disk, as a file on its final message.
The picture's embed points at the attachment (`attachment://picture-<n>.<ext>`), so the numbered,
linked layout is unchanged. Before this, Discord fetched each picture from
`{PublicBaseUrl}/api/v1/ai/images/…`. On 2026-10-22..24 Tailscale stopped publishing the funnel host's
public DNS (a control-plane bug after a sidecar update), and every relayed picture — 92% of the indexed
ones: PlonkIt, Google Docs and Slides — silently failed to show while the bytes sat on the bot's disk.
Answers were rated 👎 "I would have liked an image" although the model had cited the picture. Pictures
from hosts that serve their own (imgur, rmrg.me) are still linked. A relayed picture is linked instead
of uploaded when:
- its file is not on disk (logged at Warning);
- it is over `MaxUploadBytesPerPicture` or past `MaxUploadBytesPerAnswer`;
- it would be the 11th (Discord's per-message limit for embeds and attachments);
- the upload fails, whether Discord refuses it or the connection does (logged at Warning). The bot then
  posts the same text with linked pictures, so the answer still arrives.

Linked relayed pictures are always moved onto the `PublicBaseUrl` configured now, never shown under the
host they were indexed under. The bot needs the **Attach Files** permission in its AI channels; without
it every upload is refused and pictures fall back to links.

`/ai status` → **Picture links** runs `GET {PublicBaseUrl}/health` with a 5 s timeout. A failure is
conclusive and shows the resolver's own message (e.g. `Name or service not known (host:443)`). A
success proves less: the request leaves from the bot's own host, whose resolver may answer for the name
privately (MagicDNS does for a tailnet name) even while the public record is gone.

### Redirects and the referer

The relay follows redirects itself rather than letting `HttpClient` do it, because the referer has to
be rewritten at each hop. Hosts of this kind send a request for `www.example.net` on to a regional
mirror such as `de.example.net`, and then check that the referer names the mirror: a referer still
pointing at the site the redirect came from reads as hotlinking and is refused. Measured on
plonkit.net, that one header is the whole difference between `200` and `403` — from any IP, browser
user agent or not.

It covers two different problems with one mechanism. Images **linked** from a host that blocks us are
downloaded and re-served. Images **embedded** in a Google Doc or slide deck have no URL at all, so
their bytes are pulled straight out of the export and stored the same way — which is why documents
only contribute pictures when the relay is on.

Stored images live in `AI:ImageRelay:Directory`, backed by the `ai-images` volume in `compose.yaml`
so they survive a redeploy. Losing them would leave every stored image URL pointing at a 404 until
the library was re-indexed, and answers would fall back to linking them, with a Warning per picture.
The region maps' Natural Earth outlines are kept the same way, in `/app/ai-data` on the `ai-data`
volume; without it they are only downloaded again (about 40 MB) after a redeploy. Both folders are
created in the image, owned by the app's user, so a new named volume mounted over them is writable.

**What the endpoint deliberately does not do.** `GET /api/v1/ai/images/{hash}` is anonymous, because
neither fetcher can carry a credential. It serves *only* bytes already written to disk during
indexing — there is no path that fetches a URL on request, which would make it an open proxy into
whatever the bot's network can reach. Images are addressed purely by the SHA-256 of their content, so
there is nothing to enumerate and no caller-supplied text ever reaches a file path. Only image types
are accepted, the declared type is sniffed from the bytes rather than trusted, size is capped, and the
route is rate-limited per client IP.

Relaying is opt-in per host rather than applied to everything: copying someone's images is a bigger
imposition than linking them, and most hosts serve their own perfectly well.

---

## Filling the index

Nothing is indexed until you ask for it.

```
/ai sync-sources     # catalogue what is available
/ai ingest count:5   # index a few now
/ai status           # today's allowance; for admins also models, indexed chunks, source counts, picture host
/ai search "bollards yellow"   # what retrieval returns, without asking a model
/ai sources          # sources that failed, were skipped or are unavailable, and why
/ai source-retry source-type:rmrg   # queue them again once fixed upstream
```

After that a nightly job drains the queue on its own.

### What can be indexed

| Source | Notes |
|---|---|
| plonkit.net country guides | Full text **and** images. Discovered from the site's own sitemap (~157 pages). Each tip is one chunk: its prose and its one picture, under the guide's divider and subsection titles. Captioned pictures and the prose between tips are indexed too; videos and navigation buttons are not. |
| rmrg.me country guides | Full text **and** images. Discovered from the site's own sitemap (13 guides). Fewer countries than plonkit and far more detail in each — ~30–180 clues per country, every one a picture paired with the prose describing it. Its images need no relay entry: they are served to anyone who asks. Both the original markup and the redesign live since October 2026 are read; the redesign's picture URLs carry a site-wide release token, so they are stored by the stable `rmrg.me/guides/{path}?v=<guide's update date>` address instead, or every site deploy would re-embed every picture. |
| imgur albums | Infographics — often the most useful artefact for a meta. Images indexed. |
| Google Docs | Text under its nested headings, plus its pictures when the relay is configured, each captioned by the words around it. Read from the document's mobile page, so no document is too large; the archive export and then the text export are read only when the page cannot be. |
| Google Slides | Text, speaker notes, and embedded images when the relay is configured. A deck Google refuses to export (413) or larger than `MaxDeckExportBytes`, and every deck when the relay is off, is indexed from its text export instead: no pictures, speaker notes or slide links. |
| Google Sheets | Rows grouped into blocks, each carrying the header. |
| Direct image links | Captioned from the catalogue entry. |

A community library published as a Google Sheet can be synced by setting
`AI:Ingestion:MetaLibrarySheetId`. It is empty by default: such a library is someone else's work, so
pointing at one is a deliberate choice. Of a typical library's ~900 links, roughly two thirds are
indexable; the rest are Discord links and videos, which are **recorded with a reason** rather than
dropped so `/ai sources` reports coverage honestly.

### How long a backfill takes

Indexing may spend `MaxDailyBudgetPercent` (60%) of the daily allowance, leaving the rest for
questions — otherwise the overnight job would spend everything before anyone was awake and the bot
would be mute all day.

A run also stops after `MaxSourcesPerRun` sources (25 by default), whatever allowance is left — and
after the top-up, that is the limit you hit first.

| Allowance | `MaxSourcesPerRun` | Sources per night | ~590 sources |
|---|---|---|---|
| 45/day (free tier) | 25 | ~13 | about six weeks |
| 950/day (after $10) | 25 | 25 | about three weeks |
| 950/day (after $10) | 300 | ~280 | about two nights |

A run that stops early leaves untouched sources at the front of the queue, so successive runs resume
rather than repeating. A run takes sources in this order: those missing from the collection searched
(never indexed, queued again, or indexed with another embedding model), then sources owed pictures,
then re-indexes that have come due, and last those whose previous attempt failed. Missing sources used
to sort among the re-indexes, behind every source owed pictures: in December 2026, 319 guides queued for
the new model waited behind 60 owed only their pictures, and with Nvidia failing every picture at 05:00,
each night's run ended on those 60 before reaching any of the 319. Failing sources go
fewest failures first, and at most `MaxFailingRetriesPerRun` of them per run, so a backlog of dead
links cannot crowd out work that will succeed. A source a sync stops listing is tombstoned rather than
deleted; after `RemovedSourceGraceDays` its chunks are removed from the index.

### Descriptions for pictures without words

Many guide pictures carry no caption and no prose around them: a Google document's picture under a
bare heading, a slide of nothing but a photograph. Such a chunk's text is its guide's title or its
section path, which a written question never matches, and when a picture like that is shown the
answer cannot say what it shows — the model knows a picture only by its text.

A free vision model describes them. Each picture whose only words are a short heading
(`PictureWords.IsOnlyAHeading`, the same rule retrieval demotes such pictures by) is flagged
`captionWanted` when it is written. `CaptionPicturesCommand` — the `PictureCaptionJob` at
`AI:CaptionSchedule` (04:30 UTC, before indexing), or `/ai describe-pictures` — reads flagged pictures
that have no description of the current `AI:Captions:Version`, sends each inline to the best free
model that reads pictures (`ChatModelRequirements.NeedsImageInput`, the same ranking a screenshot
question uses), and stores what comes back as `generatedCaption` on the point, with the version. The
prompt (`PictureCaptionPrompt`) asks for what a player recognises a place by — poles, bollards,
signs, script, vegetation, what a map highlights — in at most 60 words, and forbids guessing the
country, since a guessed one would be searched and shown as if the guide had said it. A reply that is
a refusal, a safety verdict or token soup is not stored, and the picture waits for another run; after
`MaxConsecutiveFailures` (3) such replies in a row the run stops, because the model is not describing
anything today.

Descriptions are embedded: the group's text vectors are rewritten with the description appended to
the chunk's text (`EmbeddingTextBuilder`, the same recipe a fresh ingest uses), so a question about
"a white bollard with a red band" now finds a picture that had only "Tunisia" to its name. The one
embedding request a group of 32 costs is claimed *before* any picture of the group is asked about, so
a description paid for always gets its vector. A re-ingest of the guide keeps the descriptions of
pictures whose URL has not changed (`ReadGeneratedCaptionsAsync`), because each cost a request.

What the model and the member see:

- The answering model is shown the description inside the excerpt, after the guide's own text and
  marked `(AI description of the picture, not the guide's words: …)`, so it can say what a picture
  shows without quoting the description as the guide's.
- A member sees it under a picture only when the guide itself says nothing of it, prefixed
  **AI description:** — and only while `AI:Captions:ShowToMembers` is on. Off, descriptions still make
  pictures findable and inform the model, and nothing generated is ever shown.
- A described picture is no longer "heading-only" for retrieval's demotion, the clue sampler or the
  read-guide tool (`KnowledgeHit.IsUndescribedPicture`); `IsHeadingOnlyPicture` still says what the
  guide's own words amount to.

Cost and pace: one chat request a picture plus one embedding request a batch, claimed against
`AI:Captions:MaxDailyBudgetPercent` (20%) of the shared daily counter. The job runs before indexing so
its share is claimed first; indexing then claims up to its own 60% ceiling and answers have what is
left. At `MaxPicturesPerRun` 60 a night, a few thousand flagged pictures take a couple of months, which
is the point of the pace: `/ai describe-pictures count:…` goes faster when the allowance allows, and
`/ai status` shows what the day has spent. Raising `Version` re-describes everything over the following
runs — after a prompt change, or once a better free vision model is around. `Enabled: false` stops the
job and the command without touching what is stored.

### When a source cannot be read

Every extractor classifies a failed fetch the same way (`SourceFetch`), and the run acts on each kind
differently. Before this, 12 Google sources that were deleted (410) or too large (413) failed again
every night.

| The host answers | Recorded as | What happens next |
|---|---|---|
| 404 / 410: deleted. Google answers 410 on every endpoint of a deleted file; imgur answers 200 with an empty list | Unavailable | Checked again after `UnavailableRecheckDays`. The second check in a row that still finds it deleted removes its chunks, so answers stop citing a dead link |
| 401 / 403 from Google: not shared publicly | Unavailable | Checked again after `UnavailableRecheckDays`, and back by itself once shared again. Its chunks are kept |
| 401 / 403 from a guide site (PlonkIt, rmrg, imgur) | Left untouched | The site refuses us as a whole, so the rest of that host is left for the next run |
| 413, or an export over the size cap | Slides: text export indexed. Docs: only reached when the page could not be read; then the text export. Others: Skipped | Text only, no pictures |
| 429 after the retries, or the circuit breaker is open | Left untouched | The rest of that host is left for the next run; the source keeps its place in the queue, and its slot goes to other hosts' sources |
| 5xx / 408 / timeout | Failed | Retried with backoff (2, 4, 8 … 64 hours). Docs and Slides read the text export meanwhile; if pictures are already indexed they are kept and the attempt counts as failed |
| Read, but not a guide or empty | Skipped | Not retried until `/ai source-retry` |

Every Failed, Skipped or Unavailable source is logged at Warning as `type:key (code): reason`. The run's
summary has a second line counting each kind: deleted, no longer shared, too large, left because the
site refused requests, and removed from the index.

`/ai sources [status] [source-type]` lists the sources needing a look, each with its reason, how many
times in a row it failed, and when it was last tried and will next be tried. `/ai source-retry` queues
failed, skipped or unavailable sources again, by key (also `type:key` as the listing shows it, or the
link) or by source type.

**After upgrading,** sources skipped under the old rules stay skipped until queued: documents recorded
as "not publicly readable", imgur albums recorded as "has no readable images", and guides recorded as
"not a guide page" after a site redesign. Every rmrg.me guide re-read after its October 2026 redesign
was skipped this way. Review them with `/ai sources status:skipped` and run
`/ai source-retry source-type:<type>` once per type.

### Rate limits and images that fail

The $10 top-up raises the daily allowance but **not** the per-minute one: free models stay at 20
requests a minute. Requests are paced evenly under `PerMinuteRequestBudget` (18) — a small burst, then
one token every few seconds — because a limiter that refills its whole minute at once lets a burst
straddle the refill and send twice the budget in seconds. Retries queue for a token like any other
request.

When the provider still answers 429, the request waits for its window to turn over (the stated reset,
or the next wall-clock minute) and tries once more. A chat completion's 429 from the model's upstream
shared pool is the exception: waiting for our window cannot fix it, so it is handed straight back and
the question is retried with other models. If *that* is refused too, something else is
spending the same key — often a dev instance running with the production key — and the run stops,
leaving the source it was on untouched and first in line for the next run. It is not recorded as a
failure, so it does not back off.

Images in a format the provider cannot read never reach it. It refuses anything it cannot decode as a
picture — vector images above all, and rmrg.me draws a good share of its illustrations as `.svgz` —
and a refusal fails the whole request the image travelled in, which is then narrowed one request at a
time to find the culprit. Those chunks are indexed on their text alone, and the image URL is dropped
rather than stored: Discord will not render one either. Only formats *known* to be unusable are turned
away (`.svg`, `.svgz`, `.avif`, `.bmp`, `.ico`, `.tif`, `.heic`, `.pdf`); an extensionless URL is
still tried, because plenty of hosts serve ordinary JPEGs from one.

A relayed **WebP** is sent as a JPEG (`FileSystemImageRelay.ReadAsDataUrlAsync`; the stored file and its
URL stay WebP). `nvidia/nemotron-3.5-embed-8b:free` answers a WebP with 422 "input rejected by content
safety screening" and the same picture as a JPEG with its vector (measured 2026-12-10). Every relayed
PlonkIt picture is a WebP, so before this each was refused on every run: the refusals took about 800 of
the day's requests for five days, and 58 PlonkIt guides were re-indexed every night.

The rest are embedded in groups, and a group's failure is judged by its cause:

| What happened | What ingestion does |
|---|---|
| The provider rejected the group and named the image at fault | Drops that image and re-sends the rest in one more request |
| The provider rejected the group without naming anything | Halves it until the image at fault is found; indexes the rest, and that image without its picture |
| More than three images rejected in one source | Stops narrowing — that reads as the provider refusing images in general — and indexes the rest without their pictures until the source is next due by its schedule (a refusal recurs, so coming back at once only repeated it every run) |
| The provider failed, timed out, or the allowance ran out | Keeps what succeeded and comes back for the rest next run |
| The open circuit refused to send the group (`ai.embedding_not_sent`) | The same, and tries none of the source's remaining groups: each would be refused unsent too, while still claiming a request from the day's share. Pictures are then paused for the rest of the run (below) |
| Still rate-limited after waiting | Keeps what succeeded, comes back for the rest, and ends the run |

A source's **text** that cannot be embedded writes nothing, and is judged the same way. A rejection
(400, 413, 415, 422) is the source's failure, retried with backoff. Anything else (unreachable,
overloaded, timed out, refused by the open circuit, or a 400 saying `DEGRADED function cannot be invoked`,
which is how Nvidia reports its own outage) is the provider's, and the source is left exactly
as it was, first in line next run; `MaxConsecutiveEmbeddingFailures` of those in a row end the run.
The first time in a run that the open circuit refuses a source's text, the run waits out the circuit's
break (`OpenRouterConfiguration.CircuitBreakDuration`, two minutes, plus five seconds) and sends it
again on the requests already claimed; only a second refusal counts. The circuit is usually open
because pictures just failed, and its refusals are instant: counted as failures, they ended the run of
2026-12-12 within a second.
Before this, an overloaded model (`nvidia/nemotron-3.5-embed-1b:free`, 503 for days from 2026-11-19)
and the circuit it opened marked 590 sources failed in three nights. Each still claimed its requests
from the day's share, and with failed sources retried only `MaxFailingRetriesPerRun` a run, the index
would have taken months to fill. The model selector moves on only after a 404, by choice: a switch
re-indexes everything into a new collection, so an outage is met by changing
`AI:OpenRouter:EmbeddingModelId` (production moved to the 8B model, 4096 wide, on 2026-11-21).

A source that is "coming back" is due again immediately instead of waiting out `ReingestAfterDays`.
When its content is unchanged, only the owed pictures are embedded: the index is asked which of its
image chunks have no image vector (`ReadPicturesMissingVectorsAsync`), and the vectors are written onto
those points (`WriteImageVectorsAsync`). The text is not embedded again, which for a guide of 467
chunks saves fifteen requests. A picture refused for good earlier is among them and is refused again,
at a request or two. When none of the owed pictures could be embedded for the provider's own reasons,
the source is left as it was. Recorded as indexed instead, it hid the failure: on 2026-12-11, with
Nvidia's content screening down for twelve minutes, the run walked all 59 guides owed pictures, reported
them "indexed" with none embedded, and claimed about 210 requests the open circuit never sent.

**Pictures paused.** Pictures and text are screened apart, and on 2026-12-11 and 12 Nvidia failed
every picture while text went through. So a failing picture provider no longer stops the run: once the
open circuit refuses a picture request, or `MaxConsecutiveEmbeddingFailures` sources in a row had every
picture fail, the rest of the run sends no pictures. Sources it writes are indexed as text with their
pictures owed (`ImagesDeferred`), and sources due only for owed pictures (`KnowledgeSource.IsDueOnlyForPictures`)
are passed over without being fetched, so their slots go to sources whose text can still be indexed.
The report says so (`PicturesPaused`, `PicturesPostponed`), and the run counts as cut short.

**Retries the same day.** The run is once a day, at 05:00 UTC, and a provider outage at that hour used
to cost the whole day's allowance. `KnowledgeIngestionRetryJob` runs on `AI:IngestionRetrySchedule`
(09/13/17/21 UTC) and indexes again when that day's run was cut short by the provider — stopped by it,
rate-limited, sources left for it, or pictures paused — but not when the day's allowance ran out, which
a retry would find spent too. At most `MaxRetryRunsPerDay` retries a day, each within the same
`MaxDailyBudgetPercent` of the same day's counter; a retry that goes through ends them. What the day's
run reported lives in memory (`IngestionRetryTracker`, a singleton), so a restart forgets it until the
next scheduled run. The tracker's lock keeps the two jobs from indexing at once; `/ai ingest` does not
take it.

Sources indexed before this behaviour existed may have lost their images for good: a failed batch
used to leave the source recorded as fully indexed, and unchanged content is never embedded again.
Recover them once with:

```
/ai backfill-images
```

It asks the index which image chunks have no image vector, queues their sources, and lets the normal
runs embed their pictures.

---

## Known limitations

- **Images anywhere need the relay configured.** Without `AI:ImageRelay:PublicBaseUrl`, images from
  blocked hosts keep their original links (which the provider cannot fetch) and embedded document
  images are skipped entirely, so those sources are indexed text-only. An image that still cannot be
  stored costs a picture, never the source it belongs to.
- **Indexing documents costs far more bandwidth once the relay is on.** A Google Doc's text export is
  around 2 KB; the zip export carrying its images is around 1.5 MB, and a slide deck about 7 MB. The
  heavier export is only fetched when images can actually be served, and the nightly job is paced for
  it — but a full re-index moves hundreds of megabytes rather than a few. A slide deck's export is a
  median of 19 MB, 339 MB for the largest in the library.
- **Tools are used less than they could be.** Whether the model calls a tool is its own choice. In the
  2026-10-30 replay `species_range` was never called (plants are now looked up before answering
  instead, for questions about where in the world one is found), `read_guide` once, and a question about
  "snake traps" was still answered from the possum-guard tip without a search for the user's words. Tool rounds
  also make an answer slower (a median 44 s for answers that used them) and hold one of
  `MaxConcurrentRequests` slots for longer.
- **A long tool context can be misread.** With 20–30 excerpts in the prompt, the model twice
  contradicted an excerpt it already had ("Roraima Antenna common" read as "no antenna"), where the
  same model without tools read it correctly.
- **Species counts are records, not abundance**: observation effort, herbaria, gardens and plantations
  all count, and the map shows the same records. Crops are hardly recorded at all, which is why a
  plant needs `MinRecordsInCountry` records before a country question is answered from them.
- **A picture's caption is read from the layout, not seen.** `GoogleDocHtml` decides by the lines
  around a picture which of them describe it. A picture nobody describes in words (a map under "Ex:
  Silver car" and "Credits to cron") is still found only by what stands near it and by its pixels.
- **"Also on PlonkIt" is a similarity, not a reading.** Two different clues of one state that share
  their words can be marked (North Carolina's white lines beside its white signs), and a clue PlonkIt
  tells in other words can be missed.
- **A screenshot's plant is named by a free vision model**, which can be wrong; the GBIF lookup then
  shows where that guess grows.
- **The planner still guesses countries** for questions that name none (Khasi pines → India), and
  vocabulary misses remain: Mongolia's "four band / open tent" against the guide's "4 straps / open
  zipper". Literal phrases would need a full-text index on `text`, which is not created on an existing
  collection.
- **Screenshot questions cannot be replayed later.** Discord attachment links expire within about a
  day, so the feedback archive keeps the question but not the picture.
- **A strange answer may be the model, not the bot.** Free models vary wildly. Screening catches a
  safety classifier's verdict, not a weak model's weak answer. The footer names the model and 👎
  records it — check `/ai feedback` for a model with a lopsided split before assuming the pipeline is
  at fault.
- **The model cannot see the guide pictures it attaches.** It is given only their text, so it says what
  a picture is for rather than what is in it. Sending the pictures themselves would cost roughly 1800
  tokens each, against context windows free models keep small.
- **Answer quality varies with whatever is free today.** Auto-selection ranks by stated size and
  provider health, which are proxies for quality and do not measure it. Use `PreferredModelPrefixes` to steer it, and the model named in each answer's footer
  to work out what to steer towards.
- **Guild channels only.** Direct messages are ignored: they bypass the channel allowlist and are an
  easy way to drain the allowance.
- **An answer that has aged out cannot be rated.** Feedback archives the conversation, and past
  `AI:Conversation:RetentionDays` there is nothing left to archive. The reaction is simply ignored.
- **Clearing reactions does not delete feedback.** Only removing your own 👍/👎 does. A moderator
  clearing all reactions on a message leaves the stored verdicts in place.
- **Feedback left through the right-click menu has no reaction to take back.** Removing it means
  deleting the row.

---

## Troubleshooting

| Symptom | Cause |
|---|---|
| Replies to the bot do nothing | Message Content intent not enabled in the Developer Portal |
| Bot is entirely offline after enabling AI | Same, but the intent *was* requested — gateway close code 4014 |
| "I'm out of free AI requests for today" | Daily allowance spent; resets 00:00 UTC |
| `/ai status` shows 0 indexed chunks | Nothing indexed yet — run `/ai sync-sources` then `/ai ingest` |
| Answers ignore the guides | Check `/ai search` first: it costs one request and shows what retrieval returns. For a whole feedback export, `Tools/GeoClubBot.RetrievalProbe replay` does the same for every rated answer, and `answer` asks every rated question again through the real answering code |
| Guide images show as broken in Discord | Uploaded pictures cannot break; a broken one was linked. Check the log for "is not on disk" (the relay volume lost files) or "Uploading … picture(s) … failed" (grant Attach Files, or lower `MaxUploadBytesPerAnswer`), and the **Picture links** line of `/ai status` for whether `PublicBaseUrl` answers |
| Answers cite a picture, but none is attached and `/ai status` says the picture host is unreachable | Only linked pictures depend on the public address. If it is a Tailscale Funnel name that stopped resolving, restart the Tailscale sidecar, and pin its image rather than running `:latest` |
| Catalog source is `None` | The model roster could not be read; the fallback router is in use, and its answers are screened |
| An answer reads `User Safety: safe` | A safety classifier answered and screening did not recognise the format — add the model named in the footer to `AI:OpenRouter:BlockedModelIds` |
| Log: "… is excluded until restart" | A model answered with a classifier's verdict and was caught by its answer; `/ai status` lists it. Add it to `AI:OpenRouter:BlockedModelIds` to keep it out after a restart |
| "The AI model I reached couldn't give a real answer" | Both attempts came back as something that is not an answer; the log names the models |
| "The AI model I tried took too long to answer", or the log says "… did not finish its completion" | A model began a reply and stalled, or was simply slow; it was cut off after `AI:ResponseTimeoutSeconds`, demoted for a while, and other models were asked. The member sees the message only when the models asked next failed too. If replies you would have waited for are cut off, raise the setting, and keep `AI:OverallTimeoutSeconds` well above it. The log line also says how much had arrived: nothing but blank padding means the model had not begun to deliver its reply. Release notes have a limit of their own, `ReleaseNotes:Ai:TimeoutSeconds` |
| Log: "… returned garbled text — words that change alphabet half-way" | A provider served token soup as a valid completion; the reply was discarded and other models asked. Nothing to do unless one model does it often: then add it to `AI:OpenRouter:BlockedModelIds` |
| Text or a source label shows `&##128128;` where an emoji belongs | Indexed before emoji were decoded correctly (HtmlAgilityPack's `DeEntitize` cannot decode them; `HtmlText.Decode` replaced it). The guide's text changed, so it re-embeds at its next re-check; `/ai ingest force: true` does it sooner |
| `/ai ingest` stopped early, "kept rate-limiting" | Something else is using the same API key — check for a dev instance with the production key |
| Indexing is slow even after the $10 top-up | `MaxSourcesPerRun` caps each run at 25 sources; raise it |
| Image search misses pictures that should be indexed | Run `/ai backfill-images` once; images lost before failed batches were retried are re-queued |
| A guide has no images at all, but its text is indexed | Its pictures are vectors (`.svgz`), which no part of this pipeline can use — expected, not a fault |
| A Google Doc is indexed but has no images | It was indexed before Docs were read from their page: it is re-read at its next check, or at once with `/ai ingest source-type: gdoc force: true`. If it still has none, its page could not be read and its archive was too large; the log says so |
| Log: "Stopped downloading the pictures of Google document …" | Five pictures in a row failed, or Google answered 429. What was read is indexed and the rest left for a later run; a copy already indexed with its pictures is kept |
| Log: "The page of Google document … holds no document" | The page answered with something else (an uploaded Office file, a sign-in form); the exports were read instead |
| A plant question got no map | The plant has fewer than `MinRecordsInCountry` records in the country asked about, the relay has no `PublicBaseUrl`, or the log says "The GBIF map of … took over 8 s" / "could not be drawn" |
| Log: "The question asks for something the user does not know yet …" | Informational: PlonkIt's tips were left out of that question's search |
| "The archive export of Google document … failed" or "The PowerPoint export of Google Slides deck … failed" | Google timed out or failed building the export. The text is indexed instead; a source that already has pictures keeps them, and the attempt is retried with backoff |
| `/ai sources` shows a guide Unavailable, "no longer exists (HTTP 410)" | Its owner deleted it. Nothing to do: it is rechecked every `UnavailableRecheckDays` and its chunks are removed on the second check |
| Unavailable, "not publicly readable (HTTP 403)" | Its owner stopped sharing it. It comes back by itself within `UnavailableRecheckDays` of being shared again, or at once with `/ai source-retry key:<type:key>` |
| Every guide of one site is Skipped, "carries no guide content" | The site changed its markup. Once the extractor is fixed, run `/ai source-retry source-type:<type>` |
| Run summary: "Stopped early — the embedding provider failed for N source(s) in a row" | The embedding model is down or overloaded. Check its provider at `https://openrouter.ai/api/v1/models/<model>/endpoints`; if it stays down, set `AI:OpenRouter:EmbeddingModelId` (and `EmbeddingDimensions`) to a served model and restart — that re-indexes into a new collection. Sources an older build marked failed for this ("The embedding provider …") come back with `/ai source-retry` |
| Run summary: "left for a later run because their site refused requests" | The host rate-limited, refused us with 401/403, or the circuit breaker opened. The sources keep their place for the next run |
| A slide deck is indexed but has no pictures | Google refused to export it (413), or it is larger than `MaxDeckExportBytes`. Its text is indexed |
| Log: "AI model … or refused to serve this bot, and is excluded until restart", after a 403 | A free model reserved for agentic harnesses refused the bot. Add it to `AI:OpenRouter:BlockedModelIds` |
| Log: "AI model … is not available in this bot's region (provider …) and is excluded until restart" | The model's only provider refuses the bot's region. Add it to `AI:OpenRouter:BlockedModelIds` |
| Log: "AI provider … does not serve this bot's region, but no model of the chain … is served by it alone" | A region refusal whose model could not be found (endpoints unreadable, or shared with other providers). The answer is retried with other models; nothing is excluded |
| Log: "Read the provider health of N AI model(s) …; below the uptime bar: …" | Informational. The models named are left out of chains until a later refresh finds them healthy |
| Log: "Could not read the provider health of AI model …" | The endpoints read failed; the model counts as healthy. Harmless unless it happens for every model |
| Log: "Query planner gave no answer within 20 s …" | The model heading the chain is slow. Prefer a faster model (`PreferredModelPrefixes`) or turn the planner off |
| Log: "AI tool call (round N) search_guides …: Unavailable" | The round's embedding failed, or the allowance couldn't pay for it; the model answered with what it had |
| Log: "After tool round N the AI model has to answer: …" | Informational: rounds used up, deadline passed, excerpt list full, or allowance short |
| Log: "AI model … wrote a tool call as text instead of answering" | Expected now and then from nemotron-3-ultra; the answer is asked for once more without tools. Nothing to do unless it happens on most tool answers |
| Log: "Asking for the AI answer once more after …, without tools …" | A later call failed or did not answer; the single-shot rescue ran |
| Log: "The day's AI request allowance ran out during tool round N" | A concurrent question took the last requests; the user got the budget message |
| Log: "The AI provider refused the tools for …" | The provider can't do tool calls for that chain; the question was asked again without them |
| Log: "GBIF could not be read for '…'" | GBIF was down or slow; the model was told so |
| Log: "The question asks where … is found: offering GBIF's …" | Informational: a plant was looked up before answering |
| Log: "Looking up '…' in GBIF took over 6 s" or "GBIF could not be read for '…' before answering" | GBIF was slow or down; the question was answered without it |

`/ai search` is the tool to reach for. It costs a single embedding request instead of the two a full
question costs, and shows exactly what the model would have been given — which is usually the
difference between "the model is bad" and "nothing relevant was retrieved".
