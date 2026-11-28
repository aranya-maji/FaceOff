import type { components } from './generated';

export type ApiFieldError = {
  field?: string;
  message: string;
};

export type ApiProblemDetails = {
  title?: string;
  detail?: string;
  errors?: ApiFieldError[];
};

export type Topic = components['schemas']['Topic'];
export type Judge = components['schemas']['Judge'];
export type Player = components['schemas']['Player'];
export type CreateJudgeRequest = components['schemas']['CreateJudgeRequest'];
export type CreatePlayerRequest = components['schemas']['CreatePlayerRequest'];
export type TournamentSetup = components['schemas']['TournamentSetup'];

export async function apiRequest<T>(path: string, init: RequestInit = {}): Promise<T> {
  const baseUrl = import.meta.env.VITE_API_URL ?? '';
  const finalUrl = path.startsWith('http') ? path : `${baseUrl}${path}`;

  const response = await fetch(finalUrl, {
    ...init,
    headers: {
      'Content-Type': 'application/json',
      ...(init.headers ?? {}),
    },
    credentials: 'include',
  });

  if (!response.ok) {
    let payload: ApiProblemDetails | null = null;

    try {
      payload = (await response.json()) as ApiProblemDetails;
    } catch {
      payload = null;
    }

    const messages = payload?.errors
      ?.map((error) => (error.field ? `${error.field}: ${error.message}` : error.message))
      .join('; ');

    throw new Error(messages || payload?.detail || payload?.title || `Request failed (${response.status})`);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  if (!text) return undefined as T;
  return JSON.parse(text) as T;
}
