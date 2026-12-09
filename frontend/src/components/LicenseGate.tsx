import { useEffect, type ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useLicense } from '../features/license/hooks/useLicense';

const ALLOWED_WHEN_RESTRICTED = ['/renew', '/reports', '/attendance', '/alarms', '/license', '/diagnostics'];

/** Backend enforcement is authoritative; this gate simply shows the renewal screen immediately after login. */
export function LicenseGate({ children }: { children: ReactNode }) {
  const location = useLocation();
  const navigate = useNavigate();
  const license = useLicense();
  const restricted = Boolean(license.data?.isExpired || license.data?.isReadOnly || license.data?.status === 'NoLicense');
  const allowed = ALLOWED_WHEN_RESTRICTED.some((path) => location.pathname === path || location.pathname.startsWith(`${path}/`));

  useEffect(() => {
    if (restricted && !allowed) navigate('/renew', { replace: true });
  }, [restricted, allowed, navigate]);

  if (restricted && !allowed) return null;
  return <>{children}</>;
}
