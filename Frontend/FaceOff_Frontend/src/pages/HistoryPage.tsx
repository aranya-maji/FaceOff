import { Link } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { apiRequest } from '../api/client';
import type { components } from '../api/generated';

type TournamentHistoryItem = components['schemas']['TournamentHistoryItem'];

async function fetchHistory(): Promise<TournamentHistoryItem[]> {
  return apiRequest<TournamentHistoryItem[]>('/api/tournaments');
}

function getTournamentPath(tournament: TournamentHistoryItem) {
  const status = tournament.status;
  const view = status === 'Running' || status === 'Paused' || status === 'PausedError'
    ? 'live'
    : 'bracket';
  return `/tournaments/${encodeURIComponent(tournament.id ?? '')}/${view}`;
}

export function HistoryPage() {
  const query = useQuery({
    queryKey: ['tournaments'],
    queryFn: fetchHistory,
  });

  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <p className="text-sm uppercase tracking-[0.28em] text-sky-400">History</p>
      <h2 className="mt-4 text-3xl font-black tracking-tight text-white">Tournament archive</h2>

      <div className="mt-8 space-y-4">
        {query.isLoading && (
          <div className="space-y-4" aria-label="Loading tournaments">
            {[0, 1, 2].map((item) => (
              <div key={item} className="animate-pulse rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
                <div className="h-4 w-1/3 rounded bg-slate-700" />
                <div className="mt-4 h-6 w-1/2 rounded bg-slate-800" />
                <div className="mt-4 h-4 w-1/4 rounded bg-slate-800" />
              </div>
            ))}
          </div>
        )}

        {query.isError && (
          <div className="rounded-2xl border border-rose-500/40 bg-rose-500/10 p-5 text-rose-100" role="alert">
            <p>{query.error instanceof Error ? query.error.message : 'Tournament history could not be loaded.'}</p>
            <button
              type="button"
              onClick={() => query.refetch()}
              className="mt-4 rounded-xl border border-rose-300/40 px-4 py-2 text-sm font-medium transition hover:bg-rose-500/20"
            >
              Retry
            </button>
          </div>
        )}

        {query.data?.length === 0 && (
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-8 text-center">
            <h3 className="text-xl font-semibold text-white">No tournaments yet</h3>
            <p className="mt-2 text-sm text-slate-300">Start a tournament to see it here.</p>
            <Link
              to="/setup"
              className="mt-5 inline-flex rounded-xl bg-sky-500 px-5 py-3 font-medium text-slate-950 transition hover:bg-sky-400"
            >
              Start a tournament
            </Link>
          </div>
        )}

        {query.data?.map((tournament, index) => {
          const content = (
            <div className="flex flex-col gap-3 md:flex-row md:items-center md:justify-between">
              <div>
                <p className="text-sm uppercase tracking-[0.2em] text-slate-400">{tournament.topic ?? 'Tournament'}</p>
                {tournament.createdAt && (
                  <p className="mt-2 text-sm text-slate-300">
                    {new Date(tournament.createdAt).toLocaleString()}
                  </p>
                )}
              </div>
              <div className="flex flex-wrap items-center gap-3 text-sm text-slate-300">
                <span className="rounded-full border border-slate-700 bg-slate-950/70 px-3 py-1">
                  {tournament.status ?? 'Unknown'}
                </span>
                {tournament.champion && <span>Champion: {tournament.champion}</span>}
              </div>
            </div>
          );
          const className = 'block rounded-2xl border border-slate-800 bg-slate-900/70 p-5 transition hover:border-sky-500/50 hover:bg-slate-900';

          return tournament.id ? (
            <Link key={tournament.id} to={getTournamentPath(tournament)} className={className}>
              {content}
            </Link>
          ) : (
            <article key={`tournament-${index}`} className={className}>
              {content}
            </article>
          );
        })}
      </div>
    </section>
  );
}
