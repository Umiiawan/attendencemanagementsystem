import { useState, type FormEvent } from 'react';
import { useQueryClient } from '@tanstack/react-query';
import { CheckCircle2, Copy, Download, FileKey2, KeyRound, ShieldAlert, ShieldCheck, Upload } from 'lucide-react';
import { api, getErrorMessage } from '../../../lib/api';
import { Button } from '../../../components/ui/Button';
import { Input } from '../../../components/ui/Input';
import { usePublicLicense, type ActivationInfo } from '../hooks/useLicense';

function contactLinks(vendor: ActivationInfo['vendor']) {
  return [
    vendor.supportEmail && { label: vendor.supportEmail, href: `mailto:${vendor.supportEmail}` },
    vendor.supportPhone && { label: vendor.supportPhone, href: `tel:${vendor.supportPhone.replace(/[^\d+]/g, '')}` },
    vendor.whatsApp && { label: `WhatsApp ${vendor.whatsApp}`, href: `https://wa.me/${vendor.whatsApp.replace(/[^\d]/g, '')}` },
    vendor.website && { label: vendor.website, href: vendor.website }
  ].filter(Boolean) as { label: string; href: string }[];
}

export function ActivationBanner({ info }: { info: ActivationInfo }) {
  const warning = info.status === 'Active' && info.daysRemaining <= (info.warningDays ?? 15);
  const showContacts = info.status !== 'Active' || warning;
  const tone = info.status === 'Expired' || info.status === 'ClockRollback' || info.status === 'NoLicense'
    ? 'border-amber-300 bg-amber-50 text-amber-950' : warning ? 'border-amber-300 bg-amber-50 text-amber-950' : 'border-emerald-200 bg-emerald-50 text-emerald-900';
  return <div className={`rounded-xl border p-3 text-xs ${tone}`}>
    <div className="flex items-start gap-2">
      {info.status === 'Active' && !warning ? <ShieldCheck size={15} className="mt-0.5 shrink-0" /> : <ShieldAlert size={15} className="mt-0.5 shrink-0" />}
      <div className="min-w-0">
        <p className="font-semibold">{info.status === 'NoLicense' ? 'Activation required' : info.status === 'Grace' ? 'Grace period active' : info.status === 'Active' ? (warning ? 'License renewal due soon' : 'License active') : info.status === 'ClockRollback' ? 'System clock problem' : 'License expired'}</p>
        <p className="mt-0.5">{info.message ?? (info.expiresAt ? `Licensed to ${info.customerName ?? 'customer'} · expires ${new Date(info.expiresAt).toLocaleDateString()} · ${info.daysRemaining} day(s) remaining.` : 'No active license is installed for this machine.')}</p>
        {showContacts && <p className="mt-1 flex flex-wrap gap-x-2 gap-y-1">{contactLinks(info.vendor).map((contact) => <a key={contact.href} className="underline" href={contact.href} target="_blank" rel="noreferrer">{contact.label}</a>)}</p>}
      </div>
    </div>
  </div>;
}

export function ActivationPanel({ compact = false }: { compact?: boolean }) {
  const queryClient = useQueryClient();
  const license = usePublicLicense();
  const [company, setCompany] = useState('');
  const [email, setEmail] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'ok' | 'error'; text: string } | null>(null);
  const [copied, setCopied] = useState(false);
  const info = license.data;

  async function copyId() {
    if (!info?.hardwareId) return;
    try { await navigator.clipboard.writeText(info.hardwareId); } catch { /* clipboard may be blocked */ }
    setCopied(true); window.setTimeout(() => setCopied(false), 1800);
  }

  async function downloadRequest() {
    if (!company.trim()) { setMessage({ tone: 'error', text: 'Enter the customer company name before downloading the request.' }); return; }
    setBusy(true); setMessage(null);
    try {
      const response = await api.post('/public/license/request', { companyName: company.trim(), email: email.trim() || null }, { responseType: 'blob' });
      const url = URL.createObjectURL(response.data as Blob);
      const link = document.createElement('a');
      link.href = url; link.download = `license-request-${(info?.hardwareId ?? 'machine').slice(0, 8)}.json`;
      document.body.append(link); link.click(); link.remove(); URL.revokeObjectURL(url);
      setMessage({ tone: 'ok', text: 'License request downloaded. Send it to your supplier, then import the signed license.' });
    } catch (error) { setMessage({ tone: 'error', text: getErrorMessage(error) }); }
    finally { setBusy(false); }
  }

  async function importLicense(event: FormEvent) {
    event.preventDefault();
    if (!file) { setMessage({ tone: 'error', text: 'Choose the signed license file first.' }); return; }
    setBusy(true); setMessage(null);
    try {
      const body = new FormData();
      body.append('username', username); body.append('password', password); body.append('file', file);
      const response = await api.post<ActivationInfo>('/public/license/import', body, { headers: { 'Content-Type': 'multipart/form-data' } });
      await queryClient.invalidateQueries({ queryKey: ['license'] });
      setFile(null); setPassword('');
      setMessage({ tone: 'ok', text: `License imported successfully. Status: ${response.data.status}. You can now sign in.` });
    } catch (error) { setMessage({ tone: 'error', text: getErrorMessage(error) }); }
    finally { setBusy(false); }
  }

  if (license.isLoading) return <div className="rounded-xl border border-line bg-mist p-3 text-xs text-slate-500">Checking license status…</div>;
  if (license.isError || !info) return <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">License status is unavailable. Check that the API is running and retry.</div>;

  const needsActivation = info.requiresActivation || info.status === 'Expired' || info.status === 'ClockRollback' || info.status === 'Grace';
  const contacts = contactLinks(info.vendor);
  const details = <dl className="grid gap-2 text-xs sm:grid-cols-2">
    <div><dt className="text-slate-500">Product</dt><dd className="font-medium text-ink">{info.productName}</dd></div>
    <div><dt className="text-slate-500">Licensed to</dt><dd className="font-medium text-ink">{info.customerName ?? 'Not activated'}</dd></div>
    <div><dt className="text-slate-500">Expires</dt><dd className="font-medium text-ink">{info.expiresAt ? new Date(info.expiresAt).toLocaleDateString() : '—'}</dd></div>
    <div><dt className="text-slate-500">Days remaining</dt><dd className="font-medium text-ink">{info.status === 'Active' ? info.daysRemaining : info.status === 'Grace' ? 'In grace period' : '0'}</dd></div>
  </dl>;

  if (!needsActivation) {
    const success = message?.tone === 'ok' ? <p className="rounded-lg bg-emerald-50 p-2.5 text-xs text-emerald-800">{message.text}</p> : null;
    return compact
      ? <div className="space-y-2"><ActivationBanner info={info} />{success}</div>
      : <div className="space-y-3"><ActivationBanner info={info} />{success}{details}</div>;
  }

  return <div className="space-y-4 rounded-xl border border-line bg-white p-4">
    <div className="flex items-center gap-2 text-sm font-semibold text-ink"><KeyRound size={16} className="text-accent" />{info.requiresActivation ? 'Activate this installation' : 'Renew or re-activate this installation'}</div>
    <ActivationBanner info={info} />
    <div className="rounded-lg bg-mist p-3">
      <p className="text-[11px] font-semibold uppercase tracking-wide text-slate-500">Machine hardware ID</p>
      <div className="mt-1 flex items-center gap-2">
        <code className="min-w-0 flex-1 break-all font-mono text-[11px] text-slate-700">{info.hardwareId}</code>
        <Button type="button" variant="secondary" className="px-2 py-1 text-xs" onClick={() => void copyId()}><Copy size={13} />{copied ? 'Copied' : 'Copy Machine ID'}</Button>
      </div>
    </div>
    <div className="grid gap-3 sm:grid-cols-2">
      <Input label="Customer company name" value={company} onChange={(event) => setCompany(event.target.value)} maxLength={100} />
      <Input label="Customer email" type="email" value={email} onChange={(event) => setEmail(event.target.value)} maxLength={254} />
    </div>
    <div className="flex flex-wrap gap-2">
      <Button type="button" variant="secondary" loading={busy} onClick={() => void downloadRequest()}><Download size={15} />Download License Request</Button>
    </div>
    <form className="space-y-3 border-t border-line pt-3" onSubmit={importLicense}>
      <p className="flex items-center gap-2 text-sm font-semibold text-ink"><FileKey2 size={15} className="text-accent" />Import signed license file</p>
      <p className="text-xs text-slate-500">Select the <span className="mono">.lic</span> file issued by your supplier and confirm with an administrator account. This works before the application is activated.</p>
      <label className="block text-xs font-medium text-slate-700">License file
        <input required type="file" accept=".lic,.json,application/json" onChange={(event) => setFile(event.target.files?.[0] ?? null)} className="mt-1 block w-full rounded-xl border border-line p-2.5 text-sm" />
      </label>
      <div className="grid gap-3 sm:grid-cols-2">
        <Input label="Administrator username" autoComplete="username" value={username} onChange={(event) => setUsername(event.target.value)} />
        <Input label="Administrator password" type="password" autoComplete="current-password" value={password} onChange={(event) => setPassword(event.target.value)} />
      </div>
      <Button type="submit" loading={busy} disabled={!file || !username.trim() || !password}><Upload size={15} />Import license</Button>
    </form>
    {message && <p role="alert" className={`flex items-center gap-2 rounded-lg p-2.5 text-xs ${message.tone === 'ok' ? 'bg-emerald-50 text-emerald-800' : 'bg-rose-50 text-rose-700'}`}>{message.tone === 'ok' ? <CheckCircle2 size={14} /> : <ShieldAlert size={14} />}{message.text}</p>}
    <div className="rounded-lg border border-line bg-mist p-3 text-xs text-slate-600">
      <p className="font-semibold text-slate-700">{info.vendor.providerName} · support and renewal</p>
      {contacts.length > 0 && <p className="mt-1 flex flex-wrap gap-x-3 gap-y-1">{contacts.map((contact) => <a key={contact.href} className="text-accent underline" href={contact.href} target="_blank" rel="noreferrer">{contact.label}</a>)}</p>}
      <p className="mt-1">{info.vendor.renewalInstructions}</p>
    </div>
  </div>;
}
