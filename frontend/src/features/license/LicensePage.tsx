import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { KeyRound, RefreshCw, Upload } from 'lucide-react';
import { Card } from '../../components/ui/Card';
import { Button } from '../../components/ui/Button';
import { Badge } from '../../components/ui/Badge';
import { BrandLogo } from '../../components/ui/Branding';
import { getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { branding } from '../../lib/branding';
import { useHardwareId, useLicense, useLicenseHistory, usePublicLicense } from './hooks/useLicense';
import { ImportLicenseModal } from './components/ImportLicenseModal';
import { RenewalRequestModal } from './components/RenewalRequestModal';
import { ActivationBanner } from './components/ActivationPanel';

export function LicensePage() {
  const [importOpen, setImport] = useState(false);
  const [renewOpen, setRenew] = useState(false);
  const navigate = useNavigate();
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const license = useLicense();
  const publicLicense = usePublicLicense();
  const hwid = useHardwareId();
  const history = useLicenseHistory();
  const status = license.data;
  const tone = status?.isReadOnly ? 'red' : (status?.daysRemaining ?? 99) <= 15 ? 'amber' : 'green';
  const fmt = (value?: string | null) => value ? new Date(value).toLocaleDateString() : '—';
  return <div className="space-y-6">
    <header className="flex flex-wrap items-center justify-between gap-4 border-b border-line pb-4">
      <div className="flex items-center gap-3">
        <BrandLogo size={44} decorative />
        <div><p className="text-[10px] font-semibold uppercase tracking-[.16em] text-slate-500">{branding.clientBrand}</p><p className="text-sm font-semibold text-ink">{branding.productName}</p></div>
      </div>
      <div className="text-right"><p className="text-sm text-slate-500">License validity, activation and renewal</p><h1 className="mt-1 text-2xl font-semibold text-ink">License</h1></div>
    </header>
    {license.isError && <p role="alert" className="text-sm text-rose-700">{getErrorMessage(license.error)}</p>}
    {publicLicense.data && <ActivationBanner info={publicLicense.data} />}
    <Card className="p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="flex items-center gap-3"><span className="brand-soft grid h-11 w-11 place-items-center rounded-xl"><KeyRound /></span><div><h2 className="font-semibold text-ink">Current license</h2><p className="text-sm text-slate-500">{status?.message ?? 'License status'}</p></div></div>
        {status && <Badge tone={tone}>{status.status}</Badge>}
      </div>
      <div className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <div className="rounded-xl bg-mist p-4"><p className="text-xs text-slate-500">Expiration</p><p className="mt-1 text-lg font-semibold">{status?.expiresAt ? fmt(status.expiresAt) : status ? `${status.daysRemaining} days remaining` : 'Loading…'}</p></div>
        <div className="rounded-xl bg-mist p-4"><p className="text-xs text-slate-500">Days remaining</p><p className="mt-1 text-lg font-semibold">{status?.status === 'Active' ? status.daysRemaining : status?.status === 'Grace' ? 'Grace' : '0'}</p></div>
        <div className="rounded-xl bg-mist p-4"><p className="text-xs text-slate-500">Licensed product / customer</p><p className="mt-1 text-sm font-semibold">{status?.productName ?? branding.productName}<br /><span className="font-normal text-slate-600">{status?.customerName ?? 'Not activated'}</span></p></div>
        <div className="rounded-xl bg-mist p-4"><p className="text-xs text-slate-500">Hardware ID</p><p className="mt-1 break-all font-mono text-xs">{hwid.isLoading ? 'Loading…' : hwid.data ?? 'Unavailable'}</p></div>
      </div>
      <p className="mt-3 text-xs text-slate-500">Validity start: {fmt(status?.validityStart)} · Grace period: {status?.graceDays ?? 7} day(s) · Renewal warning begins {status?.warningDays ?? 15} day(s) before expiry.</p>
      <div className="mt-5 flex flex-wrap gap-2">
        <Button onClick={() => navigate('/renew')}><RefreshCw size={15} />Renew subscription</Button>
        {admin && <Button variant="secondary" onClick={() => setImport(true)}><Upload size={15} />Import signed license</Button>}
        <Button variant="secondary" onClick={() => setRenew(true)}><RefreshCw size={15} />Request vendor renewal</Button>
      </div>
      {publicLicense.data?.vendor.renewalInstructions && <p className="mt-3 rounded-lg bg-mist p-3 text-xs text-slate-600">{publicLicense.data.vendor.renewalInstructions}</p>}
    </Card>
    <Card className="overflow-hidden">
      <div className="border-b border-line p-5"><h2 className="font-semibold text-ink">License history</h2></div>
      {history.isLoading ? <p className="p-5 text-sm text-slate-500">Loading license history…</p> : history.isError ? <p role="alert" className="p-5 text-sm text-rose-700">{getErrorMessage(history.error)}</p> : !history.data?.length ? <p className="p-8 text-center text-sm text-slate-500">No license history found.</p> : <div className="overflow-x-auto"><table className="ui-table w-full min-w-[760px] text-left text-sm"><thead><tr className="border-b text-xs uppercase text-slate-400"><th className="p-4">Status</th><th className="p-4">Product</th><th className="p-4">Issued</th><th className="p-4">Valid from</th><th className="p-4">Expires</th><th className="p-4">Hardware ID</th></tr></thead><tbody className="divide-y">{history.data.map((x) => <tr key={x.id}><td className="p-4">{x.status}</td><td className="p-4">{x.productName ?? branding.productName}</td><td className="p-4">{fmt(x.issuedAt)}</td><td className="p-4">{fmt(x.validityStart)}</td><td className="p-4">{fmt(x.expiresAt)}</td><td className="max-w-xs truncate p-4 font-mono text-xs">{x.hwid}</td></tr>)}</tbody></table></div>}
    </Card>
    <ImportLicenseModal open={importOpen} onClose={() => setImport(false)} />
    <RenewalRequestModal open={renewOpen} onClose={() => setRenew(false)} />
  </div>;
}
