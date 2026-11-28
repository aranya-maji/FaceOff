import { useParams } from 'react-router-dom';
import { useQueries } from '@tanstack/react-query';
import { apiRequest } from '../api/client';
import type { components } from '../api/generated';
import { useTournamentLive } from '../realtime/useTournamentLive';

type MatchDetails = components['schemas']['TournamentMatchDetails'];

export function LivePage() {
  const { id } = useParams();
  const { state, eventLog, isConnected, currentMatchId, currentMatch, stepText, judgeResults, matchResults, firstPlayersByMatchId, hostStatements, currentStep, errorMessage, retryNotice } = useTournamentLive(id);

  const rounds = state?.chart?.rounds ?? [];
  const judgeList = state?.setup?.judges?.map((judge) => judge.name).filter((name): name is string => Boolean(name)) ?? [];
  const currentRound = rounds.find((round) => round.matches?.some((match) => match.id === currentMatchId))?.round;
  const winnersByMatchId = Object.fromEntries(
    rounds.flatMap((round) => round.matches ?? [])
      .filter((match) => match.id)
      .map((match) => [match.id!, matchResults[match.id!]?.winner ?? match.winner]),
  );
  const resolvePlayer = (player: string | null | undefined) => {
    if (!player?.startsWith('WINNER:')) return player ?? 'TBD';
    return winnersByMatchId[player.slice('WINNER:'.length)] ?? player;
  };
  const isRoundComplete = (round: number | undefined) => {
    const roundMatches = rounds.find((entry) => entry.round === round)?.matches ?? [];
    return roundMatches.length > 0 && roundMatches.every((match) =>
      match.status === 'done'
      || Boolean(match.winner)
      || Boolean(match.id && matchResults[match.id]?.winner),
    );
  };
  const displayMatchStatus = (match: components['schemas']['BracketMatch'], round: number | undefined) => {
    const roundIsOver = state?.status === 'Completed'
      || (currentRound !== undefined && round !== undefined && round < currentRound)
      || isRoundComplete(round);
    return match.status === 'pending' && roundIsOver ? 'done' : match.status ?? 'pending';
  };
  const visibleMatches = rounds.flatMap((round) =>
    (round.matches ?? [])
      .filter((match) => match.id && (state?.status === 'Completed' || (
        match.status !== 'pending'
        || match.id === currentMatchId
        || Object.keys(stepText).some((key) => key.startsWith(`${match.id}:`))
      )))
      .map((match) => ({ ...match, round: round.round })),
  );
  const completedMatchIds = visibleMatches
    .filter((match) => match.status === 'done' || matchResults[match.id!])
    .map((match) => match.id!);
  const matchDetailQueries = useQueries({
    queries: completedMatchIds.map((matchId) => ({
      queryKey: ['tournament-match', id, matchId],
      queryFn: () =>
        apiRequest<MatchDetails>(
          `/api/tournaments/${encodeURIComponent(id!)}/matches/${encodeURIComponent(matchId)}`,
        ),
      enabled: Boolean(id),
    })),
  });
  const matchDetails = Object.fromEntries(
    completedMatchIds.flatMap((matchId, index) => {
      const details = matchDetailQueries[index]?.data;
      return details ? [[matchId, details]] : [];
    }),
  );

  return (
    <section className="space-y-8 rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-slate-950/30">
      <div className="flex flex-col gap-3 md:flex-row md:items-end md:justify-between">
        <div>
          <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Live tournament</p>
          <h2 className="mt-4 text-3xl font-black tracking-tight text-white">{state?.setup?.topic ?? 'Tournament'} arena</h2>
        </div>
        <div className="flex items-center gap-3">
          <span className={`rounded-full px-3 py-1 text-xs uppercase tracking-[0.2em] ${isConnected ? 'border border-emerald-500/40 bg-emerald-500/10 text-emerald-200' : 'border border-rose-500/40 bg-rose-500/10 text-rose-100'}`}>
            {isConnected ? 'Connected' : 'Offline'}
          </span>
          <span className="rounded-full border border-slate-700 bg-slate-900/70 px-3 py-1 text-xs uppercase tracking-[0.2em] text-slate-300">
            {state?.status ?? 'Loading'}
          </span>
        </div>
      </div>

      <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
        <p className="text-xs uppercase tracking-[0.24em] text-slate-400">Status line</p>
        <p className="mt-2 text-lg text-slate-100">
          Round {currentRound ?? '—'} · Match {currentMatchId ?? '—'} · {currentStep?.label ?? 'Waiting for live activity'}
        </p>
      </div>

      {errorMessage && (
        <div className="rounded-2xl border border-rose-500/40 bg-rose-500/10 p-4 text-rose-100">
          {errorMessage}
        </div>
      )}
      {retryNotice && (
        <div className="rounded-2xl border border-sky-500/30 bg-sky-500/10 p-3 text-sm text-sky-100" role="status">
          {retryNotice}
        </div>
      )}

      <div className="grid gap-4 xl:grid-cols-[1.2fr_0.8fr]">
        <div className="space-y-4">
          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <p className="text-xs uppercase tracking-[0.24em] text-slate-400">Bracket strip</p>
            <div className="mt-4 flex flex-wrap gap-3">
              {rounds.flatMap((round) => (round.matches ?? []).map((match) => ({ ...match, round: round.round }))).map((match) => (
                <div key={match.id} className={`min-w-[150px] rounded-xl border p-3 ${match.id === currentMatchId ? 'border-sky-400 bg-sky-500/10' : 'border-slate-700 bg-slate-950/70'}`}>
                  <div className="text-xs uppercase tracking-[0.18em] text-slate-400">{match.id}</div>
                  <div className="mt-2 text-sm text-white">{resolvePlayer(match.a)} vs {resolvePlayer(match.b)}</div>
                  <div className="mt-2 text-[10px] uppercase tracking-[0.2em] text-slate-400">{displayMatchStatus(match, match.round)}</div>
                </div>
              ))}
            </div>
          </div>

          <div className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
            <p className="text-xs uppercase tracking-[0.24em] text-slate-400">Host statements</p>
            <div className="mt-4 space-y-3">
              {hostStatements.length === 0 && (
                <p className="rounded-xl border border-sky-500/30 bg-sky-500/10 p-3 text-slate-200">
                  Host statements will appear here as they are delivered.
                </p>
              )}
              {hostStatements.map((statement, index) => (
                <article key={statement.key} className="rounded-xl border border-sky-500/30 bg-sky-500/10 p-3 text-slate-100">
                  <p className="mb-2 text-[10px] uppercase tracking-[0.2em] text-sky-200">
                    {statement.matchId && `${statement.matchId} · `}
                    {statement.label ?? (statement.stepId.toLowerCase().includes('champion')
                      ? 'Champion Narration'
                      : statement.stepId.replaceAll('_', ' '))}
                    {' · Statement '}{index + 1}
                  </p>
                  {statement.text || 'The host is speaking…'}
                </article>
              ))}
            </div>
          </div>

          <div className="space-y-5">
            <h3 className="text-xl font-semibold text-white">Match performances and judging</h3>
            {visibleMatches.map((match) => {
              const matchId = match.id!;
              const result = matchResults[matchId];
              const matchJudgeResults = judgeResults[matchId] ?? {};
              const details = matchDetails[matchId];
              const players = [
                { name: resolvePlayer(details?.playerA ?? match.a), entry: details?.entryA },
                { name: resolvePlayer(details?.playerB ?? match.b), entry: details?.entryB },
              ];
              const firstPlayer = resolvePlayer(
                firstPlayersByMatchId[matchId] ?? match.firstPlayer ?? details?.firstPlayer ?? match.a,
              );
              const firstPlayerIndex = players.findIndex((player) => player.name === firstPlayer);
              const playersInOrder = firstPlayerIndex === 1 ? [players[1], players[0]] : players;

              return (
                <article key={matchId} className={`rounded-2xl border p-5 ${matchId === currentMatchId ? 'border-sky-500/50 bg-slate-900/80' : 'border-slate-800 bg-slate-900/60'}`}>
                  <div className="flex flex-wrap items-center justify-between gap-3">
                    <h4 className="text-lg font-semibold text-white">Round {match.round ?? '—'} · {matchId}</h4>
                    <span className="rounded-full border border-slate-700 bg-slate-950/70 px-3 py-1 text-xs uppercase text-slate-300">
                      {displayMatchStatus(match, match.round)}
                    </span>
                  </div>

                  <div className="mt-4 grid gap-4 md:grid-cols-2">
                    {playersInOrder.map(({ name, entry }, turnIndex) => {
                      const stepId = turnIndex === 0 ? 'ENTRY_P1' : 'ENTRY_P2';
                      const isFirst = turnIndex === 0;
                      return (
                        <div key={`${matchId}-${stepId}`} className={`rounded-xl border p-4 ${isFirst ? 'border-sky-500/30 bg-sky-500/10' : 'border-violet-500/30 bg-violet-500/10'}`}>
                          <p className={`text-xs uppercase tracking-[0.2em] ${isFirst ? 'text-sky-200' : 'text-violet-200'}`}>
                            {isFirst ? 'Goes first' : 'Goes next'}
                          </p>
                          <h5 className="mt-2 text-xl font-bold text-white">{name ?? 'TBD'}</h5>
                          <p className="mt-3 whitespace-pre-wrap text-sm leading-6 text-slate-200">
                            {stepText[`${matchId}:${stepId}`] || entry || (match.status === 'running' ? 'Waiting for performance…' : 'Performance not available.')}
                          </p>
                        </div>
                      );
                    })}
                  </div>

                  <div className="mt-5">
                    <h5 className="text-sm font-semibold uppercase tracking-[0.18em] text-slate-300">Judge cards</h5>
                    <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                      {judgeList.map((judge) => {
                        const judgeResult = matchJudgeResults[judge]
                          ?? details?.judges?.find((entry) => entry.judge === judge);
                        const scores = judgeResult?.scores ? Object.entries(judgeResult.scores) : [];
                        return (
                          <div key={`${matchId}-${judge}`} className="rounded-xl border border-slate-700 bg-slate-950/70 p-3">
                            <div className="flex items-center justify-between gap-2">
                              <span className="text-sm font-medium text-white">{judge}</span>
                              <span className="text-xs text-slate-400">{judgeResult ? 'Scored' : match.status === 'running' ? 'Scoring…' : '—'}</span>
                            </div>
                            {scores.map(([player, score]) => (
                              <div key={`${matchId}-${judge}-${player}`} className="mt-3 rounded-lg border border-slate-800 p-2 text-xs text-slate-200">
                                <div className="flex justify-between gap-2">
                                  <span>{player}</span>
                                  <span>{score.score ?? '—'}</span>
                                </div>
                                {score.reason && <p className="mt-2 leading-5 text-slate-400">{score.reason}</p>}
                              </div>
                            ))}
                          </div>
                        );
                      })}
                    </div>
                  </div>

                  {(result || match.winner) && (
                    <div className="mt-5 rounded-xl border border-emerald-500/30 bg-emerald-500/10 p-4">
                      <p className="text-xs uppercase tracking-[0.2em] text-emerald-200">Match result</p>
                      <p className="mt-2 text-lg font-bold text-white">Winner: {result?.winner ?? match.winner}</p>
                      {(result?.aggregates ?? match.aggregates ?? details?.aggregates) && (
                        <p className="mt-1 text-sm text-emerald-100">
                          {Object.entries(result?.aggregates ?? match.aggregates ?? details?.aggregates ?? {}).map(([player, score]) => `${player}: ${score}`).join(' · ')}
                        </p>
                      )}
                      {result?.tieVoteUsed && <p className="mt-2 text-xs text-emerald-200">Tie vote used</p>}
                    </div>
                  )}
                </article>
              );
            })}
            {visibleMatches.length === 0 && (
              <p className="rounded-xl border border-slate-800 bg-slate-900/70 p-4 text-slate-300">
                Match cards will appear when the tournament begins.
              </p>
            )}
          </div>

          {state?.status === 'Completed' && state.chart?.champion && (
            <div className="rounded-2xl border border-amber-500/30 bg-amber-500/10 p-4">
              <p className="text-xs uppercase tracking-[0.24em] text-amber-200">Champion screen</p>
              <div className="mt-3 text-3xl font-black text-white">{state.chart.champion}</div>
              <p className="mt-2 text-sm text-amber-100">The host has closed the tournament and the final bracket is ready for review.</p>
            </div>
          )}
        </div>

        <aside className="rounded-2xl border border-slate-800 bg-slate-900/70 p-4">
          <details>
            <summary className="cursor-pointer list-none text-xs uppercase tracking-[0.24em] text-slate-400">
              Event log
            </summary>
            <div className="mt-4 space-y-3">
              {eventLog.length === 0 && <p className="text-sm text-slate-300">Waiting for live updates…</p>}
              {eventLog.map((entry, index) => (
                <div key={`${entry.type}-${index}`} className="rounded-xl border border-slate-700 bg-slate-950/70 p-3 text-xs text-slate-200">
                  <div className="font-semibold uppercase tracking-[0.2em] text-sky-200">{entry.type}</div>
                  <pre className="mt-2 overflow-x-auto whitespace-pre-wrap text-[11px] text-slate-300">{JSON.stringify(entry.payload, null, 2)}</pre>
                </div>
              ))}
            </div>
          </details>
        </aside>
      </div>
    </section>
  );
}
