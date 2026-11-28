import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery } from '@tanstack/react-query';
import { apiRequest } from '../api/client';
import type { components } from '../api/generated';

type TournamentState = components['schemas']['TournamentState'];

async function fetchTournament(id: string): Promise<TournamentState> {
  return apiRequest<TournamentState>(`/api/tournaments/${encodeURIComponent(id)}`);
}

async function rebuildBracket(id: string, formatText: string) {
  return apiRequest(`/api/tournaments/${encodeURIComponent(id)}/rebuild-bracket`, {
    method: 'POST',
    body: JSON.stringify({ formatText }),
  });
}

async function saveStipulations(id: string, stipulations: Record<string, string>) {
  return apiRequest(`/api/tournaments/${encodeURIComponent(id)}/stipulations`, {
    method: 'PUT',
    body: JSON.stringify(stipulations),
  });
}

async function startTournament(
  id: string,
  stipulations: Record<string, string>,
  savedStipulations: Record<string, string>,
  isReady: boolean,
) {
  const rounds = new Set([...Object.keys(stipulations), ...Object.keys(savedStipulations)]);
  const stipulationsChanged = [...rounds].some(
    (round) => (stipulations[round] ?? '') !== (savedStipulations[round] ?? ''),
  );

  if (stipulationsChanged || !isReady) {
    await saveStipulations(id, stipulations);
  }

  return apiRequest(`/api/tournaments/${encodeURIComponent(id)}/start`, {
    method: 'POST',
  });
}

export function BracketReviewPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const query = useQuery({
    queryKey: ['tournament', id],
    queryFn: () => fetchTournament(id!),
    enabled: Boolean(id),
  });
  const state = query.data;
  const [stipulations, setStipulations] = useState<Record<string, string>>({});

  useEffect(() => {
    setStipulations({ ...(query.data?.setup?.roundStipulations ?? {}) });
  }, [query.data?.setup?.roundStipulations]);

  const rebuildMutation = useMutation({
    mutationFn: () => rebuildBracket(id!, query.data?.setup?.formatText ?? ''),
    onSuccess: () => query.refetch(),
  });

  const stipulationsMutation = useMutation({
    mutationFn: () => saveStipulations(id!, stipulations),
    onSuccess: () => query.refetch(),
  });

  const startMutation = useMutation({
    mutationFn: () =>
      startTournament(
        id!,
        stipulations,
        state?.setup?.roundStipulations ?? {},
        state?.status === 'Ready',
      ),
    onSuccess: () => navigate(`/tournaments/${encodeURIComponent(id!)}/live`),
  });

  const rounds = state?.chart?.rounds ?? [];
  const isEditable = state?.status === 'Drafting' || state?.status === 'BracketReady' || state?.status === 'Ready';
  const mutationError = rebuildMutation.error ?? stipulationsMutation.error ?? startMutation.error;

  const updateStipulation = (round: string, value: string) => {
    setStipulations((current) => ({ ...current, [round]: value }));
  };

  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <div className="flex flex-col gap-3 md:flex-row md:items-end md:justify-between">
        <div>
          <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Bracket</p>
          <h2 className="mt-4 text-3xl font-black tracking-tight text-white">
            {state?.setup?.topic ?? 'Tournament'} bracket
          </h2>
        </div>
        {id && (
          <div className="rounded-full border border-slate-700 bg-slate-900/70 px-3 py-1.5 text-xs uppercase tracking-[0.24em] text-slate-300">
            {id}
          </div>
        )}
      </div>

      {query.isLoading && (
        <div className="mt-8 animate-pulse space-y-4" aria-label="Loading tournament bracket">
          <div className="h-20 rounded-2xl bg-slate-900/70" />
          <div className="h-48 rounded-2xl bg-slate-900/70" />
        </div>
      )}
      {query.isError && (
        <div className="mt-8 rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100" role="alert">
          <p>{query.error instanceof Error ? query.error.message : 'Tournament could not be loaded.'}</p>
          <button
            type="button"
            onClick={() => query.refetch()}
            className="mt-4 rounded-xl border border-rose-300/40 px-4 py-2 text-sm font-medium transition hover:bg-rose-500/20"
          >
            Retry
          </button>
        </div>
      )}
      {mutationError && (
        <div className="mt-8 rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100" role="alert">
          {mutationError instanceof Error ? mutationError.message : 'Tournament update failed.'}
        </div>
      )}

      {state && (
        <>
          {state.chart?.summary && (
            <div className="mt-8 rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
              <p className="text-sm uppercase tracking-[0.24em] text-slate-400">Tournament summary</p>
              <p className="mt-3 text-lg text-slate-100">{state.chart.summary}</p>
            </div>
          )}

          <div className="mt-8 grid gap-4 lg:grid-cols-3">
            {rounds.map((round) => (
              <div key={round.round} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
                <h3 className="text-lg font-semibold text-white">
                  Round {round.round ?? '—'}
                </h3>
                {round.stipulation && <p className="mt-2 text-sm text-slate-300">{round.stipulation}</p>}
                <div className="mt-4 space-y-3">
                  {(round.matches ?? []).map((match, matchIndex) => {
                    const matchCard = (
                      <>
                        <div className="text-xs uppercase tracking-[0.18em] text-slate-400">{match.id ?? 'Match'}</div>
                        <div className="mt-2 text-sm text-white">
                          {match.a ?? 'TBD'} vs {match.b ?? 'TBD'}
                        </div>
                        <div className="mt-2 text-[10px] uppercase tracking-[0.2em] text-slate-400">
                          {match.status ?? 'pending'}
                        </div>
                        {match.winner && <div className="mt-2 text-sm text-emerald-200">Winner: {match.winner}</div>}
                      </>
                    );

                    return match.id ? (
                      <Link
                        key={match.id}
                        to={`/tournaments/${encodeURIComponent(id ?? '')}/matches/${encodeURIComponent(match.id)}`}
                        className="block rounded-xl border border-slate-700 bg-slate-950/70 p-3 text-sm transition hover:border-sky-500/50"
                      >
                        {matchCard}
                      </Link>
                    ) : (
                      <div key={`${round.round}-${matchIndex}`} className="rounded-xl border border-slate-700 bg-slate-950/70 p-3 text-sm">
                        {matchCard}
                      </div>
                    );
                  })}
                </div>
              </div>
            ))}
            {rounds.length === 0 && (
              <p className="rounded-xl border border-slate-800 bg-slate-900/70 p-4 text-slate-300">
                No bracket rounds are available yet.
              </p>
            )}
          </div>

          {state.chart?.standings && state.chart.standings.length > 0 && (
            <div className="mt-8 rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
              <h3 className="text-xl font-semibold text-white">Standings</h3>
              <div className="mt-4 space-y-2">
                {state.chart.standings.map((standing) => (
                  <div key={standing.player} className="flex justify-between gap-4 text-sm text-slate-200">
                    <span>{standing.rank ?? '—'}. {standing.player ?? 'Player'}</span>
                    <span>{standing.wins ?? 0} wins · {standing.totalScore ?? 0} points</span>
                  </div>
                ))}
              </div>
            </div>
          )}

          {state.chart?.champion && (
            <div className="mt-8 rounded-2xl border border-amber-500/30 bg-amber-500/10 p-5">
              <p className="text-xs uppercase tracking-[0.24em] text-amber-200">Champion</p>
              <p className="mt-2 text-2xl font-black text-white">{state.chart.champion}</p>
            </div>
          )}

          {isEditable && (
            <>
              <div className="mt-8 rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
                <div className="flex items-center justify-between gap-3">
                  <h3 className="text-xl font-semibold text-white">Round stipulations</h3>
                  <button
                    type="button"
                    onClick={() => rebuildMutation.mutate()}
                    disabled={rebuildMutation.isPending}
                    className="rounded-xl border border-sky-500/30 bg-sky-500/10 px-3 py-2 text-sm font-medium text-sky-100 transition hover:bg-sky-500/20 disabled:cursor-not-allowed disabled:opacity-60"
                  >
                    {rebuildMutation.isPending ? 'Rebuilding…' : 'Rebuild bracket'}
                  </button>
                </div>
                {Object.entries(stipulations).map(([round, value]) => (
                  <label key={round} className="mt-4 block text-sm text-slate-300">
                    <span className="mb-1 block">Round {round}</span>
                    <input
                      value={value}
                      onChange={(event) => updateStipulation(round, event.target.value)}
                      className="w-full rounded-xl border border-slate-700 bg-slate-950/70 px-3 py-2 text-white outline-none transition focus:border-sky-400"
                      placeholder="Optional stipulation"
                    />
                  </label>
                ))}
              </div>

              <div className="mt-8 flex flex-wrap gap-3">
                <button
                  type="button"
                  onClick={() => startMutation.mutate()}
                  disabled={startMutation.isPending || stipulationsMutation.isPending}
                  className="rounded-xl bg-sky-500 px-5 py-3 font-medium text-slate-950 transition hover:bg-sky-400 disabled:cursor-not-allowed disabled:opacity-60"
                >
                  {startMutation.isPending ? 'Starting…' : 'Start tournament'}
                </button>
                <button
                  type="button"
                  onClick={() => stipulationsMutation.mutate()}
                  disabled={stipulationsMutation.isPending || startMutation.isPending}
                  className="rounded-xl border border-slate-700 bg-slate-900/60 px-5 py-3 font-medium text-slate-200 transition hover:border-slate-500 hover:text-white disabled:cursor-not-allowed disabled:opacity-60"
                >
                  {stipulationsMutation.isPending ? 'Saving…' : 'Save stipulations'}
                </button>
              </div>
            </>
          )}
        </>
      )}
    </section>
  );
}
