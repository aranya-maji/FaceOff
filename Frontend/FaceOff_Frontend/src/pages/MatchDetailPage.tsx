import { useQuery } from '@tanstack/react-query';
import { Link, useParams } from 'react-router-dom';
import { apiRequest } from '../api/client';
import type { components } from '../api/generated';

type TournamentMatchDetails = components['schemas']['TournamentMatchDetails'];

async function fetchMatchDetail(id: string, matchId: string): Promise<TournamentMatchDetails> {
  return apiRequest<TournamentMatchDetails>(
    `/api/tournaments/${encodeURIComponent(id)}/matches/${encodeURIComponent(matchId)}`,
  );
}

export function MatchDetailPage() {
  const { id, matchId } = useParams();
  const query = useQuery({
    queryKey: ['match-detail', id, matchId],
    queryFn: () => fetchMatchDetail(id!, matchId!),
    enabled: Boolean(id && matchId),
  });
  const match = query.data;
  const players = [match?.playerA, match?.playerB].filter((player): player is string => Boolean(player));

  return (
    <section className="space-y-8 rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <div>
        <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Match detail</p>
        <h2 className="mt-4 text-3xl font-black tracking-tight text-white">
          {match?.id ?? matchId ?? 'Match'} · Read-only review
        </h2>
      </div>

      {query.isLoading && (
        <div className="animate-pulse space-y-4" aria-label="Loading match details">
          <div className="h-20 rounded-2xl bg-slate-900/70" />
          <div className="h-40 rounded-2xl bg-slate-900/70" />
        </div>
      )}
      {query.isError && (
        <div className="rounded-xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100" role="alert">
          <p>{query.error instanceof Error ? query.error.message : 'Match detail could not be loaded.'}</p>
          <button
            type="button"
            onClick={() => query.refetch()}
            className="mt-4 rounded-xl border border-rose-300/40 px-4 py-2 text-sm font-medium transition hover:bg-rose-500/20"
          >
            Retry
          </button>
        </div>
      )}

      {match && (
        <>
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
            <p className="text-xs uppercase tracking-[0.2em] text-slate-400">Host narration</p>
            <p className="mt-3 text-slate-100">{match.narration ?? 'No narration recorded.'}</p>
          </div>

          <div className="grid gap-6 lg:grid-cols-2">
            {players.map((player) => (
              <article key={player} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
                <div className="flex items-center justify-between gap-3">
                  <h3 className="text-xl font-semibold text-white">{player}</h3>
                  {match.firstPlayer && (
                    <span className="rounded-full border border-slate-700 bg-slate-950/70 px-2 py-1 text-[10px] uppercase tracking-[0.2em] text-slate-300">
                      {player === match.firstPlayer ? 'First player' : 'Second player'}
                    </span>
                  )}
                </div>
                <p className="mt-4 whitespace-pre-wrap text-sm leading-7 text-slate-200">
                  {player === match.playerA ? match.entryA : match.entryB}
                </p>
              </article>
            ))}
          </div>

          {match.aggregates && (
            <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
              <h3 className="text-lg font-semibold text-white">Aggregated scores</h3>
              <div className="mt-3 flex flex-wrap gap-4 text-sm text-slate-200">
                {Object.entries(match.aggregates).map(([player, score]) => (
                  <span key={player}>{player}: {score}</span>
                ))}
              </div>
            </div>
          )}

          <div className="space-y-4">
            {(match.judges ?? []).map((judge, index) => (
              <article key={judge.judge ?? index} className="rounded-2xl border border-slate-800 bg-slate-900/70 p-5">
                <h3 className="text-lg font-semibold text-white">{judge.judge ?? 'Judge'}</h3>
                <div className="mt-4 grid gap-3 md:grid-cols-2">
                  {Object.entries(judge.scores ?? {}).map(([player, score]) => (
                    <div key={player} className="rounded-xl border border-slate-700 bg-slate-950/70 p-3">
                      <div className="flex items-center justify-between gap-3 text-sm text-slate-200">
                        <span>{player}</span>
                        <span>{score.score ?? '—'}</span>
                      </div>
                      {score.reason && <p className="mt-2 text-sm text-slate-300">{score.reason}</p>}
                    </div>
                  ))}
                </div>
              </article>
            ))}
          </div>

          {match.tieVotes && match.tieVotes.length > 0 && (
            <div className="rounded-2xl border border-amber-500/30 bg-amber-500/10 p-5">
              <h3 className="text-lg font-semibold text-amber-100">Tie votes</h3>
              <div className="mt-3 space-y-2 text-sm text-amber-50">
                {match.tieVotes.map((vote, index) => (
                  <p key={`${vote.judge ?? 'judge'}-${index}`}>
                    {vote.judge ?? 'Judge'}: {vote.winner ?? 'No winner'}{vote.reason ? ` · ${vote.reason}` : ''}
                  </p>
                ))}
              </div>
            </div>
          )}
        </>
      )}

      {id && (
        <Link
          to={`/tournaments/${encodeURIComponent(id)}/bracket`}
          className="inline-flex rounded-xl border border-slate-700 bg-slate-900/60 px-4 py-2 text-sm font-medium text-slate-200 transition hover:border-slate-500 hover:text-white"
        >
          Back to bracket
        </Link>
      )}
    </section>
  );
}
