import { useEffect, useMemo, useRef, useState } from 'react';
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { apiRequest } from '../api/client';
import type { components } from '../api/generated';

type TournamentStatus = components['schemas']['TournamentStatus'];
type TournamentState = components['schemas']['TournamentState'];
type TournamentChart = components['schemas']['TournamentChart'];
type JudgeScores = NonNullable<components['schemas']['JudgeMatchScores']['scores']>;

type LiveEventName =
  | 'StatusChanged'
  | 'StepStarted'
  | 'TextDelta'
  | 'StepRetrying'
  | 'StepCompleted'
  | 'MatchCompleted'
  | 'BracketUpdated'
  | 'TournamentCompleted'
  | 'ErrorRaised';

type MatchResult = {
  winner?: string | null;
  aggregates?: Record<string, number>;
  tieVoteUsed?: boolean;
  scores?: JudgeScores;
};

type HostStatement = {
  key: string;
  matchId?: string;
  stepId: string;
  label?: string;
  text: string;
};

type LiveEventRecord = {
  type: LiveEventName;
  payload: unknown;
  receivedAt: string;
};

type StepBuffer = Record<string, string>;

type StepState = {
  matchId?: string | null;
  stepId?: string;
  label?: string;
  actor?: string;
  actorRole?: 'host' | 'judge' | 'player' | 'system';
  attempt?: number;
};

type PendingStepError = {
  payload: Record<string, unknown>;
  message: string;
  matchId?: string;
  stepId?: string;
};

function isSameStep(error: PendingStepError, payload: Record<string, unknown>) {
  const matchId = payload.matchId as string | undefined;
  const stepId = payload.stepId as string | undefined;
  const hasSharedIdentifier = Boolean((error.matchId && matchId) || (error.stepId && stepId));
  const matchIdMatches = !error.matchId || !matchId || error.matchId === matchId;
  const stepIdMatches = !error.stepId || !stepId || error.stepId === stepId;
  return hasSharedIdentifier && matchIdMatches && stepIdMatches;
}

function mergeTournamentChart(
  current: TournamentChart | undefined,
  incoming: TournamentChart | undefined,
): TournamentChart | undefined {
  if (!incoming) return current;
  if (!current) return incoming;

  const incomingHasMatches = incoming.rounds?.some((round) => (round.matches?.length ?? 0) > 0) ?? false;
  const previousMatches = new Map(
    (current.rounds ?? []).flatMap((round) => (round.matches ?? []).map((match) => [match.id, match] as const)),
  );
  return {
    ...current,
    ...incoming,
    champion: incoming.champion ?? current.champion,
    rounds: incomingHasMatches
      ? incoming.rounds?.map((round) => ({
        ...round,
        matches: round.matches?.map((match) => {
          const previous = match.id ? previousMatches.get(match.id) : undefined;
          return previous?.status === 'done' && match.status !== 'done'
            ? {
              ...previous,
              ...match,
              status: 'done' as const,
              winner: match.winner ?? previous.winner,
              aggregates: match.aggregates ?? previous.aggregates,
            }
            : { ...previous, ...match };
        }),
      }))
      : current.rounds,
  };
}

export function useTournamentLive(tournamentId: string | undefined) {
  const [state, setState] = useState<TournamentState | null>(null);
  const [eventLog, setEventLog] = useState<LiveEventRecord[]>([]);
  const [isConnected, setIsConnected] = useState(false);
  const [currentMatchId, setCurrentMatchId] = useState<string | null>(null);
  const [stepText, setStepText] = useState<StepBuffer>({});
  const [judgeResults, setJudgeResults] = useState<Record<string, Record<string, MatchResult>>>({});
  const [matchResults, setMatchResults] = useState<Record<string, MatchResult>>({});
  const [firstPlayersByMatchId, setFirstPlayersByMatchId] = useState<Record<string, string>>({});
  const [hostStatements, setHostStatements] = useState<HostStatement[]>([]);
  const [currentStep, setCurrentStep] = useState<StepState | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [retryNotice, setRetryNotice] = useState<string | null>(null);
  const pendingStepError = useRef<PendingStepError | null>(null);

  const currentMatch = useMemo(
    () => state?.chart?.rounds?.flatMap((round) => round.matches ?? []).find((match) => match.id === currentMatchId) ?? state?.chart?.rounds?.[0]?.matches?.[0],
    [currentMatchId, state],
  );

  useEffect(() => {
    if (!tournamentId) return;

    let isMounted = true;
    pendingStepError.current = null;
    setFirstPlayersByMatchId({});
    const hubUrl = (import.meta.env.VITE_SIGNALR_HUB as string | undefined) ?? '/hubs/tournament';
    const connection = new HubConnectionBuilder()
      .withUrl(hubUrl, { withCredentials: true })
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .configureLogging(LogLevel.None)
      .build();

    const recordEvent = (type: LiveEventName, payload: unknown) => {
      if (!isMounted) return;
      setEventLog((current) => [{ type, payload, receivedAt: new Date().toISOString() }, ...current].slice(0, 40));
    };

    const showPendingStepError = () => {
      const pending = pendingStepError.current;
      if (!pending) return;
      pendingStepError.current = null;
      recordEvent('ErrorRaised', pending.payload);
      setErrorMessage(pending.message);
    };

    const hydrateState = async () => {
      try {
        const nextState = await apiRequest<TournamentState>(`/api/tournaments/${tournamentId}`);
        if (!isMounted) return;
        setState((current) => ({
          ...nextState,
          chart: mergeTournamentChart(current?.chart, nextState.chart),
        }));
        const matches = nextState.chart?.rounds?.flatMap((round) => round.matches ?? []) ?? [];
        const nextMatchId = matches.find((match) => match.status === 'running')?.id
          ?? matches[0]?.id;
        if (nextMatchId) setCurrentMatchId(nextMatchId);
        setErrorMessage(null);
      } catch (error) {
        if (!isMounted) return;
        setErrorMessage(error instanceof Error ? error.message : 'Tournament state could not be loaded.');
      }
    };

    const boot = async () => {
      await hydrateState();
      try {
        await connection.start();
        if (!isMounted) return;
        setIsConnected(true);
        await connection.invoke('JoinTournament', tournamentId);
        recordEvent('StatusChanged', { tournamentId, status: 'Connected' });
      } catch {
        if (!isMounted) return;
        setIsConnected(false);
        setErrorMessage((current) => current ?? 'Live updates could not be connected.');
      }
    };

    connection.on('StatusChanged', (payload: { status?: TournamentStatus }) => {
      recordEvent('StatusChanged', payload);
      if (payload.status === 'PausedError') showPendingStepError();
      setState((current) => current ? { ...current, status: payload.status ?? current.status } : current);
    });
    connection.on('StepStarted', (payload: Record<string, unknown>) => {
      recordEvent('StepStarted', payload);
      const pending = pendingStepError.current;
      if (pending) {
        if (isSameStep(pending, payload)) {
          pendingStepError.current = null;
        } else {
          showPendingStepError();
        }
      }
      setRetryNotice(null);
      const nextStep = {
        matchId: payload.matchId as string | null,
        stepId: payload.stepId as string | undefined,
        label: payload.label as string | undefined,
        actor: payload.actor as string | undefined,
        actorRole: payload.actorRole as StepState['actorRole'],
        attempt: payload.attempt as number | undefined,
      };
      setCurrentStep(nextStep);
      if (payload.matchId) {
        const matchId = payload.matchId as string;
        setCurrentMatchId(matchId);
        if (nextStep.stepId === 'ENTRY_P1' && nextStep.actor) {
          setFirstPlayersByMatchId((current) => ({ ...current, [matchId]: nextStep.actor! }));
        }
      }
      if (payload.actorRole === 'host' && nextStep.stepId) {
        const matchId = payload.matchId as string | undefined;
        const key = `${matchId ?? 'tournament'}:${nextStep.stepId}`;
        setHostStatements((current) => current.some((statement) => statement.key === key)
          ? current
          : [...current, {
            key,
            matchId,
            stepId: nextStep.stepId!,
            label: nextStep.label,
            text: '',
          }]);
      }
    });
    connection.on('TextDelta', (payload: Record<string, unknown>) => {
      recordEvent('TextDelta', payload);
      const matchId = payload.matchId as string | undefined;
      const stepId = (payload.stepId as string | undefined) ?? 'text';
      const textChunk = (payload.text as string | undefined) ?? '';
      const key = `${matchId ?? 'tournament'}:${stepId}`;
      setStepText((current) => ({
        ...current,
        [key]: `${current[key] ?? ''}${textChunk}`,
      }));
      setHostStatements((current) => current.map((statement) => statement.key === key
        ? { ...statement, text: `${statement.text}${textChunk}` }
        : statement));
    });
    connection.on('StepRetrying', (payload: Record<string, unknown>) => {
      const matchId = payload.matchId as string | undefined;
      const stepId = (payload.stepId as string | undefined) ?? 'text';
      const key = `${matchId ?? 'tournament'}:${stepId}`;
      const pending = pendingStepError.current;
      if (pending && isSameStep(pending, payload)) pendingStepError.current = null;
      setStepText((current) => ({ ...current, [key]: '' }));
      setHostStatements((current) => current.map((statement) => statement.key === key
        ? { ...statement, text: '' }
        : statement));
      setRetryNotice(`Retrying ${payload.stepId ?? 'step'}${payload.attempt ? ` (attempt ${payload.attempt})` : ''}.`);
    });
    connection.on('StepCompleted', (payload: Record<string, unknown>) => {
      recordEvent('StepCompleted', payload);
      const pending = pendingStepError.current;
      if (pending && isSameStep(pending, payload)) pendingStepError.current = null;
      setRetryNotice(null);
      const actor = payload.actor as string | undefined;
      const matchId = payload.matchId as string | undefined;
      const result = payload.result as Record<string, unknown> | undefined;
      const nextResult: MatchResult = {
        winner: (result?.winner as string | undefined) ?? undefined,
        aggregates: (result?.aggregates as Record<string, number> | undefined) ?? undefined,
        tieVoteUsed: (result?.tieVoteUsed as boolean | undefined) ?? undefined,
        scores: (result?.scores as JudgeScores | undefined) ?? undefined,
      };
      if (actor && matchId && nextResult.scores) {
        setJudgeResults((current) => ({
          ...current,
          [matchId]: { ...current[matchId], [actor]: nextResult },
        }));
      }
      if (payload.stepId) {
        const key = `${matchId ?? currentMatchId ?? 'unknown'}:${payload.stepId}`;
        setStepText((current) => ({ ...current, [key]: current[key] ?? '' }));
      }
    });
    connection.on('MatchCompleted', (payload: Record<string, unknown>) => {
      recordEvent('MatchCompleted', payload);
      const nextResult: MatchResult = {
        winner: (payload.winner as string | null | undefined) ?? null,
        aggregates: (payload.aggregates as Record<string, number> | undefined) ?? {},
        tieVoteUsed: (payload.tieVoteUsed as boolean | undefined) ?? false,
      };
      const matchId = payload.matchId as string | undefined;
      if (matchId) {
        setMatchResults((current) => ({ ...current, [matchId]: nextResult }));
        setCurrentMatchId(matchId);
      }
    });
    connection.on('BracketUpdated', (payload: TournamentChart) => {
      recordEvent('BracketUpdated', payload);
      setState((current) => current
        ? { ...current, chart: mergeTournamentChart(current.chart, payload) }
        : current);
    });
    connection.on('TournamentCompleted', (payload: { champion?: string | null }) => {
      recordEvent('TournamentCompleted', payload);
      setState((current) => current
        ? {
          ...current,
          status: 'Completed',
          chart: current.chart
            ? {
              ...current.chart,
              champion: payload.champion ?? current.chart.champion,
              status: 'Completed',
            }
            : current.chart,
        }
        : current);
    });
    connection.on('ErrorRaised', (payload: Record<string, unknown>) => {
      const message = (payload.message as string | undefined) ?? 'Tournament error';
      if (payload.recoverable === true) {
        const pending = pendingStepError.current;
        if (pending && !isSameStep(pending, payload)) showPendingStepError();
        pendingStepError.current = {
          payload,
          message,
          matchId: payload.matchId as string | undefined,
          stepId: payload.stepId as string | undefined,
        };
        return;
      }
      recordEvent('ErrorRaised', payload);
      setErrorMessage(message);
    });
    connection.onreconnected(async () => {
      setIsConnected(true);
      await hydrateState();
      await connection.invoke('JoinTournament', tournamentId);
    });
    connection.onclose(() => setIsConnected(false));

    boot();

    return () => {
      isMounted = false;
      connection.stop().catch(() => undefined);
    };
  }, [tournamentId]);

  return {
    state,
    eventLog,
    isConnected,
    currentMatchId,
    currentMatch,
    stepText,
    judgeResults,
    matchResults,
    firstPlayersByMatchId,
    hostStatements,
    currentStep,
    errorMessage,
    retryNotice,
  };
}

export type { TournamentState, LiveEventRecord, TournamentStatus, LiveEventName, HostStatement, MatchResult };
