import { useMemo, useState, type KeyboardEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { apiRequest, type ApiProblemDetails, type Judge, type Player, type Topic } from '../api/client';

type Aggregation = 'average' | 'sum' | 'highest' | 'median' | 'trimmed_average';

type SetupState = {
  topic: string;
  hostName: string;
  judges: Judge[];
  players: Player[];
  globalStipulation: string;
  formatText: string;
  aggregation: Aggregation;
};

type Step = 1 | 2 | 3 | 4 | 5;

const emptyJudge: Judge = { name: '', persona: '', taste: '' };
const emptyPlayer: Player = { name: '', persona: '', taste: '', strongTopics: [] };

const aggregationOptions: { value: Aggregation; label: string; description: string }[] = [
  { value: 'average', label: 'Average', description: 'Mean of all judge scores.' },
  { value: 'sum', label: 'Sum', description: 'Total of all judge scores.' },
  { value: 'highest', label: 'Highest', description: 'The single highest judge score.' },
  { value: 'median', label: 'Median', description: 'Middle score after sorting.' },
  { value: 'trimmed_average', label: 'Trimmed average', description: 'Drop the highest and lowest, then average the rest.' },
];

async function fetchTopics() {
  return apiRequest<Topic[]>('/api/topics');
}

async function fetchJudges() {
  return apiRequest<Judge[]>('/api/judges');
}

async function fetchPlayers() {
  return apiRequest<Player[]>('/api/players');
}

async function createJudge(judge: Judge) {
  return apiRequest<Judge>('/api/judges', {
    method: 'POST',
    body: JSON.stringify(judge),
  });
}

async function createPlayer(player: Player) {
  return apiRequest<Player>('/api/players', {
    method: 'POST',
    body: JSON.stringify(player),
  });
}

async function createTournament(payload: Record<string, unknown>) {
  return apiRequest<{ id?: string; tournamentId?: string; message?: string } | null>('/api/tournaments', {
    method: 'POST',
    body: JSON.stringify(payload),
  });
}

export function SetupPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const [step, setStep] = useState<Step>(1);
  const [form, setForm] = useState<SetupState>({
    topic: '',
    hostName: '',
    judges: [],
    players: [],
    globalStipulation: '',
    formatText: '',
    aggregation: 'average',
  });
  const [newJudge, setNewJudge] = useState<Judge>(emptyJudge);
  const [newPlayer, setNewPlayer] = useState<Player>({ ...emptyPlayer, strongTopics: [] });
  const [newPlayerStrongTopics, setNewPlayerStrongTopics] = useState('');
  const [topicSearch, setTopicSearch] = useState('');
  const [topicDropdownOpen, setTopicDropdownOpen] = useState(false);
  const [activeTopicIndex, setActiveTopicIndex] = useState(-1);
  const [serverErrors, setServerErrors] = useState<Record<string, string>>({});
  const [submitMessage, setSubmitMessage] = useState<string | null>(null);

  const topicsQuery = useQuery({ queryKey: ['topics'], queryFn: fetchTopics });
  const judgesQuery = useQuery({ queryKey: ['judges'], queryFn: fetchJudges });
  const playersQuery = useQuery({ queryKey: ['players'], queryFn: fetchPlayers });

  const judgeMutation = useMutation({
    mutationFn: createJudge,
    onSuccess: (judge) => {
      queryClient.setQueryData<Judge[]>(['judges'], (current) => [
        ...(current ?? []).filter((entry) => entry.name !== judge.name),
        judge,
      ]);
      setForm((current) => current.judges.some((entry) => entry.name === judge.name)
        || current.judges.length >= 7
        ? current
        : { ...current, judges: [...current.judges, judge] });
      setNewJudge(emptyJudge);
    },
  });

  const playerMutation = useMutation({
    mutationFn: createPlayer,
    onSuccess: (player) => {
      queryClient.setQueryData<Player[]>(['players'], (current) => [
        ...(current ?? []).filter((entry) => entry.name !== player.name),
        player,
      ]);
      setForm((current) => current.players.some((entry) => entry.name === player.name)
        || current.players.length >= 16
        ? current
        : { ...current, players: [...current.players, player] });
      setNewPlayer({ ...emptyPlayer, strongTopics: [] });
      setNewPlayerStrongTopics('');
    },
  });

  const submitMutation = useMutation({
    mutationFn: createTournament,
    onSuccess: (payload) => {
      const id = payload?.id ?? payload?.tournamentId;
      if (!id) {
        setSubmitMessage('Tournament was created, but the backend did not return its ID.');
        return;
      }
      void queryClient.invalidateQueries({ queryKey: ['tournaments'] });
      navigate(`/tournaments/${id}/bracket`);
    },
    onError: (error) => {
      const details = (error as Error).message || 'Tournament creation failed.';
      setSubmitMessage(details);
      try {
        const parsed = JSON.parse(details) as ApiProblemDetails;
        if (parsed.errors) {
          const nextErrors: Record<string, string> = {};
          parsed.errors.forEach((entry) => {
            if (entry.field) nextErrors[entry.field] = entry.message;
          });
          setServerErrors(nextErrors);
        }
      } catch {
        setServerErrors({});
      }
    },
  });

  const selectedTopic = useMemo(
    () => topicsQuery.data?.find((topic) => topic.name === form.topic),
    [form.topic, topicsQuery.data],
  );
  const filteredTopics = useMemo(() => {
    const search = topicSearch.trim().toLocaleLowerCase();
    return (topicsQuery.data ?? []).filter(
      (topic) => typeof topic.name === 'string' && topic.name.length > 0 && topic.name.toLocaleLowerCase().includes(search),
    );
  }, [topicSearch, topicsQuery.data]);

  const handleTopicKeyDown = (event: KeyboardEvent<HTMLInputElement>) => {
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      setTopicDropdownOpen(true);
      setActiveTopicIndex((current) => Math.min(current + 1, filteredTopics.length - 1));
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      setTopicDropdownOpen(true);
      setActiveTopicIndex((current) => current <= 0 ? filteredTopics.length - 1 : current - 1);
    } else if (event.key === 'Enter' && topicDropdownOpen && filteredTopics[activeTopicIndex >= 0 ? activeTopicIndex : 0]) {
      event.preventDefault();
      const topic = filteredTopics[activeTopicIndex >= 0 ? activeTopicIndex : 0];
      setForm((current) => ({ ...current, topic: topic.name ?? '' }));
      setTopicSearch(topic.name ?? '');
      setTopicDropdownOpen(false);
    } else if (event.key === 'Escape') {
      setTopicDropdownOpen(false);
    }
  };

  const validationErrors = useMemo(() => {
    const next: Record<string, string> = {};

    if (!form.topic) next.topic = 'Choose a topic.';
    if (!form.hostName.trim()) next.hostName = 'Host name is required.';
    if (form.judges.length % 2 === 0 || form.judges.length < 3 || form.judges.length > 7) {
      next.judges = 'Judges must be an odd number between 3 and 7.';
    }
    if (form.players.length < 2 || form.players.length > 16) {
      next.players = 'Players must be between 2 and 16 in the tournament.';
    }
    if (!form.formatText.trim()) next.formatText = 'A format description is required.';
    if (!form.aggregation) next.aggregation = 'Choose an aggregation method.';

    return next;
  }, [form]);

  const isReady = Object.keys(validationErrors).length === 0 && Object.keys(serverErrors).length === 0;

  const addJudge = () => {
    const trimmed = {
      name: newJudge.name?.trim() ?? '',
      persona: newJudge.persona?.trim() ?? '',
      taste: newJudge.taste?.trim() ?? '',
    };

    if (!trimmed.name || !trimmed.persona || !trimmed.taste || form.judges.length >= 7) return;
    judgeMutation.mutate(trimmed);
  };

  const addPlayer = () => {
    const trimmed = {
      name: newPlayer.name?.trim() ?? '',
      persona: newPlayer.persona?.trim() ?? '',
      taste: newPlayer.taste?.trim() ?? '',
      strongTopics: newPlayerStrongTopics.split(',').map((topic) => topic.trim()).filter(Boolean),
    };

    if (!trimmed.name || !trimmed.persona || !trimmed.taste || form.players.length >= 16) return;
    playerMutation.mutate(trimmed);
  };

  const addSavedJudge = (judge: Judge) => {
    if (form.judges.length >= 7 || form.judges.some((entry) => entry.name === judge.name)) return;
    setForm((current) => ({ ...current, judges: [...current.judges, judge] }));
  };

  const addSavedPlayer = (player: Player) => {
    if (form.players.length >= 16 || form.players.some((entry) => entry.name === player.name)) return;
    setForm((current) => ({ ...current, players: [...current.players, player] }));
  };

  const removeJudge = (name: string) => {
    setForm((current) => ({ ...current, judges: current.judges.filter((judge) => judge.name !== name) }));
  };

  const removePlayer = (name: string) => {
    setForm((current) => ({ ...current, players: current.players.filter((player) => player.name !== name) }));
  };

  const updateStep = (nextStep: Step) => setStep(nextStep);

  const submitSetup = () => {
    setSubmitMessage(null);
    setServerErrors({});
    const payload = {
      topic: form.topic,
      hostName: form.hostName,
      globalStipulation: form.globalStipulation,
      formatText: form.formatText,
      aggregation: form.aggregation,
      judges: form.judges,
      players: form.players,
    };
    submitMutation.mutate(payload);
  };

  const steps = [
    { id: 1, label: 'Basics' },
    { id: 2, label: 'Judges' },
    { id: 3, label: 'Players' },
    { id: 4, label: 'Format' },
    { id: 5, label: 'Review' },
  ] as const;

  const currentStepComponent = () => {
    if (step === 1) {
      return (
        <div className="grid gap-6 lg:grid-cols-2">
          <div
            className="relative block text-sm text-slate-300"
            onBlur={(event) => {
              const nextTarget = event.relatedTarget;
              if (!(nextTarget instanceof Node) || !event.currentTarget.contains(nextTarget)) {
                setTopicDropdownOpen(false);
              }
            }}
          >
            <label htmlFor="topic-search">Topic</label>
            <input
              id="topic-search"
              type="text"
              role="combobox"
              aria-autocomplete="list"
              aria-expanded={topicDropdownOpen}
              aria-controls="topic-options"
              aria-activedescendant={topicDropdownOpen && filteredTopics[activeTopicIndex] ? `topic-option-${activeTopicIndex}` : undefined}
              aria-invalid={Boolean(validationErrors.topic || serverErrors.topic)}
              value={topicSearch}
              onFocus={() => setTopicDropdownOpen(true)}
              onKeyDown={handleTopicKeyDown}
              onChange={(event) => {
                setTopicSearch(event.target.value);
                setForm((current) => ({ ...current, topic: '' }));
                setActiveTopicIndex(-1);
                setTopicDropdownOpen(true);
              }}
              className="mt-1 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2.5 text-white outline-none transition placeholder:text-slate-500 focus:border-sky-400 focus:ring-2 focus:ring-sky-400/20"
              placeholder="Search and select a topic"
            />
            {topicDropdownOpen && (
              <ul
                id="topic-options"
                role="listbox"
                className="absolute z-20 mt-2 max-h-60 w-full overflow-y-auto rounded-xl border border-slate-700 bg-slate-900 p-1 shadow-xl shadow-slate-950/60"
              >
                {topicsQuery.isLoading && <li role="presentation" className="px-3 py-2 text-sm text-slate-400">Loading topics…</li>}
                {topicsQuery.isError && <li role="presentation" className="px-3 py-2 text-sm text-rose-200">{topicsQuery.error instanceof Error ? topicsQuery.error.message : 'Topics could not be loaded.'}</li>}
                {!topicsQuery.isLoading && !topicsQuery.isError && filteredTopics.length === 0 && (
                  <li role="presentation" className="px-3 py-2 text-sm text-slate-400">No matching topics.</li>
                )}
                {filteredTopics.map((topic, index) => (
                  <li
                    key={topic.name}
                    id={`topic-option-${index}`}
                    role="option"
                    aria-selected={topic.name === form.topic}
                    onMouseDown={(event) => event.preventDefault()}
                    onMouseEnter={() => setActiveTopicIndex(index)}
                    onClick={() => {
                      setForm((current) => ({ ...current, topic: topic.name ?? '' }));
                      setTopicSearch(topic.name ?? '');
                      setActiveTopicIndex(index);
                      setTopicDropdownOpen(false);
                    }}
                    className={`cursor-pointer rounded-lg px-3 py-2 text-sm transition ${index === activeTopicIndex ? 'bg-sky-500/15 text-sky-100' : 'text-slate-200 hover:bg-slate-800'}`}
                  >
                    {topic.name}
                  </li>
                ))}
              </ul>
            )}
            {selectedTopic && <p className="mt-2 text-xs text-sky-200">{selectedTopic.description}</p>}
            {(validationErrors.topic || serverErrors.topic) && <p className="mt-2 text-xs text-rose-200">{validationErrors.topic ?? serverErrors.topic}</p>}
          </div>

          <label className="block text-sm text-slate-300">
            Host name
            <input
              value={form.hostName}
              onChange={(event) => setForm((current) => ({ ...current, hostName: event.target.value }))}
              className="mt-1 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2.5 text-white outline-none transition focus:border-sky-400"
              placeholder="Host name"
            />
            {(validationErrors.hostName || serverErrors.hostName) && <p className="mt-2 text-xs text-rose-200">{validationErrors.hostName ?? serverErrors.hostName}</p>}
          </label>
        </div>
      );
    }

    if (step === 2) {
      return (
        <div className="space-y-6">
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <p className="text-sm uppercase tracking-[0.2em] text-slate-400">Judge panel</p>
            <p className="mt-2 text-sm text-slate-300">Odd number, 3 to 7. Even counts fail validation.</p>
            <div className="mt-3 flex flex-wrap gap-2">
              {form.judges.map((judge) => (
                <button
                  key={judge.name}
                  type="button"
                  onClick={() => removeJudge(judge.name ?? '')}
                  aria-label={`Remove ${judge.name} from selected judges`}
                  className="rounded-full border border-sky-500/30 bg-sky-500/10 px-2 py-1 text-xs text-sky-100"
                >
                  {judge.name} ×
                </button>
              ))}
            </div>
            {(validationErrors.judges || serverErrors.judges) && <p className="mt-3 text-xs text-rose-200">{validationErrors.judges ?? serverErrors.judges}</p>}
          </div>

          <div className="grid gap-6 lg:grid-cols-[1.2fr_0.8fr]">
            <div className="space-y-3">
              <h3 className="text-lg font-semibold text-white">Saved judges</h3>
              {judgesQuery.isLoading && <p className="text-sm text-slate-300">Loading judges…</p>}
              {judgesQuery.isError && <p className="text-sm text-rose-200">{judgesQuery.error instanceof Error ? judgesQuery.error.message : 'Judges could not be loaded.'}</p>}
              {judgesQuery.data?.length === 0 && <p className="text-sm text-slate-300">No saved judges yet. Create one below.</p>}
              {judgesQuery.data?.map((judge) => (
                <button
                  key={judge.name}
                  type="button"
                  onClick={() => addSavedJudge(judge)}
                  disabled={form.judges.length >= 7 || form.judges.some((entry) => entry.name === judge.name)}
                  className="flex w-full items-center justify-between rounded-xl border border-slate-700 bg-slate-950/70 p-3 text-left text-slate-200 transition hover:border-sky-400 hover:text-white disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <span>{judge.name}</span>
                  <span className="text-xs uppercase tracking-[0.2em] text-slate-400">
                    {form.judges.some((entry) => entry.name === judge.name) ? 'Selected' : 'Add'}
                  </span>
                </button>
              ))}
            </div>

            <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
              <h3 className="text-lg font-semibold text-white">Create inline</h3>
              <div className="mt-4 space-y-3">
                <input value={newJudge.name ?? ''} onChange={(event) => setNewJudge((current) => ({ ...current, name: event.target.value }))} className="w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Name" />
                <textarea value={newJudge.persona ?? ''} onChange={(event) => setNewJudge((current) => ({ ...current, persona: event.target.value }))} className="min-h-20 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Persona" />
                <textarea value={newJudge.taste ?? ''} onChange={(event) => setNewJudge((current) => ({ ...current, taste: event.target.value }))} className="min-h-20 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Taste" />
                <button
                  type="button"
                  onClick={addJudge}
                  disabled={judgeMutation.isPending || form.judges.length >= 7 || !newJudge.name?.trim() || !newJudge.persona?.trim() || !newJudge.taste?.trim()}
                  className="rounded-xl bg-sky-500 px-4 py-2 font-medium text-slate-950 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {judgeMutation.isPending ? 'Saving…' : 'Create and add judge'}
                </button>
                {judgeMutation.isError && <p className="text-sm text-rose-200">{judgeMutation.error instanceof Error ? judgeMutation.error.message : 'Judge creation failed.'}</p>}
              </div>
            </div>
          </div>
        </div>
      );
    }

    if (step === 3) {
      return (
        <div className="space-y-6">
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <p className="text-sm uppercase tracking-[0.2em] text-slate-400">Players</p>
            <p className="mt-2 text-sm text-slate-300">2 to 16 players. Every player is unique and names cannot collide with the host or judges.</p>
            <div className="mt-3 flex flex-wrap gap-2">
              {form.players.map((player) => (
                <button
                  key={player.name}
                  type="button"
                  onClick={() => removePlayer(player.name ?? '')}
                  aria-label={`Remove ${player.name} from selected players`}
                  className="rounded-full border border-violet-500/30 bg-violet-500/10 px-2 py-1 text-xs text-violet-100"
                >
                  {player.name} ×
                </button>
              ))}
            </div>
            {(validationErrors.players || serverErrors.players) && <p className="mt-3 text-xs text-rose-200">{validationErrors.players ?? serverErrors.players}</p>}
          </div>

          <div className="grid gap-6 lg:grid-cols-[1.2fr_0.8fr]">
            <div className="space-y-3">
              <h3 className="text-lg font-semibold text-white">Saved players</h3>
              {playersQuery.isLoading && <p className="text-sm text-slate-300">Loading players…</p>}
              {playersQuery.isError && <p className="text-sm text-rose-200">{playersQuery.error instanceof Error ? playersQuery.error.message : 'Players could not be loaded.'}</p>}
              {playersQuery.data?.length === 0 && <p className="text-sm text-slate-300">No saved players yet. Create one below.</p>}
              {playersQuery.data?.map((player) => (
                <button
                  key={player.name}
                  type="button"
                  onClick={() => addSavedPlayer(player)}
                  disabled={form.players.length >= 16 || form.players.some((entry) => entry.name === player.name)}
                  className="flex w-full items-center justify-between rounded-xl border border-slate-700 bg-slate-950/70 p-3 text-left text-slate-200 transition hover:border-violet-400 hover:text-white disabled:cursor-not-allowed disabled:opacity-50"
                >
                  <span>{player.name}</span>
                  <span className="text-xs uppercase tracking-[0.2em] text-slate-400">
                    {form.players.some((entry) => entry.name === player.name) ? 'Selected' : 'Add'}
                  </span>
                </button>
              ))}
            </div>

            <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
              <h3 className="text-lg font-semibold text-white">Create inline</h3>
              <div className="mt-4 space-y-3">
                <input value={newPlayer.name ?? ''} onChange={(event) => setNewPlayer((current) => ({ ...current, name: event.target.value }))} className="w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Name" />
                <textarea value={newPlayer.persona ?? ''} onChange={(event) => setNewPlayer((current) => ({ ...current, persona: event.target.value }))} className="min-h-20 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Persona" />
                <textarea value={newPlayer.taste ?? ''} onChange={(event) => setNewPlayer((current) => ({ ...current, taste: event.target.value }))} className="min-h-20 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Taste" />
                <input value={newPlayerStrongTopics} onChange={(event) => setNewPlayerStrongTopics(event.target.value)} className="w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white" placeholder="Strong topics, separated by commas" />
                <button
                  type="button"
                  onClick={addPlayer}
                  disabled={playerMutation.isPending || form.players.length >= 16 || !newPlayer.name?.trim() || !newPlayer.persona?.trim() || !newPlayer.taste?.trim()}
                  className="rounded-xl bg-violet-500 px-4 py-2 font-medium text-slate-950 disabled:cursor-not-allowed disabled:opacity-50"
                >
                  {playerMutation.isPending ? 'Saving…' : 'Create and add player'}
                </button>
                {playerMutation.isError && <p className="text-sm text-rose-200">{playerMutation.error instanceof Error ? playerMutation.error.message : 'Player creation failed.'}</p>}
              </div>
            </div>
          </div>
        </div>
      );
    }

    if (step === 4) {
      return (
        <div className="space-y-6">
          <label className="block text-sm text-slate-300">
            Global stipulation
            <textarea
              value={form.globalStipulation}
              onChange={(event) => setForm((current) => ({ ...current, globalStipulation: event.target.value }))}
              className="mt-1 min-h-28 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Optional rules across all rounds"
            />
          </label>

          <label className="block text-sm text-slate-300">
            Format
            <textarea
              value={form.formatText}
              onChange={(event) => setForm((current) => ({ ...current, formatText: event.target.value }))}
              className="mt-1 min-h-20 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="8 players, knockout"
            />
            {(validationErrors.formatText || serverErrors.formatText) && <p className="mt-2 text-xs text-rose-200">{validationErrors.formatText ?? serverErrors.formatText}</p>}
          </label>

          <div>
            <p className="text-sm font-medium text-slate-200">Aggregation</p>
            <div className="mt-3 grid gap-3 md:grid-cols-2 xl:grid-cols-3">
              {aggregationOptions.map((option) => (
                <label key={option.value} className={`rounded-2xl border p-3 text-left ${form.aggregation === option.value ? 'border-sky-400 bg-sky-500/10 text-sky-100' : 'border-slate-700 bg-slate-900/70 text-slate-200'}`}>
                  <input
                    type="radio"
                    name="aggregation"
                    value={option.value}
                    checked={form.aggregation === option.value}
                    onChange={() => setForm((current) => ({ ...current, aggregation: option.value }))}
                    className="sr-only"
                  />
                  <span className="block text-base font-semibold">{option.label}</span>
                  <span className="mt-2 block text-xs text-slate-300">{option.description}</span>
                </label>
              ))}
            </div>
            <p className="mt-3 text-xs text-slate-300">Scale is fixed at 10, and ties are decided by the judges’ vote.</p>
          </div>
        </div>
      );
    }

    return (
      <div className="space-y-6">
        <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
          <h3 className="text-xl font-semibold text-white">Review</h3>
          <dl className="mt-4 grid gap-4 md:grid-cols-2">
            <div><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Topic</dt><dd className="mt-1 text-slate-100">{form.topic || '—'}</dd></div>
            <div><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Host</dt><dd className="mt-1 text-slate-100">{form.hostName || '—'}</dd></div>
            <div><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Judges</dt><dd className="mt-1 text-slate-100">{form.judges.length} selected</dd></div>
            <div><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Players</dt><dd className="mt-1 text-slate-100">{form.players.length} selected</dd></div>
            <div className="md:col-span-2"><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Format</dt><dd className="mt-1 text-slate-100">{form.formatText || '—'}</dd></div>
            <div className="md:col-span-2"><dt className="text-xs uppercase tracking-[0.2em] text-slate-400">Aggregation</dt><dd className="mt-1 text-slate-100">{form.aggregation}</dd></div>
          </dl>
        </div>
      </div>
    );
  };

  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <div className="flex flex-col gap-4 md:flex-row md:items-end md:justify-between">
        <div>
          <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Setup</p>
          <h2 className="mt-4 text-3xl font-black tracking-tight text-white">Create a tournament</h2>
        </div>
        <div className="rounded-full border border-slate-700 bg-slate-900/70 px-3 py-1.5 text-xs uppercase tracking-[0.24em] text-slate-300">
          Step {step} of 5
        </div>
      </div>

      <div className="mt-8 flex flex-wrap gap-2">
        {steps.map((item) => (
          <button
            key={item.id}
            type="button"
            onClick={() => updateStep(item.id)}
            className={`rounded-full px-4 py-2 text-sm font-medium transition ${step === item.id ? 'bg-sky-500 text-slate-950' : 'border border-slate-700 bg-slate-900/70 text-slate-300 hover:border-slate-500 hover:text-white'}`}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div className="mt-8">{currentStepComponent()}</div>

      {submitMessage && <p className="mt-6 rounded-xl border border-rose-500/40 bg-rose-500/10 px-4 py-3 text-sm text-rose-100">{submitMessage}</p>}

      <div className="mt-8 flex flex-wrap items-center justify-between gap-3 border-t border-slate-800 pt-5">
        <button
          type="button"
          onClick={() => setStep((current) => Math.max(1, current - 1) as Step)}
          className="rounded-xl border border-slate-700 bg-slate-900/60 px-4 py-2 text-sm font-medium text-slate-200 disabled:opacity-40"
          disabled={step === 1}
        >
          Back
        </button>

        {step < 5 ? (
          <button
            type="button"
            onClick={() => setStep((current) => Math.min(5, current + 1) as Step)}
            className="rounded-xl bg-sky-500 px-5 py-2.5 font-medium text-slate-950"
          >
            Next
          </button>
        ) : (
          <button
            type="button"
            onClick={submitSetup}
            disabled={!isReady || submitMutation.isPending}
            className="rounded-xl bg-sky-500 px-5 py-2.5 font-medium text-slate-950 disabled:cursor-not-allowed disabled:bg-slate-700 disabled:text-slate-300"
          >
            {submitMutation.isPending ? 'Creating…' : 'Create tournament'}
          </button>
        )}
      </div>
    </section>
  );
}
