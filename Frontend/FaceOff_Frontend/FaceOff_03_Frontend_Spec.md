# Face-off — Frontend Specification (React)

Read `FaceOff_01_Shared_Spec.md` first. It defines the rules, data shapes, validation and the API contract (REST endpoints and SignalR events). This file defines how to build the React app. The backend is the source of truth for all logic; the frontend only collects input and displays state. Do not implement anything in shared spec Section 17 (out of scope). If something is unclear, ask.

---

## 1. Technology

- **React + TypeScript + Vite**
- **React Router** for pages
- **TanStack Query** for REST data
- **@microsoft/signalr** for live events
- **Tailwind CSS** for styling
- **TypeScript types generated from the backend OpenAPI file** (for example with `openapi-typescript`), so frontend and backend never drift. Add an npm script such as `npm run gen:api`.
- **Vite dev proxy** (or env var `VITE_API_URL`) pointing to the backend; the backend allows CORS for `http://localhost:5173`.
- Animation: Tailwind transitions plus CSS keyframes (a small library such as Framer Motion is fine if useful).

---

## 2. Principles

1. **UI = state + events.** On opening a tournament page or on SignalR reconnect, first `GET /api/tournaments/{id}`, then apply live events on top. A browser refresh mid-tournament must never lose anything.
2. **No game logic in the frontend.** Never compute scores, winners, brackets, ties or lessons. Only display what the backend sends.
3. **Server validation is authoritative.** The setup form mirrors the rules for convenience (shared spec 4.2) and shows server errors next to the matching field (`errors` list in ProblemDetails).
4. **Judge output is revealed, not streamed.** Judges produce JSON, so show "Judge X is scoring…" and reveal the score and reason when `StepCompleted` arrives.
5. **Only player entries and host narration stream** (`TextDelta`). On `StepRetrying`, clear the streamed text for that step and show a small "retrying" notice.

---

## 3. Routes and screens

| Route | Screen |
|---|---|
| `/` | Home: start a tournament, resume the active one, recent tournaments |
| `/setup` | Setup (multi-step form) |
| `/tournaments/:id/bracket` | Bracket review and per-round stipulations |
| `/tournaments/:id/live` | Live tournament (main screen) |
| `/tournaments/:id/matches/:matchId` | Match detail (read only) |
| `/history` | Past tournaments |
| `/players/:name` | Player profile |
| `/library` | Topics, judges, players management |

A header on every page shows the app name, navigation, and a **status badge for Ollama** from `GET /api/health` (green when running and models present; red with a message otherwise; poll every ~30 seconds).

### 3.1 Setup (step-by-step form)
Steps: **Basics** (topic dropdown, host name) → **Judges** → **Players** → **Format and scoring** → **Review**.
- Topic: dropdown from `GET /api/topics` (never typed). Show the topic description as help text.
- Host name: text input.
- Judges: pick from saved judges or create inline (name, persona, taste). Counter shows how many are chosen. Show the rule "odd number, 3 to 7" and block even counts with a clear message.
- Players: pick from saved players or create inline (name, persona, taste, strong topics). Show "2 to 16".
- Global stipulation: optional textarea.
- Format: free text input with example placeholders ("8 players, knockout", "everyone plays everyone, then top 2 in a final").
- Aggregation: dropdown with `average`, `sum`, `highest`, `median`, `trimmed_average` and a one-line explanation for each. Scale is shown as "out of 10" and is not editable.
- No tie-rule setting. Add a small note: "Ties are decided by a judges' vote."
- Review: summary of everything. **Start/Create button disabled until all rules pass.** On submit call `POST /api/tournaments` (this also makes the host build the bracket, which can take several seconds, so show a progress state like "The host is planning the tournament…"). On `422` show errors by field, or a bracket failure message with a text box to rephrase the format and call `rebuild-bracket`.

### 3.2 Bracket review
- Show the bracket chart (rounds in columns, matches as cards, byes marked) and the host's one-line summary.
- One optional stipulation input per round, plus a display of the global stipulation. Save with `PUT /api/tournaments/{id}/stipulations`.
- Button to rephrase the format and rebuild (`rebuild-bracket`).
- **Start tournament** button calls `POST /api/tournaments/{id}/start` and navigates to the live screen.

### 3.3 Live tournament (main screen)
Layout from top to bottom:
1. **Bracket strip:** compact bracket with match statuses (pending, running, done) and winners advancing; the current match highlighted. Updates on `BracketUpdated` and `MatchCompleted`.
2. **Host banner:** commentator style, shows the host's narration typing out live (`TextDelta` for host steps).
3. **Two player panels, side by side:** each shows the player name, persona, and the entry **streaming in live** as it is written. Show who goes first (from the coin flip step). Player 2's panel starts after player 1 finishes.
4. **Judge row of score cards:** one card per judge, face-down until that judge finishes. When `StepCompleted` arrives for a judge, the card **flips** to reveal the score for each player and the reason (≤50 words). While a judge is working, show a "scoring…" state.
5. **Result strip:** after aggregation, show aggregated scores for both players (with the aggregation name). If a tie vote happened, show the votes and reasons, then the winner. Winner reveal animation (confetti or glow, restrained).
6. **Status line:** "Round 2 · Match 1 · Judge Rex is scoring…" built from `StepStarted`.
7. **Controls:** Pause, Resume, Cancel (with a confirm dialog for cancel). Buttons enable and disable by status.
8. **Error panel:** on `ErrorRaised` (status `PausedError`) show the message with Retry (resume) and Cancel.
9. **Champion screen** on `TournamentCompleted`: champion announcement (host narration), final bracket, link to history.

Behavior details:
- Steps that are not streamed (judges, lessons) show only a small status. Lesson steps can show a subtle "players are learning…" indicator; they are non-fatal and not required to display content.
- After the match completes, a "Next match" transition is automatic; the UI follows `StepStarted` events.
- If the user opens the live screen mid-tournament, rebuild the current view from `GET` state, including any already finished entries and scores.

### 3.4 Match detail (read only)
From `GET /api/tournaments/{id}/matches/{matchId}`: both full entries, who went first, each judge's scores and reasons per player, aggregated scores, the tie vote if any, and the host narration.

### 3.5 History
List from `GET /api/tournaments`: topic, date, status, champion. Click opens the bracket and its matches.

### 3.6 Player profile (`GET /api/players/{name}`)
Persona, taste, strong topics, score history per topic (from `topicStats`, e.g. a small table or chart), and current LessonNotes per topic: `general` list plus judge-specific lists grouped by judge name. Read only.

### 3.7 Library
Tabs for Topics (read only, supplied by the backend), Judges and Players. Create new judges and players (same fields and validation as setup). Players include strong topics.

---

## 4. Live events handling

- A `useTournamentLive(id)` hook: connects to `/hubs/tournament`, calls `JoinTournament(id)`, enables automatic reconnect, and on reconnect re-fetches `GET /api/tournaments/{id}` and re-joins the group.
- Keep a reducer (or store) holding: tournament state, current match, per-step streamed text keyed by `stepId` and actor, judge results, status.
- Event mapping (payloads in shared spec 16.2):
  - `StatusChanged` → update status and controls
  - `StepStarted` → set current step label and mark who is acting
  - `TextDelta` → append text to that step's buffer (player entries and host narration)
  - `StepRetrying` → clear that step's buffer, show a "retrying (attempt n)" notice
  - `StepCompleted` → store the final result (reveal judge cards; set final entry text)
  - `MatchCompleted` → show result strip and winner
  - `BracketUpdated` → replace chart
  - `TournamentCompleted` → champion screen
  - `ErrorRaised` → error panel (recoverable ones offer Retry)
- Batch rapid `TextDelta` updates (for example with `requestAnimationFrame`) so typing is smooth.

---

## 5. Visual style: arena / game show

The developer left look and feel to creative judgment. A benchmark is needed first; polish comes after everything works.
- **Dark theme** with a deep navy or near-black background and neon accent colors: one accent per player (for example electric blue vs hot magenta), gold for winners and the champion.
- **Host** appears as a commentator banner with a distinct accent and a small mic icon.
- **Judge cards** look like score cards; they flip (CSS 3D transform) to reveal the number, with a large score digit and the reason text below.
- **Typography:** bold display font for headings and scores (a condensed or sporty face), a clean sans for body text, monospace only for system messages.
- **Motion:** typing effect for streamed text, card flip for judges, a glow and subtle confetti for the match winner, a larger celebration for the champion. Respect `prefers-reduced-motion`.
- **Layout:** the live screen is built for a wide desktop window; other screens are responsive down to tablet width. Basic mobile responsiveness only.
- Accessibility: sufficient contrast, keyboard-accessible controls, text alternatives for icons, `aria-live` region for the status line.
- Empty, loading and error states for every data-driven view.

---

## 6. Suggested structure

```
src/
├── api/             generated types, axios/fetch client, TanStack Query hooks
├── realtime/        SignalR connection, useTournamentLive, reducer
├── pages/           Home, Setup, BracketReview, Live, MatchDetail, History, PlayerProfile, Library
├── components/      Bracket, BracketStrip, HostBanner, PlayerPanel, JudgeCard, ResultStrip,
│                    StatusLine, Controls, ErrorPanel, ChampionScreen, FormFields, OllamaBadge
├── forms/           setup form state and validation mirroring shared spec 4.2
├── styles/          Tailwind config, theme tokens, animations
└── main.tsx, App.tsx, router
```

---

## 7. Build order (one phase at a time; each ends with a runnable check)

1. **Skeleton:** Vite + TypeScript + Tailwind + router + layout/header + Ollama status badge. Generate API types. *Done when:* the header shows a live Ollama status from `/api/health`.
2. **Library and lists:** fetch topics, judges, players; Library page with create forms. *Done when:* a judge and a player can be created and appear in the lists.
3. **Setup form:** all steps, mirrored validation, server errors by field. *Done when:* a valid setup creates a draft tournament and shows server validation errors correctly.
4. **Bracket review:** bracket chart, summary, rebuild-bracket, per-round stipulations, start. *Done when:* a tournament can be created, reviewed and started.
5. **Realtime plumbing:** SignalR hook, reducer, reconnect with refetch, a raw event log view for debugging. *Done when:* events from a running tournament appear in the log and survive a page refresh.
6. **Live screen:** bracket strip, host banner with streaming, player panels with streaming, judge cards with reveal, result strip, status line, controls, error panel, retry notice. *Done when:* a full match can be watched live from start to finish.
7. **Champion, match detail, history, player profile.** *Done when:* finished tournaments can be browsed and a player's lessons and stats are visible.
8. **Polish pass (only when the developer asks):** the arena look and feel, animations, sound-free celebration effects.

---

## 8. Rules for the coding assistant

- The backend owns all logic; the frontend must not compute winners, totals, brackets or lessons.
- Use generated types; do not hand-write API types that the OpenAPI file provides.
- Mirror validation for usability, but always display server errors.
- Do not stream judge output; reveal it on completion.
- Handle reconnects by refetching state before applying new events.
- Keep styling in theme tokens so the visual look can change easily later.
- Ask before adding anything not in the spec.
