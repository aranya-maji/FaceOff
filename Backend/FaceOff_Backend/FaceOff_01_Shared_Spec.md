# Face-off — Shared Specification (v1)

This is the source of truth for both the backend (.NET) and the frontend (React). The backend and frontend specs build on it. If something is unclear, ask the developer instead of inventing behavior. Do not add features listed in Section 17 (out of scope).

---

## 1. Product summary

Face-off is a locally run tournament in which AI agents compete.

- **Players** (AI) compete head to head on one fixed topic (rap battle, debate, cooking recipe, and so on).
- **Judges** (AI, an odd-sized panel) score the players.
- A **Host** (AI) plans the tournament structure and narrates it.
- Everything runs on local LLMs through **Ollama**. There is no per-token cost.
- Target hardware: Intel i7, 16 GB RAM, RTX 3070 8 GB. Use 7–9B models at 4-bit quantization (e.g. Llama 3.1 8B or Qwen 2.5 7B). Only one model is loaded at a time, and all model calls are strictly sequential.

Each "AI" is only a separate conversation with its own system prompt. There are no separate model copies. Isolation means each agent sees only what its prompt contains.

---

## 2. Core principles (non-negotiable)

1. **Code is the source of truth.** Models only produce text or JSON. Code does all math, score aggregation, tie counting, the first-player coin flip, bracket construction, advancement, and file updates.
2. **The host narrates; it never decides outcomes.** The winner is computed by code, and the host announces it.
3. **The host never sees any LessonNotes** (players' or judges').
4. **Judges are blind.** In scoring and tie-vote prompts, judges see only neutral labels ("Entry 1", "Entry 2"). They never see player names, player personas, other judges' scores, or whether an entry was written after seeing the other.
5. **Every model JSON reply is validated by code** and retried with the specific error on failure.
6. **State lives in files.** Every step writes its result to disk as soon as it finishes, so a tournament can be paused, resumed after a crash, and reviewed later.
7. **Base files are only modified at the end of a tournament** (Players.json). All in-tournament changes happen in working copies.
8. **Persona and Taste never change** for any judge or player. Only LessonNotes evolve.

---

## 3. Roles

### 3.1 Host
- Named by the user at setup.
- Reads the user's typed format description and chooses a tournament structure (Section 5).
- Narrates: opening, match intros, match results, champion announcement.
- Receives only: topic, names, public personas of players and judges, bracket summary, code-computed results.

### 3.2 Judges
- Custom names and personas entered by the user (or picked from Judges.json). Each has a fixed **Persona** and a fixed **Taste**.
- The same panel judges every round of a tournament.
- Panel size is always **odd** (min 3, max 7).
- Each judge scores each match separately and in turn. Judges never see each other's scores.
- Each judge keeps **LessonNotes** during the tournament to stay consistent in scoring across rounds. These are discarded at the end of the tournament (kept only as a record in the tournament folder, never loaded into a later tournament).

### 3.3 Players
- Custom names and personas entered by the user (or picked from Players.json). Each has a fixed **Persona** and a fixed **Taste**, plus "strong topics".
- In each match, two players compete. The second player sees the first player's entry.
- Players keep **LessonNotes per topic**, which persist across tournaments (merged into the base file at the end).
- After every match, **all** players (competitors and watchers) see the result, the judges' reasons and both entries, and update their LessonNotes.

---

## 4. Setup inputs and validation

### 4.1 Inputs (UI form)
| Field | Rules |
|---|---|
| Topic | Selected from a dropdown fed by `Topics.json` (never typed). |
| Host name | Required, non-empty. |
| Judges | Odd count, **min 3, max 7**. Each has a name and persona (and taste). Pick from saved or create inline. |
| Players | **Min 2, max 16**. Each has a name and persona (and taste). Pick from saved or create inline. |
| Global stipulation | Optional text. Applies to every round. |
| Format | Free text (e.g. "8 players, knockout"). The host interprets it. |
| Aggregation | Dropdown: `average`, `sum`, `highest`, `median`, `trimmed_average`. |
| Scoring scale | Fixed at 10. Not user-selectable. |
| Per-round stipulations | Entered **after** the bracket is built (round count is unknown before). Each optional. Added to the global stipulation. |

There is **no tie-rule setting**: ties are always decided by the judges' vote (Section 8).

### 4.2 Validation rules (server is authoritative; UI mirrors them)
- Start stays disabled until every rule passes.
- Names: non-empty, unique across **all** judges, players and the host (case-insensitive). Max 40 characters. Allowed: letters, digits, spaces, hyphen, underscore, apostrophe. (Names are slugged for file names.)
- Persona and Taste: non-empty, max ~300 characters each.
- Judge count must be odd and 3–7. Even counts are rejected.
- Player count 2–16.
- Aggregation `median` and `trimmed_average` require ≥3 judges (always true given the minimum).
- Topic must exist in Topics.json.

### 4.3 Library behaviour
- Judges and players can be created inline or in the Library. Creating a judge writes to `Judges.json` immediately. Creating a player writes to `Players.json` immediately with empty lessons and stats. Tournament-time changes to a player (lessons, topic stats) go only to the working copy and merge at the end.
- `strongTopics` is a user-supplied list of topic names on the player (set on creation, editable in the Library). It is informational (shown in profiles) and may be included in the player's system prompt context line "Your strong topics".

---

## 5. Tournament structure and bracket

The user types the format in plain words. **The host picks one of three structures; code builds the actual matches.**

| structure | Meaning |
|---|---|
| `knockout` | Single elimination. Winner advances. |
| `round_robin` | Every pair plays once. Champion = top of standings. |
| `round_robin_final` | Round robin, then the top 2 in standings play a final. (`finalists` fixed at 2 in v1.) |

### 5.1 Host bracket call
The host returns only: `{"structure": "...", "finalists": 2, "summary": "one sentence"}`. If the typed format is unclear, the host picks the closest structure, and the `summary` explains what it understood. The user reviews the bracket and summary before starting. If the host output is invalid after retries, the API returns an error and the user rephrases the format (`rebuild-bracket` endpoint).

### 5.2 Code-built bracket (deterministic rules)
- **Knockout:** if the player count is not a power of 2, give byes in round 1 so round 2 is a full power of 2. Bye recipients are chosen randomly by code (recorded in TourneyCharts.json). A bye match has no performance, no judging and no lessons; the player advances automatically.
- **Round robin:** use the circle method to group pairings into rounds. With an odd player count, one player rests each round (a bye).
- **Standings (round robin):** rank by wins, then total of the player's aggregated scores, then a random coin flip (recorded).
- **Round robin final:** after all round-robin rounds, one final round with one match between standings #1 and #2.
- Slot references inside the chart: a player name, `WINNER:<matchId>`, `STANDING:<n>`, or `BYE`.
- Match IDs: `R<round>M<index>` (e.g. `R1M2`).
- Validation: every player appears; nobody plays themself; every `WINNER:` reference points to an earlier match; the last round has a single match for `knockout` and `round_robin_final`.

---

## 6. Match flow

For each non-bye match, in this order. Each item is a persisted **step** with an ID and a status (`pending`, `running`, `done`, `failed`).

1. `MATCH_INTRO` — host narration (short).
2. `COIN_FLIP` — code randomly picks which of the two players goes first. Recorded.
3. `ENTRY_P1` — first player writes an entry (saved to its own file).
4. `ENTRY_P2` — second player sees entry 1 and writes its own original entry (own file).
5. Code randomly assigns neutral labels (**Entry 1 / Entry 2**) to the two entries for the judges and records the mapping. Judges never see names.
6. `JUDGE_SCORE:<judgeName>` — one step per judge, sequential, in panel order.
7. `AGGREGATE` — code aggregates (Section 7) and decides the winner or detects a tie.
8. `TIE_VOTE:<judgeName>` — only if tied, one step per judge, sequential.
9. `RESULT_NARRATION` — host announces the code-computed result.
10. `JUDGE_LESSONS:<judgeName>` — each judge updates its notes (non-fatal on failure).
11. `PLAYER_LESSONS:<playerName>` — every player updates lessons (non-fatal on failure).

Whole-tournament sequence:
1. Validate setup → create tournament folder → copy `Players.json` to `Players.working.json`.
2. Host builds the bracket → code validates and builds it → user enters per-round stipulations → user starts.
3. Host opening narration.
4. Loop rounds → loop matches (steps above).
5. Champion narration.
6. Back up `Players.json`, merge the working copy into it, mark complete.

---

## 7. Scoring and aggregation

- Each judge gives each entry **one score from 0.0 to 10.0 with at most one decimal place**, plus a **reason of 50 words or fewer**.
- Use `decimal` arithmetic (never floating point) to avoid false ties.
- For each entry, take the list of judges' scores and apply the chosen aggregation:

| aggregation | Calculation per entry |
|---|---|
| `average` | Mean of all judges' scores. |
| `sum` | Sum of all judges' scores. |
| `highest` | The single highest judge score. |
| `median` | Middle value of the sorted scores (panel is odd, so unique). |
| `trimmed_average` | Drop one highest and one lowest score, average the rest. |

- Compare the two aggregated values (rounded to 2 decimal places). Higher wins. Equal means **tie** (Section 8).
- `highest` ties more often than the others. This is expected.

---

## 8. Tie vote

- Triggered by code when the aggregated values are equal.
- Each judge votes **separately and in turn**. They see only the two entries (with **freshly re-randomized** Entry 1/Entry 2 labels), the topic, and the rules. They are told the totals were tied. They do not see their earlier scores or other judges' votes.
- Each returns `{"winner": 1|2, "reason": "≤50 words"}`.
- Code maps labels back to players and counts votes. The panel is odd, so there is always a majority.
- The tie, the votes and the reasons are saved in `Scores.json`.

---

## 9. Stipulations

- Effective stipulation for a round = global stipulation + that round's stipulation (either may be empty).
- Passed to players (as rules to follow) and judges (as rules to enforce; entries that break a rule must score lower).
- Entered per round, in the UI, before the tournament starts.

---

## 10. LessonNotes

### 10.1 Structure
Stored as a **list of short lessons** (each ≤ 30 words), not a paragraph.

Player (persistent, per topic):
```json
"lessonNotes": {
  "Rap battle": {
    "general": ["Internal rhymes score well.", "Avoid repeating a punchline."],
    "judgeSpecific": { "Rex": ["Penalizes repeated punchlines."] }
  }
}
```
Judge (tournament-only): a single list `["...", "..."]`, stored in `JudgeNotes.json` in the tournament folder.

### 10.2 Which notes are used
- A player's `general` notes for the tournament topic are always included.
- `judgeSpecific` notes are included **only** for judges who are on the current panel **and** only for the same topic (topic matching is exact string match on the Topics.json name).
- Judges include their own notes in their system prompt.

### 10.3 Update rules (code applies them, models only suggest)
- After each match a model returns `reinforced` (numbers of existing lessons that proved true again) and `newLessons`.
- Code moves reinforced lessons to the **end** of the list (so repeated lessons are not duplicated and stay alive).
- Code appends new lessons. If a new lesson duplicates an existing one (case-insensitive after trimming), treat it as reinforced instead of adding it.
- Code then **removes the earliest lessons first** until under the caps.
- Default caps (configurable in appsettings):
  - Player `general`: 8 lessons or 150 words total, whichever is exceeded first.
  - Player `judgeSpecific` per judge: 3 lessons or 75 words total.
  - Judge notes: 8 lessons or 150 words total.
- New lessons per update: players 0–3, judges 0–3.
- Judge lesson updates must stay blind (see 12.4), so judge lessons describe qualities of entries, never people.

### 10.4 Merge at tournament end
- Save `Players.backup.json` (copy of the current base), then for each player who participated, replace their `lessonNotes` and append their `topicStats` from `Players.working.json` into `Players.json`. Non-participants are untouched. Write atomically (temp file then rename).
- On cancel or abort: delete the working copy and leave base files untouched.

---

## 11. Data files

### 11.1 Folder layout
```
FaceOff/
├── Config/
│   ├── Topics.json
│   ├── Judges.json
│   └── Players.json
└── Tournaments/
    └── 2026-11-03_rap-battle_001/
        ├── Setup.json
        ├── TourneyCharts.json
        ├── Players.working.json
        ├── JudgeNotes.json
        ├── Log.jsonl
        └── Rounds/
            └── Round01/
                └── Match01/
                    ├── entry_<player-slug>.txt   (one per player)
                    ├── Scores.json
                    └── Narration.txt
```
Also: `Config/Players.backup.json` (written during merge). Tournament folder name: `<yyyy-MM-dd>_<topic-slug>_<NNN>`. Finished tournaments are kept as history.

### 11.2 Topics.json
```json
{ "topics": [
  { "name": "Rap battle", "description": "16 bars, rhymed, original lines.", "maxWords": 150 }
] }
```
`description` is what the host and players receive as the topic definition. `maxWords` is the entry word limit enforced by code.

### 11.3 Judges.json
```json
{ "judges": [ { "name": "Rex", "persona": "Strict technical critic.", "taste": "Values originality, dislikes cliches." } ] }
```

### 11.4 Players.json
```json
{ "players": [ {
  "name": "Blaze",
  "persona": "Cocky freestyle veteran.",
  "taste": "Loves wordplay and fast flow.",
  "strongTopics": ["Rap battle"],
  "topicStats": {
    "Rap battle": [
      { "tournamentId": "2026-11-03_rap-battle_001", "round": 1, "matchId": "R1M1",
        "opponent": "Nova", "score": 7.8, "won": true }
    ]
  },
  "lessonNotes": { "Rap battle": { "general": [], "judgeSpecific": {} } }
} ] }
```
`topicStats` = "topics participated with scores so far": one record per played match, with the player's aggregated score in that match.

### 11.5 Setup.json (snapshot, so a tournament is reproducible)
```json
{
  "id": "2026-11-03_rap-battle_001", "createdAt": "ISO-8601",
  "topic": "Rap battle", "topicDescription": "...", "maxWords": 150,
  "hostName": "Max", "globalStipulation": "No profanity.",
  "formatText": "8 players, knockout", "aggregation": "average", "scale": 10,
  "judges": [ { "name": "Rex", "persona": "...", "taste": "..." } ],
  "players": [ { "name": "Blaze", "persona": "...", "taste": "...", "strongTopics": [] } ],
  "roundStipulations": { "1": "Include one food metaphor.", "2": "" }
}
```

### 11.6 TourneyCharts.json (bracket plus live status; used for resume)
```json
{
  "structure": "knockout", "summary": "8-player single elimination.",
  "status": "Running", "champion": null,
  "rounds": [ { "round": 1, "stipulation": "...", "matches": [
    { "id": "R1M1", "a": "Blaze", "b": "Nova", "status": "done", "winner": "Blaze",
      "firstPlayer": "Nova", "aggregates": { "Blaze": 7.8, "Nova": 7.1 }, "tieVote": false,
      "steps": [ { "stepId": "MATCH_INTRO", "status": "done" } ] }
  ] } ],
  "standings": []
}
```
Match status: `pending | running | done`. A bye match has `"b": "BYE"` and is `done` with the advancing player as winner.

### 11.7 Scores.json (per match)
```json
{
  "matchId": "R1M1", "round": 1, "firstPlayer": "Nova",
  "labelMapping": { "entry1": "Blaze", "entry2": "Nova" },
  "judges": [ { "judge": "Rex",
      "scores": { "Blaze": { "score": 8.0, "reason": "..." }, "Nova": { "score": 7.0, "reason": "..." } } } ],
  "aggregation": "average", "aggregates": { "Blaze": 7.8, "Nova": 7.1 },
  "tie": false,
  "tieVotes": [ { "judge": "Rex", "winner": "Blaze", "reason": "..." } ],
  "winner": "Blaze"
}
```

### 11.8 Other files
- `entry_<player-slug>.txt` — plain text of the entry (final accepted version only).
- `Narration.txt` — the host's match intro and result narration.
- `JudgeNotes.json` — `{ "Rex": ["lesson", "..."] }`.
- `Players.working.json` — same schema as Players.json.
- `Log.jsonl` — one JSON object per model call: timestamp, role, actor, stepId, attempt, model, prompt, response, durationMs, validation result.

---

## 12. Prompts

Placeholders use `{Name}`. Code builds every prompt; models never see anything not listed. Word counting: split on whitespace.

### 12.1 Judge — scoring
System:
```
You are {JudgeName}, a judge in a {TopicName} competition.
Persona: {JudgePersona}
Taste: {JudgeTaste}
Your notes from earlier rounds of this tournament:
{numbered LessonNotes, or "none yet"}
Judge honestly according to your persona and taste.
Use your notes only to keep your scoring consistent across rounds.
```
User:
```
Topic: {TopicDescription}
Rules for this round: {GlobalStipulation} {RoundStipulation}
Entries that break a rule must score lower.

Score each entry from 0.0 to 10.0, with at most one decimal.
Give a reason of 50 words or fewer for each.

ENTRY 1:
{text}

ENTRY 2:
{text}

Reply with JSON only:
{"entry1":{"reason":"...","score":0.0},"entry2":{"reason":"...","score":0.0}}
```
Reason comes before score in the JSON on purpose. Temperature 0.3.

### 12.2 Judge — tie vote
Same system prompt as 12.1. User:
```
Topic: {TopicDescription}
Rules for this round: {GlobalStipulation} {RoundStipulation}

The two entries ended with equal totals. Choose which entry advances.
Give a reason of 50 words or fewer.

ENTRY 1:
{text}

ENTRY 2:
{text}

Reply with JSON only:
{"winner":1,"reason":"..."}
```
Labels are freshly randomized for this call.

### 12.3 Player — write an entry
System:
```
You are {PlayerName}, a competitor in a {TopicName} competition.
Persona: {PlayerPersona}
Taste: {PlayerTaste}
Your strong topics: {StrongTopics}
Lessons you've learned on this topic:
{numbered general lessons, or "none yet"}
{one line per panel judge with notes: "About {JudgeName}: {their lessons}"}
Apply the lessons where they help, and stay true to your persona.
```
User (player 1):
```
Topic: {TopicDescription}
Rules for this round: {GlobalStipulation} {RoundStipulation}
Write your entry now. Output only the entry, with no introduction or commentary.
Keep it to {MaxWords} words or fewer.
```
User (player 2) adds, before "Write your entry now":
```
Your opponent already performed:
{Entry 1 text}
Write your own original entry. Do not repeat their ideas.
```
Plain text output (not JSON). Temperature 0.9. Streamed to the UI.

### 12.4 Judge — lesson update (blind)
System: same as 12.1. User:
```
Your current notes:
{numbered list, or "none yet"}

You just scored this match (labels are anonymous):
Entry 1 scored {x}: {your reason}
Entry 2 scored {y}: {your reason}
Result: Entry {n} won.

Update your notes to keep your scoring consistent in later rounds
(for example what earned a high or low score). Describe qualities of
entries only. Never mention names of people. Each lesson must be 30 words or fewer.

If you have no notes yet, say: "You have no notes yet, so use an empty list for reinforced."
Otherwise say: "Valid note numbers are 1 to {N}" and include only numbers in that range.

Reply with JSON only. With no existing notes, use:
{"reinforced":[],"newLessons":["<one lesson about entries>"]}
With existing notes, use only valid note numbers, for example:
{"reinforced":[1],"newLessons":["<one lesson about entries>"]}
```
Validation: `reinforced` is an array of existing note numbers. Ignore and debug-log out-of-range numbers. Keep valid new lessons and truncate or drop any over 30 words; do not reject the whole update for an optional invalid item. Retry only for unparseable JSON or when cleaning leaves no valid item. Temperature 0.3.

### 12.5 Player — lesson update (every player, after every match)
System: same as 12.3. User:
```
Your current lessons:
General: {numbered list, or "none yet"}
About {JudgeName}: {numbered list}          (one block per panel judge that has notes)

Allowed scopes: "general" plus the actual names of this tournament's panel judges: {PanelJudgeNames}.
Judge-specific lessons are optional; add them only for what that specific judge clearly liked or disliked.

A match just finished. {You competed. | You watched.}
Entry by {PlayerA}: {text}
Entry by {PlayerB}: {text}
Scores and judge reasons: {for each judge: score and reason per entry, with player names}
Winner: {name}

Update your lessons for future rounds. Each lesson is 30 words or fewer.
If there are no existing lessons, say: "You have no lessons yet, so use {} for reinforced" and show:
{"reinforced":{},"newLessons":[{"scope":"general","text":"<lesson>"}]}
Otherwise list valid note number ranges for each scope that has notes. Include only real panel judge names and only include a judge-specific block when that judge has notes. Show reinforced numbers only from their listed ranges.
```
Validation: `reinforced` is an object keyed by `general` or an actual panel judge name, with arrays of existing note numbers. Ignore and debug-log out-of-range numbers and unknown scopes. Drop new lessons with unknown scopes; keep valid items. Truncate or drop lessons over 30 words without rejecting the rest. Retry only for unparseable JSON or when cleaning leaves no valid item. Temperature 0.3.

### 12.6 Host — bracket
System:
```
You are {HostName}, the host of a {TopicName} tournament.
You plan the tournament structure. You never score or judge.
```
User:
```
Players: {names}
Requested format: "{formatText}"

Choose one structure: "knockout", "round_robin" or "round_robin_final".
If the request is unclear, pick the closest one and explain in the summary.
Reply with JSON only:
{"structure":"knockout","finalists":2,"summary":"One sentence describing the format."}
```
Temperature 0.2.

### 12.7 Host — narration (plain text; same system prompt as 12.6; temperature 0.7; streamed)
| Call | Inputs | Output limit |
|---|---|---|
| Opening | Topic description, judges' names and personas, players' names and personas, bracket summary, effective stipulations | ≤100 words |
| Match intro | Round, the two player names, effective stipulations | ≤50 words |
| Result | Winner name, loser name, aggregated values, whether a tie vote decided it | ≤80 words |
| Champion | Champion name, their path (matches won and scores) | ≤100 words |

The host never receives any LessonNotes, entries, or model-generated scores.

---

## 13. Validation and retries

Applies to every model call. Maximum **2 retries**, each telling the model the specific error. JSON parsing accepts pretty-printed JSON and extra whitespace. Accept only the object or array shapes specified for that call; do not infer alternate shapes.

| Call | Checks |
|---|---|
| Any JSON call | Strip code fences; parse JSON; required fields present. |
| Judge scoring | Both scores numeric, 0.0–10.0, ≤1 decimal; both reasons non-empty and ≤50 words (if only a reason is over-long after retries, truncate to 50 words as a last resort). Invalid score after retries = step failed. |
| Tie vote | `winner` is 1 or 2; reason non-empty and ≤50 words (same truncation fallback). |
| Player entry | Non-empty; ≤ MaxWords (retry if over); strip leading chatter like "Sure! Here's my entry:". |
| Judge/player lessons | As in 12.4 and 12.5. Clean optional items independently: ignore out-of-range reinforced numbers, drop unknown player lesson scopes, and truncate or drop over-30-word lessons. Retry only if JSON is not parseable or cleaning leaves no valid item (a valid new lesson or, when notes exist, a valid reinforced number). Retry feedback states exactly what was wrong. After retries, log a warning with the reason, skip the update, and continue (non-fatal). |
| Host bracket | Valid structure value; code builds and validates the bracket (Section 5.2). After retries, return an error so the user rephrases the format. |
| Result narration | Must contain the winner's name. After retries, fall back to a template: "{Winner} wins {x} to {y}." The announced result must never be wrong. |
| Other narration | Non-empty. Word limits are soft (prompt only). |

Failure of scoring, tie vote, entries, bracket or narration (after fallbacks) pauses the match in the `PausedError` state with a message. The user can retry or cancel.

Apply each cleaned lesson update through `LessonNotesManager` and atomically write `Players.working.json` or `JudgeNotes.json` immediately after that update. Record accepted and dropped item counts and the stored note count in `Log.jsonl`.

---

## 14. Models and settings

- One model for all roles initially, with a **per-role model setting** in config so roles can be split later (e.g. different model for judges).
- Temperature: players 0.9, narration 0.7, judges and lesson updates 0.3, bracket 0.2.
- `num_ctx` 4096 (raise to 8192 if lesson prompts overflow).
- JSON calls: Ollama `format: "json"`, non-streamed. Player entries and narration: streamed.
- `keep_alive` long enough that the model stays loaded between calls.
- All calls strictly sequential. 120-second timeout per call.
- Group nothing across roles to save swaps unless models are split.

---

## 15. Status, pause, resume, cancel

Tournament statuses: `Drafting` → `BracketReady` → `Ready` → `Running` ⇄ `Paused` → `Completed`; also `PausedError` and `Cancelled`.

- **Pause:** takes effect after the current model call finishes.
- **Resume:** skips steps already `done` and continues. Steps must be idempotent: a step is marked `done` only after its output file is written.
- **Cancel:** deletes the working copy; base files untouched; status `Cancelled`.
- **On app start:** any tournament left in `Running` becomes `Paused` (interrupted) so it can be resumed.
- **Concurrency:** only one tournament may be `Running` at a time (`409` otherwise).
- **Startup check:** confirm Ollama is reachable and each configured model is available before a tournament starts; otherwise show a clear message.

---

## 16. API contract

ASP.NET Core Web API + SignalR. JSON uses camelCase. Errors use ProblemDetails with an `errors` list of `{field, message}`. OpenAPI/Swagger is enabled and the frontend generates TypeScript types from it.

### 16.1 REST
| Method and path | Purpose |
|---|---|
| `GET /api/health` | `{ollamaRunning, availableModels[], configuredModels{role:model}, missing[]}` |
| `GET /api/topics` | Topics list. |
| `GET /api/judges`, `POST /api/judges` | List, create. |
| `GET /api/players`, `POST /api/players` | List, create. |
| `GET /api/players/{name}` | Profile: persona, taste, strongTopics, topicStats, lessonNotes. |
| `POST /api/tournaments` | Validate setup, create draft, have the host build the bracket. Returns the tournament with bracket and summary, or `422` with validation errors or a bracket failure. |
| `POST /api/tournaments/{id}/rebuild-bracket` | Body `{formatText}`. Rebuild the bracket with a new format text. |
| `PUT /api/tournaments/{id}/stipulations` | Body `{ "1": "...", "2": "..." }`. Status becomes `Ready`. |
| `POST /api/tournaments/{id}/start`, `/pause`, `/resume`, `/cancel` | Control. |
| `GET /api/tournaments` | History list (id, topic, status, createdAt, champion). |
| `GET /api/tournaments/{id}` | Full state: setup, chart, status. |
| `GET /api/tournaments/{id}/matches/{matchId}` | Entries, scores, reasons, tie votes, narration. |

### 16.2 SignalR hub `/hubs/tournament`
Client methods: `JoinTournament(id)`, `LeaveTournament(id)`. Server events (all include `tournamentId`):

| Event | Payload |
|---|---|
| `StatusChanged` | `status`, `message?` |
| `StepStarted` | `round`, `matchId`, `stepId`, `actor`, `actorRole` (host/judge/player/system), `label` |
| `TextDelta` | `matchId`, `stepId`, `actor`, `text` (chunk). Only for player entries and host narration. |
| `StepRetrying` | `matchId`, `stepId`, `actor`, `attempt`, `reason` (UI clears the streamed text and shows a retry notice) |
| `StepCompleted` | `matchId`, `stepId`, `actor`, `result` (judge scores include reasons, mapped to player names) |
| `MatchCompleted` | `matchId`, `winner`, `aggregates`, `tieVoteUsed` |
| `BracketUpdated` | full chart |
| `TournamentCompleted` | `champion` |
| `ErrorRaised` | `matchId?`, `stepId?`, `message`, `recoverable` |

Judge output is not streamed (it is JSON). The UI shows "Judge X is scoring…" and reveals the result on `StepCompleted`.

**UI rule:** the UI is a function of state plus events. On load or reconnect, fetch `GET /api/tournaments/{id}` first, then listen for events, so a browser refresh never loses anything.

---

## 17. Out of scope for v1 (do not build)

Text-to-speech or voice, user accounts or login, multiple simultaneous tournaments, cloud or paid model options, editing a tournament mid-run, replaying a tournament as new, custom scoring scales or per-criterion rubrics, importing or exporting tournaments, mobile layouts beyond basic responsiveness.

---

## 18. Decisions made by the spec author (flag if wrong)

These fill gaps the developer did not explicitly decide. Keep them unless told otherwise.
1. The host chooses a structure (three types) and code builds the bracket, instead of the host returning a full match list.
2. Round-robin standings tiebreakers: wins, then total aggregated score, then coin flip.
3. Judge lesson updates are blind (anonymous labels, no names) to protect neutrality.
4. Per-judge lesson caps for players (3 lessons or 75 words) and the exact numbers in 10.3 are defaults and configurable.
5. A bye match has no performance, judging or lessons.
6. Creating a player or judge in the library writes to the base file immediately.
7. Result narration falls back to a fixed template if the model keeps failing the winner-name check.
8. The `StepRetrying` event was added so streamed text can be cleared on retry.
