import { useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { Eye, EyeOff, Fingerprint, ShieldCheck } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { Button } from '../components/ui/Button';
import { ActivationPanel } from '../features/license/components/ActivationPanel';
import { useOnboarding, type LoginResult } from '../features/license/hooks/useOnboarding';

export function LoginPage() {
  const token = useAuthStore((state) => state.token);
  const login = useAuthStore((state) => state.login);
  const navigate = useNavigate();
  const onboarding = useOnboarding();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);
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
      const license = response.data.license;
      navigate(license?.isExpired || license?.requiresActivation ? '/renew' : '/', { replace: true });
    } catch (requestError) {
      setError(getErrorMessage(requestError));
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="grid min-h-screen bg-white lg:grid-cols-[1.05fr_.95fr]">
      <div className="relative hidden overflow-hidden bg-[#101a2c] p-12 text-white lg:flex lg:flex-col lg:justify-between">
        <div className="absolute -right-32 -top-32 h-96 w-96 rounded-full border border-white/10" />
        <div className="flex items-center gap-3">
          <div className="grid h-11 w-11 place-items-center rounded-2xl bg-blue-600"><ShieldCheck size={20} /></div>
          <span className="font-bold tracking-wide">ATTENDANCE SYSTEM</span>
        </div>
        <div className="relative max-w-xl">
          <p className="mb-4 text-xs font-semibold uppercase tracking-[.25em] text-blue-300">People · Presence · Protection</p>
          <h1 className="text-4xl font-semibold leading-tight">Workforce and access control, fully on-premises.</h1>
          <p className="mt-5 max-w-md text-sm leading-6 text-slate-400">Runs inside your local network with no cloud dependency. Attendance, doors, devices and audit records stay on your server.</p>
          <div className="mt-8 flex flex-wrap gap-2 text-xs text-slate-300">
            <span className="flex items-center gap-2 rounded-full border border-white/10 px-3 py-1.5"><Fingerprint size={14} />Device-aware identity</span>
            <span className="flex items-center gap-2 rounded-full border border-white/10 px-3 py-1.5"><ShieldCheck size={14} />Offline licensing</span>
          </div>
        </div>
        <p className="text-xs text-slate-500">© {new Date().getFullYear()} Attendance System</p>
      </div>
      <div className="flex items-center justify-center px-5 py-10">
        <div className="w-full max-w-md">
          <div className="mb-6 lg:hidden"><div className="inline-flex h-11 w-11 items-center justify-center rounded-2xl bg-accent text-white"><ShieldCheck /></div></div>
          <p className="text-sm font-semibold text-accent">WELCOME BACK</p>
          <h2 className="mt-2 text-3xl font-semibold tracking-tight text-ink">Sign in to continue</h2>
          <p className="mt-2 text-sm text-slate-500">Use the administrator account created during installation.</p>
          <form onSubmit={submit} className="mt-7 space-y-4" noValidate>
            <label className="block space-y-1.5">
              <span className="text-sm font-medium text-slate-700">Username</span>
              <input value={username} onChange={(event) => setUsername(event.target.value)} autoComplete="username" required
                className="w-full rounded-xl border border-line px-3.5 py-2.5 text-sm focus:border-accent focus:outline-none focus:ring-4 focus:ring-blue-100" />
            </label>
            <label className="block space-y-1.5">
              <span className="text-sm font-medium text-slate-700">Password</span>
              <span className="relative block">
                <input type={showPassword ? 'text' : 'password'} value={password} onChange={(event) => setPassword(event.target.value)}
                  autoComplete="current-password" required
                  className="w-full rounded-xl border border-line px-3.5 py-2.5 pr-11 text-sm focus:border-accent focus:outline-none focus:ring-4 focus:ring-blue-100" />
                <button type="button" onClick={() => setShowPassword((value) => !value)} aria-label={showPassword ? 'Hide password' : 'Show password'}
                  className="absolute right-2 top-1/2 -translate-y-1/2 rounded-lg p-1.5 text-slate-500 hover:bg-slate-100">
                  {showPassword ? <EyeOff size={16} /> : <Eye size={16} />}
                </button>
              </span>
            </label>
            {error && <p role="alert" className="rounded-xl bg-rose-50 px-4 py-2.5 text-sm text-rose-700">{error}</p>}
            <Button type="submit" loading={loading} className="w-full py-3">Sign in</Button>
          </form>
          <details className="mt-5 rounded-xl border border-line bg-mist p-3">
            <summary className="cursor-pointer text-xs font-semibold text-slate-700">Existing installation: import a signed license file</summary>
            <div className="mt-3"><ActivationPanel compact /></div>
          </details>
          <div className="mt-5 space-y-2 rounded-xl border border-line bg-mist p-3 text-xs text-slate-600">
            <p className="font-semibold text-slate-700">First run?</p>
            <p>Activation and the one-time administrator signup happen at <b>/onboarding</b> on the server that hosts the application. This screen never creates accounts.</p>
            <p>If the subscription has expired, you are taken to the renewal screen after signing in. Historical data, reports and renewal remain available.</p>
          </div>
        </div>
      </div>
    </div>
  );
}
