import { ThemeButton } from '../components/ui/ThemeButton';
import { useState, type FormEvent } from 'react';
import { Navigate, useLocation, useNavigate } from 'react-router-dom';
import { Eye, EyeOff, Fingerprint, ShieldCheck } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { Button } from '../components/ui/Button';
import { BrandLogo } from '../components/ui/Branding';
import { branding } from '../lib/branding';
import { useOnboarding, type LoginResult } from '../features/license/hooks/useOnboarding';
import { isAdminRole } from '../lib/permissions';

export function LoginPage() {
  const token = useAuthStore((state) => state.token);
  const login = useAuthStore((state) => state.login);
  const navigate = useNavigate();
  const location = useLocation();
  const onboarding = useOnboarding();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
  const sessionExpired = new URLSearchParams(location.search).get('reason') === 'session-expired';
  if (token) return <Navigate to="/" replace />;
  // No administrator yet means the installation is unactivated or awaiting first-run signup.
  if (onboarding.data && !onboarding.data.adminExists) return <Navigate to="/onboarding" replace />;

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (username.trim().length < 3) { setError('Enter your username.'); return; }
    if (password.length < 1) { setError('Enter your password.'); return; }
    setError(''); setLoading(true);
    try {
      const response = await api.post<LoginResult>('/auth/login', { username: username.trim(), password });
      login(response.data.token, response.data.expiresAt, response.data.user);
      if (isAdminRole(response.data.user.role)) {
        const access = await api.get<{ isRestricted: boolean }>('/license/access-state').catch(() => null);
        navigate(access?.data.isRestricted ? '/renew' : '/', { replace: true });
      } else {
        navigate('/', { replace: true });
      }
    } catch (requestError) {
      setError(getErrorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="auth-layout grid min-h-screen bg-white lg:grid-cols-[1.05fr_.95fr]">
      <div className="auth-brand relative hidden overflow-hidden p-12 text-white lg:flex lg:flex-col lg:justify-between">
        <div className="flex flex-col items-start gap-4">
          <BrandLogo size={112} />
          <div>
            <p className="text-sm font-bold tracking-wide text-white">{branding.productName}</p>
            <p className="mt-1 text-[11px] font-medium uppercase tracking-[.18em] text-slate-400">{branding.clientBrand}</p>
          </div>
        </div>
        <div className="relative max-w-xl">
          <p className="mb-4 text-xs font-semibold uppercase tracking-[.25em] text-brand-on-dark">People · Presence · Protection</p>
          <h1 className="text-4xl font-semibold leading-tight">Workforce and access control, fully on-premises.</h1>
          <p className="mt-5 max-w-md text-sm leading-6 text-slate-400">Runs inside your local network with no cloud dependency. Attendance, doors, devices and audit records stay on your server.</p>
          <div className="mt-8 flex flex-wrap gap-2 text-xs text-slate-300">
            <span className="flex items-center gap-2 rounded-full border border-white/10 px-3 py-1.5"><Fingerprint size={14} />Device-aware identity</span>
            <span className="flex items-center gap-2 rounded-full border border-white/10 px-3 py-1.5"><ShieldCheck size={14} />Offline licensing</span>
          </div>
        </div>
        <p className="text-xs text-slate-500">{branding.legalCopyright}</p>
      </div>
      <div className="relative flex items-center justify-center px-5 py-16"><div className="absolute right-5 top-5"><ThemeButton /></div>
        <div className="w-full max-w-md">
          <div className="mb-6 flex items-center gap-3 lg:hidden">
            <BrandLogo size={48} decorative />
            <div><p className="font-bold text-ink">{branding.productName}</p><p className="text-xs text-slate-500">{branding.clientBrand}</p></div>
          </div>

          <h2 className="mt-2 text-3xl font-semibold tracking-tight text-ink">Sign in to your workspace</h2>
          <p className="mt-2 text-sm text-slate-500">Use your authorized local account.</p>
          {sessionExpired && !error && <p role="status" className="mt-4 rounded-xl border border-line bg-mist px-4 py-3 text-sm text-slate-600">Your session expired. Sign in again to continue where you left off.</p>}
          <form onSubmit={submit} className="mt-7 space-y-4" noValidate>
            <label className="block space-y-1.5">
              <span className="text-sm font-medium text-slate-700">Username</span>
              <input name="username" value={username} onChange={(event) => setUsername(event.target.value)} autoComplete="username" required autoFocus
                className="ui-input w-full rounded-lg border px-3.5 py-2.5 text-sm" />
            </label>
            <label className="block space-y-1.5">
              <span className="text-sm font-medium text-slate-700">Password</span>
              <span className="relative block">
                <input name="password" type={showPassword ? 'text' : 'password'} value={password} onChange={(event) => setPassword(event.target.value)}
                  autoComplete="current-password" required
                  className="ui-input w-full rounded-lg border px-3.5 py-2.5 pr-11 text-sm" />
                <button type="button" onClick={() => setShowPassword((value) => !value)} aria-label={showPassword ? 'Hide password' : 'Show password'}
                  className="absolute right-2 top-1/2 -translate-y-1/2 rounded-lg p-1.5 text-slate-500 hover:bg-slate-100">
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </span>
            </label>
            {error && <p role="alert" className="rounded-xl bg-rose-50 px-4 py-2.5 text-sm text-rose-700">{error}</p>}
            <Button type="submit" loading={loading} className="w-full py-3">Sign in</Button>
          </form>
          <div className="mt-5 space-y-2 rounded-xl border border-line bg-mist p-3 text-xs text-slate-600">
            <p className="font-semibold text-slate-700">First run?</p>
            <p>Activation and the one-time administrator signup happen at <b>/onboarding</b> on the server that hosts the application. This screen never creates accounts.</p>
            <p>Administrators manage license activation and renewal after signing in. Other accounts see only the modules assigned to them.</p>
          </div>
        </div>
      </div>
    </div>
  );
}
