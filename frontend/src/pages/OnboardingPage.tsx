import { ThemeButton } from '../components/ui/ThemeButton';
import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { Building2, Check, CircleAlert, KeyRound, LockKeyhole, UserRoundCog } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { useActivateSubscription, useCreateInitialAdministrator, useOnboarding } from '../features/license/hooks/useOnboarding';
import type { Settings } from '../lib/types';
import { Button } from '../components/ui/Button';
import { BrandLogo } from '../components/ui/Branding';
import { Card } from '../components/ui/Card';
import { Input } from '../components/ui/Input';
import { branding } from '../lib/branding';
import { isAdminRole } from '../lib/permissions';

type Step = 'activate' | 'administrator' | 'company';

const LABELS: { id: Step; label: string }[] = [
  { id: 'activate', label: 'License activation' },
  { id: 'administrator', label: 'Administrator signup' },
  { id: 'company', label: 'Company setup' }
];

export function OnboardingPage() {
  const navigate = useNavigate();
  const onboarding = useOnboarding();
  const activate = useActivateSubscription();
  const createAdmin = useCreateInitialAdministrator();
  const login = useAuthStore((state) => state.login);
  const token = useAuthStore((state) => state.token);
  const currentUser = useAuthStore((state) => state.user);
  const info = onboarding.data;

  const [step, setStep] = useState<Step>('activate');
  const adminCreated = useRef(false);
  const [credential, setCredential] = useState('');
  const requestId = useRef(crypto.randomUUID());
  const [admin, setAdmin] = useState({ fullName: '', username: '', password: '', confirm: '' });
  const [settings, setSettings] = useState<Settings | null>(null);
  const [company, setCompany] = useState('Attendance System');
  const [timeZone, setTimeZone] = useState('Asia/Karachi');
  const [savingCompany, setSavingCompany] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');

  useEffect(() => {
    if (!info) return;
    if (info.adminExists) return;
    setStep(info.requiresActivation || info.isReadOnly ? 'activate' : 'administrator');
  }, [info?.requiresActivation, info?.adminExists]);

  // Settings are fetched only after the one-time administrator signs in; an anonymous request would 401.
  useEffect(() => {
    if (step !== 'company' || !token) return;
    let cancelled = false;
    void api.get<Settings>('/settings').then((response) => {
      if (cancelled) return;
      setSettings(response.data);
      setCompany(response.data.companyName);
      setTimeZone(response.data.timeZone);
    }).catch((requestError: unknown) => { if (!cancelled) setError(getErrorMessage(requestError)); });
    return () => { cancelled = true; };
  }, [step, token]);

  const contacts = useMemo(() => {
    const vendor = info?.vendor;
    if (!vendor) return [] as { label: string; href: string }[];
    return [
      vendor.supportEmail && { label: vendor.supportEmail, href: `mailto:${vendor.supportEmail}` },
      vendor.supportPhone && { label: vendor.supportPhone, href: `tel:${vendor.supportPhone.replace(/[^\d+]/g, '')}` },
      vendor.whatsApp && { label: `WhatsApp ${vendor.whatsApp}`, href: `https://wa.me/${vendor.whatsApp.replace(/[^\d]/g, '')}` },
      vendor.website && { label: vendor.website, href: vendor.website }
    ].filter(Boolean) as { label: string; href: string }[];
  }, [info?.vendor]);

  if (token && currentUser && !isAdminRole(currentUser.role)) return <Navigate to="/" replace />;
  if (onboarding.isLoading) {
    return <div className="grid min-h-screen place-items-center bg-mist p-6">
      <div role="status" className="flex flex-col items-center gap-3 text-center">
        <BrandLogo size={96} decorative />
        <p className="text-sm font-semibold text-ink">{branding.productName}</p>
        <p className="text-xs text-slate-500">{branding.clientBrand} · Checking installation state…</p>
      </div>
    </div>;
  }
  if (onboarding.isError || !info) {
    return <div className="grid min-h-screen place-items-center bg-mist p-6">
      <Card className="max-w-lg p-6">
        <p className="flex items-center gap-2 font-semibold text-ink"><CircleAlert size={18} className="text-amber-600" />Setup state unavailable</p>
        <p className="mt-2 text-sm text-slate-600">The application server could not be reached. Start the service and reload this page.</p>
        <Button className="mt-4" onClick={() => void onboarding.refetch()}>Retry</Button>
      </Card>
    </div>;
  }
  if (info.adminExists && !adminCreated.current) return <Navigate to="/login" replace />;

  async function submitActivation(event: FormEvent) {
    event.preventDefault();
    setError(''); setNotice('');
    if (!credential.trim()) { setError('Enter the owner activation credential.'); return; }
    try {
      await activate.mutateAsync({ credential, requestId: requestId.current });
      setCredential('');
      requestId.current = crypto.randomUUID();
      setNotice('Subscription activated. Create the administrator account to continue.');
      setStep('administrator');
    } catch (requestError) {
      setCredential('');
      setError(getErrorMessage(requestError));
    }
  }

  async function submitAdministrator(event: FormEvent) {
    event.preventDefault();
    setError(''); setNotice('');
    if (admin.fullName.trim().length < 2) { setError('Enter the administrator full name.'); return; }
    if (admin.username.trim().length < 3) { setError('Username must be at least 3 characters.'); return; }
    if (admin.password !== admin.confirm) { setError('The two password entries do not match.'); return; }
    try {
      adminCreated.current = true;
      const session = await createAdmin.mutateAsync({ fullName: admin.fullName.trim(), username: admin.username.trim(), password: admin.password });
      login(session.token, session.expiresAt, session.user);
      setStep('company');
      setNotice('Administrator created. Set your company details to finish onboarding.');
    } catch (requestError) {
      adminCreated.current = false;
      setError(getErrorMessage(requestError));
    }
  }

  async function submitCompany(event: FormEvent) {
    event.preventDefault();
    setError(''); setNotice('');
    if (!company.trim()) { setError('Company name is required.'); return; }
    if (!timeZone.trim()) { setError('Installation time zone is required.'); return; }
    setSavingCompany(true);
    try {
      const current = settings ?? (await api.get<Settings>('/settings')).data;
      await api.put<Settings>('/settings', { ...current, companyName: company.trim(), timeZone: timeZone.trim() });
      navigate('/', { replace: true });
    } catch (requestError) {
      setError(getErrorMessage(requestError));
    } finally {
      setSavingCompany(false);
    }
  }

  return <div className="auth-layout grid min-h-screen bg-white lg:grid-cols-[.9fr_1.1fr]">
    <aside className="auth-brand relative hidden overflow-hidden p-12 text-white lg:flex lg:flex-col lg:justify-between">
      <div className="flex flex-col items-start gap-4">
        <BrandLogo size={112} />
        <div><p className="text-sm font-bold tracking-wide text-white">{branding.productName}</p><p className="mt-1 text-[11px] font-medium uppercase tracking-[.18em] text-slate-400">{branding.clientBrand} · {info.companyName}</p></div>
      </div>
      <div className="relative max-w-md">
        <p className="mb-3 text-xs font-semibold uppercase tracking-[.25em] text-brand-on-dark">Owner-controlled activation</p>
        <h1 className="text-3xl font-semibold leading-tight">A licensed, fully on-premises installation.</h1>
        <p className="mt-4 text-sm leading-6 text-slate-400">The software owner activates this server and renews the six-month subscription. Your attendance, door and staffing records stay on this machine.</p>
        <ol className="mt-8 space-y-3 text-sm">
          {LABELS.map((item, index) => {
            const active = item.id === step;
            const done = LABELS.findIndex((x) => x.id === step) > index;
            return <li key={item.id} className={`flex items-center gap-3 rounded-xl border px-3 py-2 ${active ? 'border-[color:var(--accent-panel-border)] bg-[color:var(--accent-panel-bg)]' : 'border-white/10'}`}>
              <span className={`grid h-6 w-6 place-items-center rounded-full text-xs ${done ? 'ui-success-solid' : active ? 'bg-accent text-white' : 'bg-white/10 text-slate-300'}`}>{done ? <Check size={13} /> : index + 1}</span>
              <span className={active ? 'font-semibold' : 'text-slate-300'}>{item.label}</span>
            </li>;
          })}
        </ol>
      </div>
      <p className="text-xs text-slate-500">No cloud dependency · No remote kill switch · Offline licensing</p>
    </aside>

    <main className="relative flex items-center justify-center px-5 py-16"><div className="absolute right-5 top-5"><ThemeButton /></div>
      <div className="w-full max-w-lg">
        <div className="mb-6 flex items-center gap-3 lg:hidden">
          <BrandLogo size={48} decorative />
          <div><p className="font-semibold text-ink">{branding.productName}</p><p className="text-xs text-slate-500">{info.companyName}</p></div>
        </div>

        {notice && <p role="status" className="mb-4 rounded-xl bg-emerald-50 px-4 py-3 text-sm text-emerald-800">{notice}</p>}
        {error && <p role="alert" className="mb-4 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700">{error}</p>}

        {step === 'activate' && <Card className="p-6">
          <p className="flex items-center gap-2 text-sm font-semibold text-accent"><KeyRound size={16} />Step 1 of 3</p>
          <h2 className="mt-2 text-2xl font-semibold text-ink">Activate this installation</h2>
          <p className="mt-2 text-sm text-slate-600">The software owner enters the confidential activation credential. It is verified against a hash on this server; the plaintext is never stored, logged or sent to another system.</p>
          <div className="mt-5 rounded-xl border border-line bg-mist p-4 text-xs text-slate-600">
            <p><span className="text-slate-500">Product</span> <span className="font-semibold text-ink">{branding.productName}</span></p>
            <p className="mt-1"><span className="text-slate-500">Subscription</span> <span className="font-semibold text-ink">Six calendar months</span></p>
            <p className="mt-1 break-all"><span className="text-slate-500">Machine ID</span> <span className="font-mono text-ink">{info.hardwareId}</span></p>
          </div>
          {!info.ownerCredentialConfigured && <p className="mt-4 flex items-start gap-2 rounded-xl bg-amber-50 p-3 text-xs text-amber-950"><CircleAlert size={15} className="mt-0.5 shrink-0" />Owner activation is not configured on this server. The software owner must provision the activation credential before activation can succeed.</p>}
          <form className="mt-5 space-y-4" onSubmit={submitActivation} autoComplete="off">
            <Input label="Owner activation credential" type="password" autoComplete="off" spellCheck={false}
              value={credential} onChange={(event) => setCredential(event.target.value)} maxLength={72}
              hint="Masked input. Entered personally by the software owner. At least 24 characters." disabled={!info.ownerCredentialConfigured || activate.isPending} />
            <Button type="submit" loading={activate.isPending} disabled={!info.ownerCredentialConfigured || !credential} className="w-full py-3"><LockKeyhole size={16} />Activate subscription</Button>
          </form>
          <div className="mt-5 rounded-xl border border-line p-4 text-xs text-slate-600">
            <p className="font-semibold text-slate-700">{info.vendor.providerName}</p>
            {contacts.length > 0 && <p className="mt-1 flex flex-wrap gap-x-3 gap-y-1">{contacts.map((contact) => <a key={contact.href} href={contact.href} target="_blank" rel="noreferrer" className="text-accent underline">{contact.label}</a>)}</p>}
            <p className="mt-1">{info.vendor.renewalInstructions}</p>
          </div>
        </Card>}

        {step === 'administrator' && <Card className="p-6">
          <p className="flex items-center gap-2 text-sm font-semibold text-accent"><UserRoundCog size={16} />Step 2 of 3</p>
          <h2 className="mt-2 text-2xl font-semibold text-ink">Create the administrator</h2>
          <p className="mt-2 text-sm text-slate-600">This one-time account is created only after activation. Public signup is permanently disabled once this administrator exists.</p>
          <form className="mt-5 space-y-4" onSubmit={submitAdministrator} autoComplete="off">
            <Input label="Full name" value={admin.fullName} onChange={(event) => setAdmin({ ...admin, fullName: event.target.value })} maxLength={100} autoComplete="off" />
            <Input label="Username" value={admin.username} onChange={(event) => setAdmin({ ...admin, username: event.target.value })} maxLength={50} autoComplete="off" hint="Letters, digits, dots, underscores or hyphens." />
            <Input label="Password" type="password" autoComplete="new-password" value={admin.password} onChange={(event) => setAdmin({ ...admin, password: event.target.value })} maxLength={256} hint="At least 12 characters with upper case, lower case, a number and a symbol." />
            <Input label="Confirm password" type="password" autoComplete="new-password" value={admin.confirm} onChange={(event) => setAdmin({ ...admin, confirm: event.target.value })} maxLength={256} />
            <Button type="submit" loading={createAdmin.isPending} disabled={!admin.fullName || !admin.username || !admin.password} className="w-full py-3">Create administrator account</Button>
          </form>
          <p className="mt-4 text-xs text-slate-500">This page only accepts signup from the server itself. Repeated or remote requests are rejected and audited.</p>
        </Card>}

        {step === 'company' && <Card className="p-6">
          <p className="flex items-center gap-2 text-sm font-semibold text-accent"><Building2 size={16} />Step 3 of 3</p>
          <h2 className="mt-2 text-2xl font-semibold text-ink">Company setup</h2>
          <p className="mt-2 text-sm text-slate-600">Set the company name and the installation time zone. Attendance dates and shift boundaries are calculated in this zone.</p>
          <form className="mt-5 space-y-4" onSubmit={submitCompany}>
            <Input label="Company name" value={company} onChange={(event) => setCompany(event.target.value)} maxLength={100} />
            <Input label="Installation time zone" value={timeZone} onChange={(event) => setTimeZone(event.target.value)} hint="IANA (Asia/Karachi) or Windows (Pakistan Standard Time) identifier." />
            <Button type="submit" loading={savingCompany} className="w-full py-3">Save and open dashboard</Button>
          </form>
          <p className="mt-4 text-xs text-slate-500">Optional setup such as departments, shifts, devices and employees remains available from the setup wizard after you sign in.</p>
        </Card>}
      </div>
    </main>
  </div>;
}
