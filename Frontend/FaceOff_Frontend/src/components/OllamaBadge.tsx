import { useEffect, useState } from 'react';
import type { HealthResponse } from '../api';
import { fetchHealth } from '../api/health';

export function OllamaBadge() {
  const [health, setHealth] = useState<HealthResponse | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;

    const load = async () => {
      try {
        const next = await fetchHealth();
        if (active) {
          setHealth(next);
          setError(null);
        }
      } catch (caught) {
        if (active) {
          setError(caught instanceof Error ? caught.message : 'Ollama check failed');
          setHealth(null);
        }
      }
    };

    load();
    const interval = window.setInterval(load, 30_000);

    return () => {
      active = false;
      window.clearInterval(interval);
    };
  }, []);

  const availableModels = health?.availableModels ?? [];
  const isHealthy = Boolean(health?.ollamaRunning && availableModels.length > 0);

  return (
    <div
      className={`inline-flex items-center gap-2 rounded-full border px-3 py-1.5 text-xs font-medium ${
        isHealthy
          ? 'border-emerald-500/40 bg-emerald-500/10 text-emerald-200'
          : 'border-rose-500/40 bg-rose-500/10 text-rose-200'
      }`}
      aria-live="polite"
    >
      <span className={`h-2.5 w-2.5 rounded-full ${isHealthy ? 'bg-emerald-400' : 'bg-rose-400'}`} />
      <span>{isHealthy ? 'Ollama online' : 'Ollama offline'}</span>
      {health && <span className="text-[10px] uppercase tracking-[0.2em] text-slate-300">{availableModels.length} models</span>}
      {error && <span className="text-[10px] text-rose-100">{error}</span>}
    </div>
  );
}
