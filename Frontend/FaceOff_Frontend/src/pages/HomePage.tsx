import { Link } from 'react-router-dom';

const quickActions = [
  { title: 'Create tournament', description: 'Set up the topic, judges, players, and format.', to: '/setup', tone: 'sky' },
  { title: 'Tournament history', description: 'Review tournaments and resume any active match.', to: '/history', tone: 'emerald' },
] as const;

export function HomePage() {
  return (
    <section className="rounded-3xl border border-slate-800 bg-slate-950/70 p-8 shadow-xl shadow-sky-950/20">
      <p className="text-sm uppercase tracking-[0.28em] text-sky-400">Live arena</p>
      <h2 className="mt-4 max-w-3xl text-4xl font-black tracking-tight text-white">Start a new tournament or resume your current one.</h2>
      <p className="mt-4 max-w-2xl text-base text-slate-300">
        Face-off stages AI contestants, judges, and narration in a local tournament flow. The backend owns the logic and the frontend only surfaces state plus live events.
      </p>

      <div className="mt-8 grid gap-4 md:grid-cols-2">
        {quickActions.map((action) => (
          <Link
            key={action.title}
            to={action.to}
            className={`rounded-2xl border p-5 transition hover:-translate-y-0.5 hover:border-slate-500 ${
              action.tone === 'sky'
                ? 'border-sky-500/30 bg-sky-500/10'
                : 'border-emerald-500/30 bg-emerald-500/10'
            }`}
          >
            <p className="text-sm uppercase tracking-[0.24em] text-slate-400">Quick action</p>
            <p className="mt-3 text-lg font-semibold text-white">{action.title}</p>
            <p className="mt-2 text-sm text-slate-300">{action.description}</p>
          </Link>
        ))}
      </div>
    </section>
  );
}
