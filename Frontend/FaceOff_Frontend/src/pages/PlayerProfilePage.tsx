import { useParams } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { apiRequest, type Player } from '../api/client';

async function fetchPlayerProfile(name: string): Promise<Player> {
  return apiRequest<Player>(`/api/players/${encodeURIComponent(name)}`);
}

export function PlayerProfilePage() {
  const { name } = useParams();
  const query = useQuery({
    queryKey: ['player-profile', name],
    queryFn: () => fetchPlayerProfile(name!),
    enabled: Boolean(name),
  });
  const data = query.data;

  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Player profile</p>
      <h2 className="mt-4 text-3xl font-black tracking-tight text-white">{data?.name ?? name}</h2>

      {query.isLoading && <div className="mt-8 animate-pulse rounded-xl bg-slate-900/70 p-8" aria-label="Loading player profile" />}
      {query.isError && (
        <div className="mt-8 rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100" role="alert">
          <p>{query.error instanceof Error ? query.error.message : 'Player profile could not be loaded.'}</p>
          <button
            type="button"
            onClick={() => query.refetch()}
            className="mt-4 rounded-xl border border-rose-300/40 px-4 py-2 text-sm font-medium transition hover:bg-rose-500/20"
          >
            Retry
          </button>
        </div>
      )}

      {data && (
        <div className="mt-8 grid gap-6 lg:grid-cols-[1fr_1fr]">
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
            <p className="text-xs uppercase tracking-[0.2em] text-slate-400">Biography</p>
            <p className="mt-3 text-sm text-slate-200"><span className="font-medium text-white">Persona:</span> {data.persona ?? '—'}</p>
            <p className="mt-3 text-sm text-slate-200"><span className="font-medium text-white">Taste:</span> {data.taste ?? '—'}</p>
            <div className="mt-4 flex flex-wrap gap-2">
              {(data.strongTopics ?? []).map((topic) => (
                <span key={topic} className="rounded-full border border-violet-500/30 bg-violet-500/10 px-2 py-1 text-[10px] uppercase tracking-[0.2em] text-violet-200">{topic}</span>
              ))}
            </div>
          </div>

          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
            <p className="text-xs uppercase tracking-[0.2em] text-slate-400">Topic stats</p>
            <div className="mt-4 space-y-3">
              {Object.entries(data.topicStats ?? {}).map(([topic, stats]) => (
                <div key={topic} className="rounded-xl border border-slate-700 bg-slate-950/70 p-3">
                  <div className="text-sm font-semibold text-white">{topic}</div>
                  <div className="mt-2 space-y-2 text-xs text-slate-300">
                    {stats.map((item, index) => (
                      <div key={`${topic}-${index}`} className="flex items-center justify-between gap-3">
                        <span>{item.opponent ?? 'Opponent'} · R{item.round ?? 0}</span>
                        <span>{item.score ?? 0} · {item.won ? 'Won' : 'Lost'}</span>
                      </div>
                    ))}
                  </div>
                </div>
              ))}
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
