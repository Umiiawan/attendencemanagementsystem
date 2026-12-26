import { useEffect, type ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useLicenseAccess } from '../features/license/hooks/useLicense';
import { useAuthStore } from '../lib/auth';
import { isAdminRole } from '../lib/permissions';
import { BrandLogo } from './ui/Branding';
import { branding } from '../lib/branding';

const ALLOWED_WHEN_RESTRICTED = ['/renew', '/reports', '/attendance', '/alarms', '/license', '/diagnostics'];

/** Backend enforcement is authoritative; this gate simply shows the renewal screen immediately after login. */
export function LicenseGate({ children }: { children: ReactNode }) {
  const location = useLocation();
  const navigate = useNavigate();
  const user = useAuthStore((state) => state.user);
  const admin = isAdminRole(user?.role);
  const access = useLicenseAccess();
  const restricted = Boolean(access.data?.isRestricted);
  const allowed = ALLOWED_WHEN_RESTRICTED.some((path) => location.pathname === path || location.pathname.startsWith(`${path}/`));

  useEffect(() => {
    if (restricted && admin && !allowed) navigate('/renew', { replace: true });
  }, [restricted, admin, allowed, navigate]);

  if (access.isLoading) {
    return <div className="grid min-h-[60vh] place-items-center p-6">
      <div role="status" className="flex flex-col items-center gap-3 text-center">
        <BrandLogo size={72} decorative />
        <p className="text-sm font-semibold text-ink">{branding.productName}</p>
        <p className="text-xs text-slate-500">Checking license status…</p>
      </div>
    </div>;
  }
  if (restricted && admin && !allowed) return null;
  return <>{children}</>;
}
