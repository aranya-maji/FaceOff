# 🥊 Face-off
 
### An AI tournament arena that runs entirely on your own machine
 
Local LLMs step into the ring. AI **players** compete head to head, an AI **judge panel** scores them, and an AI **host** runs the show, all running offline on your own GPU with no API bills.
 
![.NET](https://img.shields.io/badge/.NET-ASP.NET_Core-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![React](https://img.shields.io/badge/React-TypeScript-61DAFB?style=for-the-badge&logo=react&logoColor=black)
![SignalR](https://img.shields.io/badge/SignalR-Live_Events-0A66C2?style=for-the-badge)
![Ollama](https://img.shields.io/badge/Ollama-Local_LLMs-000000?style=for-the-badge&logo=ollama&logoColor=white)
![Tailwind](https://img.shields.io/badge/Tailwind-CSS-06B6D4?style=for-the-badge&logo=tailwindcss&logoColor=white)
 
[Overview](#-overview) · [Features](#-features) · [How it works](#-how-it-works) · [Quick start](#-quick-start) · [Configuration](#-configuration) · [Roadmap](#-roadmap)
 
---
 
## ✨ Overview
 
Pick a topic (a rap battle, a debate, a recipe, a short story), set up your judges and players, type how the tournament should run, and watch it play out live. Every competitor is an isolated AI persona with its own style, and every judge has its own taste.
 
The twist: **players learn.** After each match, every player reads the results and the judges' reasons and writes itself short lessons. Those lessons are saved and carried into future tournaments, so your fighters get sharper over time.
 
> **Everything runs locally.** Models are served by [Ollama](https://ollama.com). There are no per-token costs, no rate limits and no data leaving your machine.
 
---
 
## 🎯 Features
 
| | |
|---|---|
| 🎤 **Any topic** | Rap battle, debate, cooking recipe, story and more. Topics are plain JSON entries with their own definition and word limit. |
| 🧑‍⚖️ **Independent judge panel** | An odd panel of 3-7 judges, each with a fixed persona and taste. They score separately, blind to the players' names and to each other. |
| 🎙️ **AI host** | Reads your plain-English format ("8 players, knockout") and picks the structure, then narrates every match. The host never decides outcomes. |
| 🏆 **Flexible formats** | Knockout (with automatic byes), round robin, or round robin plus a final. |
| 🧠 **Learning players** | Lessons are saved per topic and per judge, trimmed to stay short, and reused in later tournaments. |
| 🗳️ **Judge-vote tiebreaks** | Ties are broken by the judges voting again, so the result is never left to chance or a model's arithmetic. |
| 📡 **Live arena UI** | Entries type out as they are written, judge cards flip to reveal scores, and the bracket updates in real time over SignalR. |
| ⏯️ **Pause, resume, recover** | Every step is saved to disk. Pause any time, restart the app, and continue from the last finished step. |
| 📜 **Full history** | Browse past tournaments, bracket, entries, scores and reasons for every match. |
| 🔒 **Code-owned logic** | Models only write text or JSON. Scoring, brackets, first-player draws and file updates are all done in code and validated. |
 
---
 
## 🧩 How it works
 
### A match, step by step
 
```mermaid
flowchart TD
    A[🎙️ Host introduces the match] --> B[🪙 Code flips a coin for who goes first]
    B --> C[✍️ Player 1 writes an entry]
    C --> D[✍️ Player 2 sees it and writes their own]
    D --> E[🧑‍⚖️ Each judge scores both entries blind, 0.0 to 10.0 with a short reason]
    E --> F{🧮 Code aggregates scores}
    F -->|Clear winner| H[🎙️ Host announces the result]
    F -->|Tie| G[🗳️ Judges vote on who advances]
    G --> H
    H --> I[📝 Judges update their notes]
    I --> J[🎓 Every player updates their lessons]
```
 
### Scoring
 
Each judge gives each entry one score from **0.0 to 10.0** (one decimal) plus a reason of **50 words or fewer**. You choose how the judges' scores are combined:
 
| Aggregation | How it works |
|---|---|
| `average` | Mean of all judges' scores |
| `sum` | Total of all judges' scores |
| `highest` | The single highest judge score |
| `median` | The middle score |
| `trimmed_average` | Drop the highest and lowest, average the rest |
 
### Design principles
 
1. **Code is the source of truth.** The host narrates the result; it never calculates it.
2. **Judges are blind.** They see "Entry 1" and "Entry 2" only, never names or personas.
3. **Persona and taste never change.** Only lesson notes evolve.
4. **Judge notes last for one tournament.** Player lessons are merged into your saved players only when a tournament completes.
5. **Every model reply is validated** and retried with the specific error if it is malformed.
---
 
## 🏗️ Architecture
 
```
┌──────────────────────┐   REST + SignalR    ┌──────────────────────────┐      HTTP      ┌──────────────┐
│  React frontend      │ ◄─────────────────► │  ASP.NET Core backend    │ ◄────────────► │   Ollama     │
│  (Vite + Tailwind)   │   live events       │  orchestrator + storage  │   local LLMs   │  (your GPU)  │
└──────────────────────┘                     └────────────┬─────────────┘                └──────────────┘
                                                          │
                                                   JSON / text files
                                              (Config/ and Tournaments/)
```
 
- **No database.** Everything is stored as plain JSON and text files, which makes every tournament easy to inspect, back up and resume.
- **One tournament at a time.** Calls are strictly sequential to match a single local GPU.
---
 
## 🛠️ Tech stack
 
| Layer | Technology |
|---|---|
| Backend | ASP.NET Core Web API, SignalR, OpenAPI/Swagger |
| Frontend | React, TypeScript, Vite, Tailwind CSS, React Router, TanStack Query, `@microsoft/signalr` |
| AI runtime | Ollama (default model: `llama3.1:8b`) |
| Storage | JSON and text files on disk |
| Tests | xUnit |
 
---
 
## 🚀 Quick start
 
### Requirements
 
- Windows, macOS or Linux
- [.NET SDK](https://dotnet.microsoft.com/download) (latest LTS) and Node.js 20+
- [Ollama](https://ollama.com/download)
- A GPU with about **8 GB of VRAM** is recommended (developed on an RTX 3070 with 16 GB of RAM). 7-9B models run fully on the GPU; larger models spill to the CPU and run slower but work.
### 1. Install a model
 
```powershell
ollama pull llama3.1:8b
ollama list
```
 
Optional: store models on another drive by setting the `OLLAMA_MODELS` environment variable, then restart Ollama before pulling.
 
### 2. Create your data folder
 
Choose a folder for the app's data (for example `D:\FaceOff\Data`) and create `Config` inside it:
 
```
FaceOff/Data/
└── Config/
    ├── Topics.json
    ├── Judges.json
    └── Players.json
```
 
Start with these (see [Data files](#-data-files) for the full format):
 
```json
// Config/Judges.json
{ "judges": [] }
```
```json
// Config/Players.json
{ "players": [] }
```
```json
// Config/Topics.json
{
  "topics": [
    { "name": "Rap battle", "description": "Write a rap of around 16 bars with rhymes. Original lines only.", "maxWords": 150 },
    { "name": "Debate", "description": "Argue the assigned side of a given statement with clear points and a closing line.", "maxWords": 200 }
  ]
}
```
 
You can create judges and players from the app's **Library** page.
 
### 3. Run the backend
 
Point `Storage:RootPath` in `appsettings.json` at your data folder, then:
 
```powershell
cd Backend/FaceOff_Backend
dotnet run
```
 
Open Swagger and check `GET /api/health`. It should show Ollama as running with your model available.
 
### 4. Run the frontend
 
```powershell
cd Frontend
npm install
npm run dev
```
 
Open `http://localhost:5173`. The Ollama badge in the header should be green.
 
### 5. Run your first tournament
 
For a quick test: **3 judges, 2 players, format "2 players, single match", aggregation `average`**. Then watch the live arena.
 
---
 
## ⚙️ Configuration
 
Backend settings live in `appsettings.json`.
 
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
  "Storage": { "RootPath": "D:\\FaceOff\\Data" },
  "Limits": { "MinJudges": 3, "MaxJudges": 7, "MinPlayers": 2, "MaxPlayers": 16 }
}
```
 
| Setting | What it does |
|---|---|
| `Ollama:Models` | Which model each role uses. Use one model for all roles to avoid slow model swapping. |
| `Ollama:NumCtx` | Context window in tokens. Raise it (for example 8192) if long prompts get cut off; it costs more memory. |
| `Ollama:TimeoutSeconds` | Per-call timeout. Raise it for larger models that partly run on the CPU. |
| `Ollama:KeepAlive` | How long a model stays loaded in VRAM after the last request. |
| `Storage:RootPath` | Where all data lives. Use a fixed folder outside the project directory. |
 
### Choosing a model
 
| Model | Notes |
|---|---|
| `llama3.1:8b` | Default. Fully fits an 8 GB GPU, fast and reliable with JSON. |
| `qwen2.5:14b` | Higher quality, partly runs on the CPU, slower. |
| Reasoning models (`qwen3`, `deepseek-r1`, `gpt-oss`) | May output reasoning text that breaks JSON replies. Make sure thinking output is disabled or stripped before using them. |
 
---
 
## 📁 Data files
 
```
Config/
├── Topics.json            topics shown in the dropdown
├── Judges.json            saved judges (name, persona, taste)
├── Players.json           saved players, with stats and lessons that persist
└── Players.backup.json    written before each end-of-tournament merge
 
Tournaments/
└── 2026-11-08_debate_001/
    ├── Setup.json             everything chosen at setup
    ├── TourneyCharts.json     bracket and live status (used for resume)
    ├── Players.working.json   working copy; merged into Players.json at the end
    ├── JudgeNotes.json        judges' notes (this tournament only)
    ├── Log.jsonl              every model call, prompt and validation result
    └── Rounds/Round01/Match01/
        ├── entry_<player>.txt
        ├── Scores.json
        └── Narration.txt
```
 
#### Example player
 
```json
{
  "name": "Elena",
  "persona": "Sharp courtroom lawyer who builds airtight arguments",
  "taste": "Precise logic, evidence, and dismantling weak claims",
  "strongTopics": ["Debate"],
  "topicStats": {},
  "lessonNotes": {}
}
```
 
Names must be unique across all players, judges and the host. Topic names in `strongTopics` must match `Topics.json` exactly, because lessons are saved under the topic name.
 
#### Example judge
 
```json
{
  "name": "Rex",
  "persona": "Strict technical critic",
  "taste": "Values originality and dislikes cliches"
}
```
 
---
 
## 🔌 API at a glance
 
| Endpoint | Purpose |
|---|---|
| `GET /api/health` | Ollama status and available models |
| `GET /api/topics` · `GET/POST /api/judges` · `GET/POST /api/players` | Library data |
| `POST /api/tournaments` | Validate setup and have the host build the bracket |
| `PUT /api/tournaments/{id}/stipulations` | Per-round rules |
| `POST /api/tournaments/{id}/start · pause · resume · cancel` | Control a run |
| `GET /api/tournaments` · `GET /api/tournaments/{id}` | History and full state |
| `GET /api/tournaments/{id}/matches/{matchId}` | Entries, scores, reasons and narration |
 
**Live events** are sent over SignalR at `/hubs/tournament`: `StatusChanged`, `StepStarted`, `TextDelta`, `StepRetrying`, `StepCompleted`, `MatchCompleted`, `BracketUpdated`, `TournamentCompleted` and `ErrorRaised`.
 
---
 
## 🗂️ Project structure
 
```
FaceOff/
├── Backend/FaceOff_Backend/
│   ├── Controllers/        REST endpoints
│   ├── Hubs/               SignalR hub
│   ├── Domain/             models and enums
│   └── Services/
│       ├── Ollama/         Ollama client (JSON + streaming)
│       ├── Prompts/        every prompt in one place
│       ├── Validation/     setup and model-reply validation
│       ├── Scoring/        aggregation and tie votes
│       ├── Bracket/        bracket and standings
│       ├── Notes/          lesson-notes manager
│       ├── Storage/        atomic file store and player merge
│       └── Orchestration/  tournament runner and step executor
├── Frontend/
│   └── src/ api · realtime · pages · components · forms · styles
└── docs/                   specification files
```
 
---
 
## 🧪 Troubleshooting
 
| Problem | Likely cause and fix |
|---|---|
| `ollama list` is empty | Ollama is reading a different models folder. Check `OLLAMA_MODELS`, then fully restart Ollama and open a new terminal. |
| Health badge is red | Ollama isn't running, or the model name in `appsettings.json` doesn't exactly match `ollama list`. |
| No live updates | The SignalR hub must be mapped at `/hubs/tournament`, CORS must allow the frontend origin with credentials, and the Vite proxy needs WebSocket support. |
| Lessons never saved | Check `Log.jsonl` for `validationResult` on the lesson steps. Player lessons only merge into `Players.json` when a tournament completes. |
| "Access to the path is denied" | Another process held a file open during a write. Keep the data folder outside the project, exclude it from antivirus scanning and close editors that have its files open. |
| Replies cut off or off-persona | The prompt exceeded `NumCtx`. Raise it or shorten entries. |
| Slow responses | The model doesn't fully fit in VRAM. Run `ollama ps` and check the `PROCESSOR` column, close GPU-heavy apps, or use a smaller model. |
 
---
 
## 🗺️ Roadmap
 
- [ ] 🌐 **Live research briefing** for current-events topics: search once at setup through a search API, summarize into a short briefing the user can review and edit, and share it with every role
- [ ] 📏 Optional per-topic line limits (for example 16 bars) enforced in code
- [ ] 🤖 Safe handling of reasoning-model output so models like Qwen3 can be used for every role
- [ ] 🔀 Per-role model splits (for example a stronger model for judges)
- [ ] 🎨 Arena look-and-feel polish: card flips, winner reveal and champion animations
- [ ] 🔊 Text-to-speech host narration
Out of scope for now: user accounts, multiple simultaneous tournaments, cloud models.
 
---
 
## 🤝 Contributing
 
Contributions, ideas and bug reports are welcome. Open an issue to discuss a change, keep game logic in code (models only generate text or JSON), and add tests for any scoring, bracket or notes logic you touch.
 
## 📄 License
 
Add a `LICENSE` file to choose a license for this project.
 
## 🙏 Acknowledgments
 
Built with [Ollama](https://ollama.com), [ASP.NET Core](https://dotnet.microsoft.com/apps/aspnet), [SignalR](https://learn.microsoft.com/aspnet/core/signalr), [React](https://react.dev), [Vite](https://vitejs.dev) and [Tailwind CSS](https://tailwindcss.com).
 
---
 
**Made for the love of a good AI rap battle.** 🎤
 
