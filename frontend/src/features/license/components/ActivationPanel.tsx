import { ShieldAlert, ShieldCheck } from 'lucide-react';
import type { ActivationInfo } from '../hooks/useLicense';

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
  const tone = info.status === 'IntegrityInvalid' || info.status === 'Expired' || info.status === 'ClockRollback' || info.status === 'NoLicense'
    ? 'border-amber-300 bg-amber-50 text-amber-950' : warning ? 'border-amber-300 bg-amber-50 text-amber-950' : 'border-emerald-200 bg-emerald-50 text-emerald-900';
  return <div className={`rounded-xl border p-3 text-xs ${tone}`}>
    <div className="flex items-start gap-2">
      {info.status === 'Active' && !warning ? <ShieldCheck size={15} className="mt-0.5 shrink-0" /> : <ShieldAlert size={15} className="mt-0.5 shrink-0" />}
      <div className="min-w-0">
        <p className="font-semibold">{info.status === 'NoLicense' ? 'Activation required' : info.status === 'Grace' ? 'Grace period active' : info.status === 'Active' ? (warning ? 'License renewal due soon' : 'License active') : info.status === 'ClockRollback' ? 'System clock problem' : info.status === 'IntegrityInvalid' ? 'License integrity problem' : 'License expired'}</p>
        <p className="mt-0.5">{info.message ?? (info.expiresAt ? `Licensed to ${info.customerName ?? 'customer'} · expires ${new Date(info.expiresAt).toLocaleDateString()} · ${info.daysRemaining} day(s) remaining.` : 'No active license is installed for this machine.')}</p>
        {showContacts && <p className="mt-1 flex flex-wrap gap-x-2 gap-y-1">{contactLinks(info.vendor).map((contact) => <a key={contact.href} className="underline" href={contact.href} target="_blank" rel="noreferrer">{contact.label}</a>)}</p>}
      </div>
    </div>
  </div>;
}
