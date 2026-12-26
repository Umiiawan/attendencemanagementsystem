import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { CalendarClock, X } from 'lucide-react';
import { useLicense } from '../hooks/useLicense';
import { useAuthStore } from '../../../lib/auth';
import { isAdminRole } from '../../../lib/permissions';

/** 15-day warning and dismissible grace-period banner. Expired installations are routed by LicenseGate. */
export function SubscriptionBanner() {
  const user = useAuthStore((state) => state.user);
  const admin = isAdminRole(user?.role);
  const license = useLicense(admin);
  const status = license.data;
  const [dismissed, setDismissed] = useState(false);
  const dismissKey = status?.expiresAt ? `attendance.grace.dismissed.${status.expiresAt}` : 'attendance.grace.dismissed';

  useEffect(() => {
    if (typeof window === 'undefined') return;
    setDismissed(window.sessionStorage.getItem(dismissKey) === '1');
  }, [dismissKey]);

  if (!admin || !status) return null;
  const warning = status.status === 'Active' && status.daysRemaining <= (status.warningDays ?? 15);
  const grace = status.status === 'Grace';
  if (!warning && !grace) return null;
  if (grace && dismissed) return null;

  function dismiss() {
    setDismissed(true);
    try { window.sessionStorage.setItem(dismissKey, '1'); } catch { /* storage may be unavailable */ }
  }

  return <div role="status" className="flex items-start gap-3 rounded-xl border border-amber-300 bg-amber-50 p-3 text-sm text-amber-950">
    <CalendarClock size={17} className="mt-0.5 shrink-0" />
    <div className="min-w-0 flex-1">
      <p className="font-semibold">{grace ? 'Subscription grace period active' : 'Subscription renewal due soon'}</p>
      <p className="mt-0.5 text-amber-900">
        {grace
          ? status.message ?? 'The subscription has expired and the grace period is active.'
          : `The subscription expires in ${status.daysRemaining} day(s)${status.expiresAt ? ` on ${new Date(status.expiresAt).toLocaleDateString()}` : ''}.`}
      </p>
      <Link to="/renew" className="mt-1 inline-block font-semibold underline">Renew subscription</Link>
    </div>
    {grace && <button type="button" onClick={dismiss} aria-label="Dismiss renewal notice" className="rounded-lg p-1 hover:bg-amber-100"><X size={16} /></button>}
  </div>;
}
