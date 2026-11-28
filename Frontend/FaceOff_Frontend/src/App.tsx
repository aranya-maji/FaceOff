import { NavLink, Route, Routes } from 'react-router-dom';
import { OllamaBadge } from './components/OllamaBadge';
import { BracketReviewPage } from './pages/BracketReviewPage';
import { HistoryPage } from './pages/HistoryPage';
import { HomePage } from './pages/HomePage';
import { LibraryPage } from './pages/LibraryPage';
import { LivePage } from './pages/LivePage';
import { MatchDetailPage } from './pages/MatchDetailPage';
import { PlayerProfilePage } from './pages/PlayerProfilePage';
import { SetupPage } from './pages/SetupPage';

const navItems = [
  { to: '/', label: 'Home' },
  { to: '/setup', label: 'Setup' },
  { to: '/history', label: 'History' },
  { to: '/library', label: 'Library' },
];

export default function App() {
  return (
    <div className="min-h-screen bg-[radial-gradient(circle_at_top,_rgba(59,130,246,0.18),_transparent_32%),_#020817] text-slate-100">
      <div className="mx-auto max-w-7xl px-4 py-6 sm:px-6 lg:px-8">
        <header className="rounded-2xl border border-slate-800 bg-slate-950/80 p-4 shadow-2xl shadow-sky-950/20 backdrop-blur">
          <div className="flex flex-col gap-4 md:flex-row md:items-center md:justify-between">
            <div>
              <p className="text-xs uppercase tracking-[0.35em] text-sky-400">Arena control</p>
              <h1 className="mt-2 text-2xl font-black tracking-tight text-white">Face-off</h1>
            </div>

            <nav className="flex flex-wrap items-center gap-2 text-sm text-slate-300">
              {navItems.map((item) => (
                <NavLink
                  key={item.to}
                  to={item.to}
                  className={({ isActive }) =>
                    `rounded-full border px-3 py-1.5 transition ${
                      isActive
                        ? 'border-sky-400 bg-sky-500/10 text-sky-100'
                        : 'border-slate-700 bg-slate-900/60 hover:border-slate-500 hover:text-white'
                    }`
                  }
                >
                  {item.label}
                </NavLink>
              ))}
            </nav>

            <OllamaBadge />
          </div>
        </header>

        <main className="mt-8">
          <Routes>
            <Route path="/" element={<HomePage />} />
            <Route path="/setup" element={<SetupPage />} />
            <Route path="/tournaments/:id/bracket" element={<BracketReviewPage />} />
            <Route path="/tournaments/:id/live" element={<LivePage />} />
            <Route path="/tournaments/:id/matches/:matchId" element={<MatchDetailPage />} />
            <Route path="/history" element={<HistoryPage />} />
            <Route path="/players/:name" element={<PlayerProfilePage />} />
            <Route path="/library" element={<LibraryPage />} />
            <Route path="*" element={<HomePage />} />
          </Routes>
        </main>
      </div>
    </div>
  );
}
