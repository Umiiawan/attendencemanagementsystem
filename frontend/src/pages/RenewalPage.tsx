import { ThemeButton } from '../components/ui/ThemeButton';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Navigate, useNavigate } from 'react-router-dom';
import { CalendarClock, CheckCircle2, ChevronRight, FileText, LockKeyhole, LogOut, ShieldAlert, ShieldCheck, UserRoundCheck } from 'lucide-react';
import { getErrorMessage, signOut as revokeSession } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { useLicense } from '../features/license/hooks/useLicense';
import { useOnboarding, useRenewSubscription } from '../features/license/hooks/useOnboarding';
import { Button } from '../components/ui/Button';
import { BrandLogo } from '../components/ui/Branding';
import { Card } from '../components/ui/Card';
import { Input } from '../components/ui/Input';
import { branding } from '../lib/branding';

export function RenewalPage() {
  const navigate = useNavigate();
  const license = useLicense();
  const onboarding = useOnboarding();
  const renew = useRenewSubscription();
  const user = useAuthStore((state) => state.user);
  const token = useAuthStore((state) => state.token);
  const [credential, setCredential] = useState('');
  const requestId = useRef(crypto.randomUUID());
  const [error, setError] = useState('');
  const [success, setSuccess] = useState('');
  const [busy, setBusy] = useState(false);
  if (!token) return <Navigate to="/login" replace />;

  const status = license.data;
  const info = onboarding.data;
  const integrityInvalid = status?.status === 'IntegrityInvalid';
  const expired = status?.isExpired || status?.status === 'Expired' || status?.status === 'ClockRollback';
  const noLicense = status?.status === 'NoLicense';
  const active = status?.status === 'Active';
  const grace = status?.status === 'Grace';
  const heading = integrityInvalid ? 'License integrity problem'
    : status?.status === 'ClockRollback' ? 'System clock problem'
    : expired ? 'Subscription Expired'
      : grace ? 'Subscription grace period'
        : noLicense ? 'Activation Required'
          : 'Subscription Renewal';
  const expiresAt = status?.expiresAt ?? null;
  const graceEndsAt = grace && expiresAt
    ? new Date(new Date(expiresAt).getTime() + (status?.graceDays ?? 7) * 86_400_000)
    : null;

  const contacts = info ? [
    info.vendor.supportEmail && { label: info.vendor.supportEmail, href: `mailto:${info.vendor.supportEmail}` },
    info.vendor.supportPhone && { label: info.vendor.supportPhone, href: `tel:${info.vendor.supportPhone.replace(/[^\d+]/g, '')}` },
    info.vendor.whatsApp && { label: `WhatsApp ${info.vendor.whatsApp}`, href: `https://wa.me/${info.vendor.whatsApp.replace(/[^\d]/g, '')}` },
    info.vendor.website && { label: info.vendor.website, href: info.vendor.website }
  ].filter(Boolean) as { label: string; href: string }[] : [];

  useEffect(() => {
    if (!success) return;
    const timer = window.setTimeout(() => navigate('/', { replace: true }), 1400);
    return () => window.clearTimeout(timer);
  }, [success, navigate]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError('');
    if (integrityInvalid) { setError('Contact the software owner to recover the verified licensing state.'); return; }
    if (!credential.trim()) { setError('Enter the owner activation credential.'); return; }
    setBusy(true);
    try {
      const updated = await renew.mutateAsync({ credential, requestId: requestId.current });
      setCredential('');
      requestId.current = crypto.randomUUID();
      setSuccess(`Subscription renewed. Status: ${updated.status}${updated.expiresAt ? ` · valid until ${new Date(updated.expiresAt).toLocaleDateString()}` : ''}. Opening the dashboard…`);
      await license.refetch();
    } catch (requestError) {
      setCredential('');
      setError(getErrorMessage(requestError));
    } finally {
      setBusy(false);
    }
  }

  async function signOut() {
    await revokeSession();
    navigate('/login', { replace: true });
  }

  return <div className="min-h-screen bg-mist px-4 py-10">
    <div className="mx-auto w-full max-w-4xl">
      <header className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <BrandLogo size={44} decorative />
          <div>
            <p className="text-[10px] font-semibold uppercase tracking-[.16em] text-slate-500">{branding.clientBrand}</p>
            <p className="font-bold tracking-wide text-ink">{branding.productName}</p>
            <p className="text-xs text-slate-500">{info?.companyName ?? status?.customerName ?? 'Your company'}</p>
          </div>
        </div>
        <div className="flex items-center gap-2 text-xs text-slate-500">
          <ThemeButton /><UserRoundCheck size={14} className="text-emerald-600" />
          <span>Signed in as <b className="text-slate-700">{user?.fullName || user?.username}</b> · {user?.role}</span>
          <Button variant="ghost" className="px-2 py-1 text-xs" onClick={signOut}><LogOut size={14} />Logout</Button>
        </div>
      </header>

      <Card className="mt-6 overflow-hidden">
        <div className={`border-b p-6 ${(expired || integrityInvalid) ? 'border-rose-200 bg-rose-50' : grace ? 'border-amber-200 bg-amber-50' : 'border-line bg-white'}`}>
          <div className="flex items-start gap-3">
            <span className={`grid h-11 w-11 shrink-0 place-items-center rounded-xl ${(expired || integrityInvalid) ? 'bg-rose-100 text-rose-700' : grace ? 'bg-amber-100 text-amber-700' : 'brand-soft'}`}>
              {(expired || integrityInvalid) ? <ShieldAlert size={20} /> : <CalendarClock size={20} />}
            </span>
            <div>
              <h1 className="text-2xl font-semibold text-ink">{heading}</h1>
              <p className="mt-1 max-w-2xl text-sm text-slate-600">
                {status?.message ?? 'The subscription could not be read. Refresh this page after the server is reachable.'}
              </p>
            </div>
          </div>
        </div>

        <div className="grid gap-6 p-6 lg:grid-cols-[1.15fr_.85fr]">
          <div className="space-y-5">
            <div className="grid gap-3 sm:grid-cols-3">
              <div className="rounded-xl bg-mist p-3">
                <p className="text-[11px] font-semibold uppercase tracking-wide text-slate-500">Current expiry</p>
                <p className="mt-1 text-sm font-semibold text-ink">{expiresAt ? new Date(expiresAt).toLocaleDateString() : 'Not activated'}</p>
              </div>
              <div className="rounded-xl bg-mist p-3">
                <p className="text-[11px] font-semibold uppercase tracking-wide text-slate-500">Account status</p>
                <p className="mt-1 flex items-center gap-1 text-sm font-semibold text-emerald-700"><CheckCircle2 size={14} />Verified {user?.role ? `(${user.role})` : ''}</p>
              </div>
              <div className="rounded-xl bg-mist p-3">
                <p className="text-[11px] font-semibold uppercase tracking-wide text-slate-500">Grace period</p>
                <p className="mt-1 text-sm font-semibold text-ink">{integrityInvalid ? 'Unavailable until recovery' : grace && graceEndsAt ? `Until ${graceEndsAt.toLocaleDateString()}` : expired ? 'Ended' : noLicense ? 'Not started' : `${status?.graceDays ?? 7} day(s)`}</p>
              </div>
            </div>

            <div className="rounded-xl border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-900">
              <p className="flex items-center gap-2 font-semibold"><ShieldCheck size={16} />Your records remain safe</p>
              <p className="mt-1 text-emerald-800">Existing employee accounts, passwords, attendance records, reports, device configurations and company settings are preserved. Expiry never deletes data and never changes a physical door state automatically.</p>
            </div>

            {integrityInvalid ? <p role="alert" className="rounded-xl border border-rose-200 bg-rose-50 p-3 text-sm text-rose-800">Contact the software owner to recover the verified licensing state. Renewal cannot repair invalid or missing integrity material.</p> : <form className="space-y-3" onSubmit={submit} autoComplete="off">
              <Input label="Owner activation credential" type="password" autoComplete="off" spellCheck={false}
                value={credential} onChange={(event) => setCredential(event.target.value)} maxLength={72}
                hint="Entered personally by the software owner. Masked input; the plaintext is never stored or logged." />
              <Button type="submit" loading={busy} disabled={!credential || Boolean(success)} className="w-full py-3 sm:w-auto">
                <LockKeyhole size={16} />{active ? 'Extend subscription' : 'Renew Subscription'}
              </Button>
              {active && <p className="text-xs text-slate-500">Early renewal extends six calendar months from the current expiry date.</p>}
            </form>}

            {success && <p role="status" className="flex items-start gap-2 rounded-xl bg-emerald-50 p-3 text-sm text-emerald-800"><CheckCircle2 size={16} className="mt-0.5 shrink-0" />{success}</p>}
            {error && <p role="alert" className="flex items-start gap-2 rounded-xl bg-rose-50 p-3 text-sm text-rose-700"><ShieldAlert size={16} className="mt-0.5 shrink-0" />{error}</p>}

            <div className="rounded-xl border border-line p-4">
              <p className="text-xs font-semibold uppercase tracking-wide text-slate-500">Permitted while renewal is pending</p>
              <div className="mt-2 flex flex-wrap gap-3 text-sm">
                <button type="button" onClick={() => navigate('/reports')} className="inline-flex items-center gap-1 text-accent underline"><FileText size={14} />Historical reports<ChevronRight size={13} /></button>
                <button type="button" onClick={() => navigate('/attendance')} className="inline-flex items-center gap-1 text-accent underline"><CalendarClock size={14} />Attendance records<ChevronRight size={13} /></button>
              </div>
              <p className="mt-2 text-xs text-slate-500">Reports, backups, attendance ingestion and this renewal screen remain available in restricted mode. Management writes and remote door commands are disabled.</p>
            </div>
          </div>

          <aside className="space-y-4">
            <div className="rounded-xl border border-line bg-mist p-4 text-xs text-slate-600">
              <p className="font-semibold text-slate-700">{info?.vendor.providerName ?? status?.productName ?? 'Software provider'}</p>
              {contacts.length > 0 && <p className="mt-1 flex flex-wrap gap-x-3 gap-y-1">{contacts.map((contact) => <a key={contact.href} href={contact.href} target="_blank" rel="noreferrer" className="text-accent underline">{contact.label}</a>)}</p>}
              <p className="mt-2">{info?.vendor.renewalInstructions ?? 'Contact your software provider for the owner activation credential.'}</p>
            </div>
            <div className="rounded-xl border border-line p-4 text-xs text-slate-600">
              <p className="font-semibold text-slate-700">{integrityInvalid ? 'Owner recovery required' : 'What renewal does'}</p>
              {integrityInvalid ? <p className="mt-2">Preserve the database and integrity key and seal; use the reviewed owner recovery procedure.</p> : <ul className="mt-2 list-disc space-y-1 pl-4">
                <li>Extends the subscription by six calendar months.</li>
                <li>Expired subscriptions extend from the renewal date.</li>
                <li>Early renewals extend from the existing expiry date.</li>
                <li>Your session stays signed in; the dashboard opens automatically.</li>
              </ul>}
            </div>
          </aside>
        </div>
      </Card>

      <p className="mt-4 text-center text-xs text-slate-500">{branding.productName} · offline licensing · no remote kill switch</p>
    </div>
  </div>;
}
