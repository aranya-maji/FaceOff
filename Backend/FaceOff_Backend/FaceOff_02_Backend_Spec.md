# Face-off — Backend Specification (.NET)

Read `FaceOff_01_Shared_Spec.md` first. It defines the rules, data files, prompts, validation, status model and API contract. This file defines how to build the backend. Do not invent behavior that the shared spec does not describe. Do not build anything listed in its Section 17 (out of scope). If something is unclear, ask.

---

## 1. Technology

- **ASP.NET Core Web API**, latest .NET LTS available in your Visual Studio.
- **SignalR** for live events (hub at `/hubs/tournament`).
- **OpenAPI/Swagger** enabled, so the frontend can generate TypeScript types.
- **No database.** All state is JSON and text files on disk (see shared spec Section 11).
- **Ollama** HTTP API at `http://localhost:11434` (`/api/chat`, `/api/tags`).
- **xUnit** for tests. Nullable reference types on. Use `decimal` for all scores.
- CORS enabled for the React dev server (default `http://localhost:5173`).
- JSON: camelCase, enums as strings, ISO-8601 dates.

---

## 2. Configuration (`appsettings.json`)

```json
{
  "Ollama": {
    "BaseUrl": "http://localhost:11434",
    "TimeoutSeconds": 120,
    "MaxRetries": 2,
    "NumCtx": 4096,
    "KeepAlive": "30m",
    "Models": { "Host": "llama3.1:8b", "Judge": "llama3.1:8b", "Player": "llama3.1:8b", "Bracket": "llama3.1:8b" },
    "Temperatures": { "Player": 0.9, "Narration": 0.7, "Judge": 0.3, "Lessons": 0.3, "Bracket": 0.2 }
  },
  "Storage": { "RootPath": "FaceOff" },
  "Limits": {
    "MinJudges": 3, "MaxJudges": 7, "MinPlayers": 2, "MaxPlayers": 16,
    "MaxNameLength": 40, "MaxPersonaLength": 300, "MaxTasteLength": 300
  },
  "Notes": {
    "PlayerGeneralMaxLessons": 8, "PlayerGeneralMaxWords": 150,
    "PlayerJudgeSpecificMaxLessons": 3, "PlayerJudgeSpecificMaxWords": 75,
    "JudgeMaxLessons": 8, "JudgeMaxWords": 150,
    "LessonMaxWords": 30, "PlayerMaxNewLessons": 3, "JudgeMaxNewLessons": 2
  },
  "Cors": { "Origins": ["http://localhost:5173"] }
}
```
Bind these with typed options classes. One model for all roles at first; roles can be split later by changing config only.

---

## 3. Suggested project structure

```
FaceOff.Api/
├── Program.cs
├── Controllers/        Health, Topics, Judges, Players, Tournaments
├── Hubs/               TournamentHub
├── Domain/             Models and enums (Setup, Chart, Match, Step, Scores, Lessons, Players, Judges)
├── Services/
│   ├── Ollama/         IOllamaClient, OllamaClient (chat, streaming, JSON mode, health, tags)
│   ├── Prompts/        PromptBuilder (all prompts from shared spec Section 12)
│   ├── Validation/     SetupValidator, JsonReplyValidator, WordCounter, ReplyCleaner
│   ├── Scoring/        Aggregator, TieVoteCounter
│   ├── Bracket/        BracketBuilder, StandingsCalculator
│   ├── Notes/          LessonNotesManager
│   ├── Storage/        FileStore (atomic writes, per-tournament lock), PlayerMerger
│   └── Orchestration/  TournamentOrchestrator, TournamentRunner (BackgroundService), StepExecutor
├── Logging/            CallLogger (Log.jsonl)
└── Options/            Typed config classes
FaceOff.Tests/          xUnit tests
```

---

## 4. Component responsibilities

### 4.1 IOllamaClient / OllamaClient
- `ChatJsonAsync(model, system, user, temperature)`: non-streamed, `format: "json"`, returns the raw string.
- `ChatStreamAsync(model, system, user, temperature)`: streamed (`IAsyncEnumerable<string>` of text chunks) for player entries and narration.
- `GetHealthAsync()`: reachable? which models are available (`/api/tags`)? which configured models are missing?
- Passes `options.temperature`, `options.num_ctx`, and `keep_alive`.
- Honors a cancellation token and the 120-second timeout.
- Wrap it in an interface so tests can use a fake.

### 4.2 PromptBuilder
Builds every prompt exactly as defined in shared spec Section 12 (judge scoring, tie vote, judge lessons, player entry, player lessons, host bracket, four narrations). Pure functions, fully unit-tested. Never include anything the spec says a role must not see (see shared spec Section 2, principles 3 and 4).

### 4.3 Validation
- `SetupValidator`: all rules in shared spec 4.2; returns a list of `{field, message}`.
- `ReplyCleaner`: strips code fences from JSON replies and leading chatter from entries.
- `JsonReplyValidator`: per-call checks in shared spec Section 13.
- `WordCounter`: split on whitespace; used for 50-word reasons, 30-word lessons and entry limits.

### 4.4 Aggregator and TieVoteCounter
- `Aggregator.Aggregate(aggregationType, decimal[] scores)` for `average`, `sum`, `highest`, `median`, `trimmed_average` (shared spec Section 7). Round to 2 decimal places before comparing.
- Winner = higher aggregated value; equal = tie.
- `TieVoteCounter` maps vote labels back to players and returns the majority winner.

### 4.5 BracketBuilder and StandingsCalculator
Implements shared spec Section 5.2:
- `knockout` with random byes recorded in the chart when the player count is not a power of 2.
- `round_robin` using the circle method; odd count gives a resting player each round.
- `round_robin_final` adds a final between standings #1 and #2 (slots `STANDING:1` and `STANDING:2`).
- Slots: player name, `WINNER:<matchId>`, `STANDING:<n>`, `BYE`. Match IDs `R<round>M<index>`.
- Validates every player appears, no self-play, valid references, single-match last round for knockout and round_robin_final.
- Resolves `WINNER:`/`STANDING:` slots as matches finish and raises `BracketUpdated`.
- Standings: wins, then total aggregated score, then random coin flip (recorded).

### 4.6 LessonNotesManager
Applies model suggestions per shared spec Section 10.3: move reinforced lessons to the end, append new lessons, treat duplicates (case-insensitive, trimmed) as reinforced, then remove from the front until caps are met. Separate rules for player `general`, player `judgeSpecific` per judge, and judge notes. Also builds the list of notes to include in prompts (judge-specific only for judges on the panel and same topic).

### 4.7 FileStore and PlayerMerger
- Atomic writes: write to a temp file, then rename.
- One lock per tournament folder. Never write two files for the same tournament concurrently.
- Reads and writes all files in shared spec Section 11 (Config files, Setup, TourneyCharts, Players.working, JudgeNotes, entries, Scores, Narration, Log.jsonl).
- Tournament folder name: `<yyyy-MM-dd>_<topic-slug>_<NNN>` (NNN increments per day and topic). Player entry file names use a slug of the player name.
- `PlayerMerger`: save `Config/Players.backup.json`, then for each participating player replace `lessonNotes` and append `topicStats` from the working copy into `Players.json` (non-participants untouched), using an atomic write. Cancel deletes the working copy only.

### 4.8 CallLogger
Writes one JSON line per model call to `Log.jsonl`: timestamp, role, actor, stepId, attempt, model, prompt, response, durationMs, validation result.

---

## 5. Orchestration

### 5.1 TournamentRunner (BackgroundService)
- Runs one tournament at a time (starting another returns 409).
- Receives start, pause, resume and cancel commands through a channel or a service.
- Not tied to the HTTP request or browser connection. It keeps running if the browser closes.
- **Pause** is checked between steps (it takes effect after the current model call finishes).
- On app start, any tournament stored as `Running` becomes `Paused` (interrupted) so it can be resumed.

### 5.2 Main algorithm (pseudocode)

```
Create(setup):
  validate setup (SetupValidator)
  create folder, write Setup.json
  copy Players.json -> Players.working.json
  status = Drafting
  host bracket call (retry up to 2 with error feedback) -> structure, summary
  BracketBuilder builds chart + validates
  write TourneyCharts.json; status = BracketReady
  (on failure after retries: return 422, user may call rebuild-bracket)

SetStipulations: save per-round text into chart/setup; status = Ready

Run:
  status = Running
  if opening narration not done: host opening (streamed)
  for each round in chart:
    for each match in round (skip done):
      if bye: mark done with advancing player; continue
      ExecuteMatch(match)
  champion narration (streamed)
  PlayerMerger.Merge(); status = Completed; raise TournamentCompleted

ExecuteMatch(match):
  step MATCH_INTRO: host narration (streamed), append to Narration.txt
  step COIN_FLIP: random first player, record
  step ENTRY_P1: player entry (streamed), validate, save entry file
  step ENTRY_P2: sees entry 1 (shared spec 12.3), validate, save entry file
  randomize Entry 1/Entry 2 labels, record mapping in Scores.json
  for each judge in panel order:
    step JUDGE_SCORE:<judge>: JSON call, validate, retry, save into Scores.json
  step AGGREGATE: Aggregator; decide winner or tie
  if tie:
    re-randomize labels
    for each judge: step TIE_VOTE:<judge>: JSON call, validate, save
    TieVoteCounter -> winner
  update chart: winner, aggregates, tieVote; resolve later slots; raise MatchCompleted/BracketUpdated
  step RESULT_NARRATION: host narration with code-computed result; winner-name check; template fallback
  for each judge: step JUDGE_LESSONS:<judge> (non-fatal) -> LessonNotesManager -> JudgeNotes.json
  for each player: step PLAYER_LESSONS:<player> (non-fatal) -> LessonNotesManager -> Players.working.json
  append topicStats record for both competitors in the working copy
```

### 5.3 Steps, state and resume
- Every step has an ID and a status (`pending|running|done|failed`) stored in `TourneyCharts.json` under the match.
- A step is marked `done` only after its output file is written, so steps are idempotent. Resume skips `done` steps.
- Save after every step.

### 5.4 Streaming
- Player entries and host narrations stream through `ChatStreamAsync`. Each chunk is sent as `TextDelta` through SignalR.
- Validate only after the full text is received. If validation fails, send `StepRetrying` (so the UI clears the streamed text) and retry.
- Judge calls are not streamed. Send `StepStarted` before and `StepCompleted` (with scores and reasons mapped to player names) after.

### 5.5 Error handling
- Retry model calls up to `MaxRetries` (2), feeding the specific validation error back to the model.
- Scoring, tie vote, entry, bracket and narration failures (after fallbacks) set the match to `PausedError` and raise `ErrorRaised` with `recoverable: true`. The user can resume (retry that step) or cancel.
- Lesson update failures are non-fatal: log them, skip that update, continue.
- Over-long judge reason or tie-vote reason after retries: truncate to 50 words. Invalid score after retries: step failed.
- Startup/`start` check: if Ollama is unreachable or a configured model is missing, refuse to start with a clear message.

---

## 6. Controllers and endpoints

Implement exactly the REST endpoints and SignalR events in shared spec Section 16 (including the added `StepRetrying` event and `rebuild-bracket`). Notes:
- `POST /api/tournaments` validates, creates the draft and returns the bracket (or `422` ProblemDetails with an `errors` list).
- `POST /api/tournaments/{id}/start` returns `409` if another tournament is `Running`.
- `GET /api/tournaments/{id}` returns setup, chart and status (the frontend uses it on load and on reconnect).
- `GET /api/tournaments/{id}/matches/{matchId}` returns entries, per-judge scores and reasons (with player names), tie votes and narration.
- `POST /api/judges` and `POST /api/players` write to the base files immediately (empty lessons and stats for new players).
- `GET /api/players/{name}` returns the full profile including topicStats and lessonNotes.
- `GET /api/health` as in shared spec 16.1.
- The hub: `JoinTournament(id)` / `LeaveTournament(id)` using SignalR groups; broadcast to the tournament's group.

---

## 7. Tests (xUnit)

At minimum:
- `Aggregator`: every aggregation type, including trimmed average and median with 3, 5 and 7 judges, decimal precision, ties.
- `TieVoteCounter`: label mapping after re-randomization; odd panel always has a majority.
- `BracketBuilder`: knockout with 2, 3, 5, 7, 8, 13, 16 players (byes), round robin with even and odd counts, round_robin_final, slot resolution, validation failures.
- `StandingsCalculator`: wins, then total score, then coin flip.
- `LessonNotesManager`: reinforce moves to end, duplicates, front-trimming under caps, judge-specific only for panel judges and same topic.
- `WordCounter`, `ReplyCleaner`, `JsonReplyValidator`, `SetupValidator` (even judge count, duplicate names, ranges, topic not in list).
- `PromptBuilder`: judge prompts contain no player names or personas; host prompts contain no lessons; player 2 prompt contains entry 1; judge lesson prompt is anonymous.
- `PlayerMerger`: backup created, participants updated, non-participants untouched, cancel leaves base untouched.
- Orchestrator with a **fake Ollama client**: full happy-path tournament, tie path, retry path, pause/resume, crash-and-resume mid-match.

---

## 8. Build order (do one phase at a time; each ends with a runnable check)

1. **Skeleton:** solution, config classes, CORS, Swagger, health endpoint with a real Ollama check. *Done when:* `/api/health` shows Ollama status and models.
2. **Domain and storage:** models, `FileStore` with atomic writes, loading Topics/Judges/Players JSON, library endpoints. *Done when:* topics, judges and players can be listed and created.
3. **Pure logic with tests:** `WordCounter`, `ReplyCleaner`, validators, `Aggregator`, `TieVoteCounter`, `BracketBuilder`, `StandingsCalculator`, `LessonNotesManager`. *Done when:* all unit tests pass.
4. **Ollama client and prompts:** `OllamaClient` (JSON and streaming), `PromptBuilder`, `CallLogger`. *Done when:* a console test or endpoint can run a judge scoring call and a streamed player entry against the real model.
5. **Tournament creation:** `POST /api/tournaments`, host bracket call, bracket build, `rebuild-bracket`, stipulations endpoint. *Done when:* a draft tournament produces a valid `TourneyCharts.json`.
6. **Orchestrator:** `ExecuteMatch`, runner, steps and resume, retries, tie votes, lesson updates, merge. Test with the fake client first, then with real Ollama. *Done when:* a 4-player knockout completes end to end and `Players.json` is updated.
7. **SignalR streaming:** hub, all events in shared spec 16.2, `TextDelta` streaming, `StepRetrying`. *Done when:* a test client sees live events for a full match.
8. **Control and robustness:** pause, resume, cancel, restart recovery, 409 on concurrent start, error states. *Done when:* a tournament can be paused, the app restarted, and the run resumed correctly.
9. **History endpoints and polish:** tournament list, match details, player profiles, logging review.

---

## 9. Rules for the coding assistant

- Follow the shared spec exactly. Keep all game logic in code; models only produce text or JSON.
- Never let a model decide math, advancement, bracket structure, first player or ties.
- Keep prompts in one place (`PromptBuilder`) so they can be tuned without touching logic.
- Never write base files (`Players.json`) during a tournament except through `PlayerMerger` at the end.
- Everything configurable (models, temperatures, caps, limits) lives in `appsettings.json`.
- Ask before adding anything not in the spec.
