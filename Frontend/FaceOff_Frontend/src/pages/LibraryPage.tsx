import { useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { apiRequest, type Judge, type Player, type Topic } from '../api/client';

type LibraryTab = 'topics' | 'judges' | 'players';

type PlayerFormState = {
  name: string;
  persona: string;
  taste: string;
  strongTopicsInput: string;
};

const emptyJudge = { name: '', persona: '', taste: '' };
const emptyPlayer: PlayerFormState = { name: '', persona: '', taste: '', strongTopicsInput: '' };

async function fetchTopics(): Promise<Topic[]> {
  return apiRequest<Topic[]>('/api/topics');
}

async function fetchJudges(): Promise<Judge[]> {
  return apiRequest<Judge[]>('/api/judges');
}

async function fetchPlayers(): Promise<Player[]> {
  return apiRequest<Player[]>('/api/players');
}

async function createJudge(input: Judge) {
  return apiRequest<Judge>('/api/judges', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

async function createPlayer(input: { name: string; persona: string; taste: string; strongTopics: string[] }) {
  return apiRequest<Player>('/api/players', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export function LibraryPage() {
  const queryClient = useQueryClient();
  const [activeTab, setActiveTab] = useState<LibraryTab>('topics');
  const [judgeForm, setJudgeForm] = useState(emptyJudge);
  const [playerForm, setPlayerForm] = useState(emptyPlayer);

  const topicsQuery = useQuery({
    queryKey: ['topics'],
    queryFn: fetchTopics,
  });

  const judgesQuery = useQuery({
    queryKey: ['judges'],
    queryFn: fetchJudges,
  });

  const playersQuery = useQuery({
    queryKey: ['players'],
    queryFn: fetchPlayers,
  });

  const judgeMutation = useMutation({
    mutationFn: createJudge,
    onSuccess: (judge) => {
      setJudgeForm(emptyJudge);
      queryClient.setQueryData<Judge[]>(['judges'], (current) => [
        ...(current ?? []).filter((entry) => entry.name !== judge.name),
        judge,
      ]);
    },
  });

  const playerMutation = useMutation({
    mutationFn: createPlayer,
    onSuccess: (player) => {
      setPlayerForm(emptyPlayer);
      queryClient.setQueryData<Player[]>(['players'], (current) => [
        ...(current ?? []).filter((entry) => entry.name !== player.name),
        player,
      ]);
    },
  });

  const topicSummary = useMemo(() => {
    if (!topicsQuery.data) return 'Loading topics…';
    return `${topicsQuery.data.length} topics available`;
  }, [topicsQuery.data]);

  const tabs: { id: LibraryTab; label: string }[] = [
    { id: 'topics', label: 'Topics' },
    { id: 'judges', label: 'Judges' },
    { id: 'players', label: 'Players' },
  ];

  const renderTopics = () => (
    <div className="grid gap-4 md:grid-cols-2">
      {topicsQuery.isLoading && <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4 text-slate-300">Loading topics…</div>}
      {topicsQuery.isError && <div className="rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100">{topicsQuery.error instanceof Error ? topicsQuery.error.message : 'Topics could not be loaded.'}</div>}
      {topicsQuery.data?.map((topic) => (
        <article key={topic.name} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
          <div className="flex items-center justify-between gap-3">
            <h3 className="text-xl font-semibold text-white">{topic.name}</h3>
            <span className="rounded-full border border-sky-500/30 bg-sky-500/10 px-2 py-0.5 text-[10px] uppercase tracking-[0.2em] text-sky-200">
              {topic.maxWords ?? 0} words
            </span>
          </div>
          <p className="mt-3 text-sm text-slate-300">{topic.description}</p>
        </article>
      ))}
    </div>
  );

  const renderJudges = () => (
    <div className="grid gap-6 lg:grid-cols-[1.2fr_0.8fr]">
      <div className="space-y-4">
        {judgesQuery.isLoading && <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4 text-slate-300">Loading judges…</div>}
        {judgesQuery.isError && <div className="rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100">{judgesQuery.error instanceof Error ? judgesQuery.error.message : 'Judges could not be loaded.'}</div>}
        {judgesQuery.data?.length === 0 && <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4 text-slate-300">No saved judges yet. Create one here.</div>}
        {judgesQuery.data?.map((judge) => (
          <article key={judge.name} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <h3 className="text-lg font-semibold text-white">{judge.name}</h3>
            <p className="mt-2 text-sm text-slate-300">
              <span className="font-medium text-slate-100">Persona:</span> {judge.persona}
            </p>
            <p className="mt-2 text-sm text-slate-300">
              <span className="font-medium text-slate-100">Taste:</span> {judge.taste}
            </p>
          </article>
        ))}
      </div>

      <form
        className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5"
        onSubmit={(event) => {
          event.preventDefault();
          judgeMutation.mutate({
            name: judgeForm.name.trim(),
            persona: judgeForm.persona.trim(),
            taste: judgeForm.taste.trim(),
          });
        }}
      >
        <h3 className="text-xl font-semibold text-white">Create judge</h3>
        <div className="mt-4 space-y-4">
          <label className="block text-sm text-slate-300">
            Name
            <input
              value={judgeForm.name}
              onChange={(event) => setJudgeForm((current) => ({ ...current, name: event.target.value }))}
              className="mt-1 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none ring-0 transition focus:border-sky-400"
              placeholder="Judge name"
              required
            />
          </label>
          <label className="block text-sm text-slate-300">
            Persona
            <textarea
              value={judgeForm.persona}
              onChange={(event) => setJudgeForm((current) => ({ ...current, persona: event.target.value }))}
              className="mt-1 min-h-24 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Strict technical critic."
              required
            />
          </label>
          <label className="block text-sm text-slate-300">
            Taste
            <textarea
              value={judgeForm.taste}
              onChange={(event) => setJudgeForm((current) => ({ ...current, taste: event.target.value }))}
              className="mt-1 min-h-24 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Values originality and sharp punchlines."
              required
            />
          </label>
        </div>
        <button
          type="submit"
          disabled={judgeMutation.isPending || !judgeForm.name.trim() || !judgeForm.persona.trim() || !judgeForm.taste.trim()}
          className="mt-5 inline-flex items-center justify-center rounded-xl bg-sky-500 px-4 py-2 font-medium text-slate-950 transition hover:bg-sky-400 disabled:cursor-not-allowed disabled:opacity-60"
        >
          {judgeMutation.isPending ? 'Saving…' : 'Create judge'}
        </button>
        {judgeMutation.isError && (
          <p className="mt-3 rounded-lg border border-rose-500/40 bg-rose-500/10 p-2 text-sm text-rose-100">
            {judgeMutation.error instanceof Error ? judgeMutation.error.message : 'Judge creation failed.'}
          </p>
        )}
      </form>
    </div>
  );

  const renderPlayers = () => (
    <div className="grid gap-6 lg:grid-cols-[1.2fr_0.8fr]">
      <div className="space-y-4">
        {playersQuery.isLoading && <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4 text-slate-300">Loading players…</div>}
        {playersQuery.isError && <div className="rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100">{playersQuery.error instanceof Error ? playersQuery.error.message : 'Players could not be loaded.'}</div>}
        {playersQuery.data?.length === 0 && <div className="rounded-xl border border-slate-800 bg-slate-900/60 p-4 text-slate-300">No saved players yet. Create one here.</div>}
        {playersQuery.data?.map((player) => (
          <article key={player.name} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <h3 className="text-lg font-semibold text-white">{player.name}</h3>
            <p className="mt-2 text-sm text-slate-300">
              <span className="font-medium text-slate-100">Persona:</span> {player.persona}
            </p>
            <p className="mt-2 text-sm text-slate-300">
              <span className="font-medium text-slate-100">Taste:</span> {player.taste}
            </p>
            {player.strongTopics && player.strongTopics.length > 0 && (
              <div className="mt-3 flex flex-wrap gap-2">
                {player.strongTopics.map((topic) => (
                  <span key={topic} className="rounded-full border border-violet-500/30 bg-violet-500/10 px-2 py-1 text-[10px] uppercase tracking-[0.2em] text-violet-200">
                    {topic}
                  </span>
                ))}
              </div>
            )}
          </article>
        ))}
      </div>

      <form
        className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5"
        onSubmit={(event) => {
          event.preventDefault();
          playerMutation.mutate({
            name: playerForm.name.trim(),
            persona: playerForm.persona.trim(),
            taste: playerForm.taste.trim(),
            strongTopics: playerForm.strongTopicsInput
              .split(',')
              .map((topic) => topic.trim())
              .filter(Boolean),
          });
        }}
      >
        <h3 className="text-xl font-semibold text-white">Create player</h3>
        <div className="mt-4 space-y-4">
          <label className="block text-sm text-slate-300">
            Name
            <input
              value={playerForm.name}
              onChange={(event) => setPlayerForm((current) => ({ ...current, name: event.target.value }))}
              className="mt-1 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Player name"
              required
            />
          </label>
          <label className="block text-sm text-slate-300">
            Persona
            <textarea
              value={playerForm.persona}
              onChange={(event) => setPlayerForm((current) => ({ ...current, persona: event.target.value }))}
              className="mt-1 min-h-24 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Cocky freestyle veteran."
              required
            />
          </label>
          <label className="block text-sm text-slate-300">
            Taste
            <textarea
              value={playerForm.taste}
              onChange={(event) => setPlayerForm((current) => ({ ...current, taste: event.target.value }))}
              className="mt-1 min-h-24 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Loves wordplay and dangerous punchlines."
              required
            />
          </label>
          <label className="block text-sm text-slate-300">
            Strong topics
            <input
              value={playerForm.strongTopicsInput}
              onChange={(event) => setPlayerForm((current) => ({ ...current, strongTopicsInput: event.target.value }))}
              className="mt-1 w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
              placeholder="Topic names"
            />
          </label>
        </div>
        <button
          type="submit"
          disabled={playerMutation.isPending || !playerForm.name.trim() || !playerForm.persona.trim() || !playerForm.taste.trim()}
          className="mt-5 inline-flex items-center justify-center rounded-xl bg-violet-500 px-4 py-2 font-medium text-slate-950 transition hover:bg-violet-400 disabled:cursor-not-allowed disabled:opacity-60"
        >
          {playerMutation.isPending ? 'Saving…' : 'Create player'}
        </button>
        {playerMutation.isError && (
          <p className="mt-3 rounded-lg border border-rose-500/40 bg-rose-500/10 p-2 text-sm text-rose-100">
            {playerMutation.error instanceof Error ? playerMutation.error.message : 'Player creation failed.'}
          </p>
        )}
      </form>
    </div>
  );

  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <div className="flex flex-col gap-3 md:flex-row md:items-end md:justify-between">
        <div>
          <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Library</p>
          <h2 className="mt-4 text-3xl font-black tracking-tight text-white">Topics, judges, and players</h2>
        </div>
        <div className="rounded-full border border-slate-700 bg-slate-900/70 px-3 py-1.5 text-xs uppercase tracking-[0.24em] text-slate-300">
          {topicSummary}
        </div>
      </div>

      <div className="mt-8 flex gap-2 border-b border-slate-800 pb-4">
        {tabs.map((tab) => (
          <button
            key={tab.id}
            type="button"
            onClick={() => setActiveTab(tab.id)}
            className={`rounded-full px-4 py-2 text-sm font-medium transition ${
              activeTab === tab.id
                ? 'bg-sky-500 text-slate-950'
                : 'border border-slate-700 bg-slate-900/60 text-slate-300 hover:border-slate-500 hover:text-white'
            }`}
          >
            {tab.label}
          </button>
        ))}
      </div>

      <div className="mt-8">{activeTab === 'topics' && renderTopics()}</div>
      <div className="mt-8">{activeTab === 'judges' && renderJudges()}</div>
      <div className="mt-8">{activeTab === 'players' && renderPlayers()}</div>
    </section>
  );
}
