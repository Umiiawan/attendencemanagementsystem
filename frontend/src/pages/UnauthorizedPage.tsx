import { signOut as revokeSession } from '../lib/api';
import { Link } from 'react-router-dom';
import { ShieldAlert } from 'lucide-react';
import { BrandLogo } from '../components/ui/Branding';
import { ThemeButton } from '../components/ui/ThemeButton';
import { useAuthStore } from '../lib/auth';
import { branding } from '../lib/branding';

export function UnauthorizedPage() {
  const user = useAuthStore((state) => state.user);
  return (
    <div className="grid min-h-screen place-items-center bg-mist px-5 py-12">
      <div className="absolute right-5 top-5"><ThemeButton /></div>
      <div className="w-full max-w-lg">
        <div className="mb-6 flex items-center gap-3">
          <BrandLogo size={48} decorative />
          <div>
            <p className="font-bold text-ink">{branding.productName}</p>
            <p className="text-xs text-slate-500">{branding.clientBrand}</p>
          </div>
        </div>
        <div className="surface-card rounded-xl border border-line bg-white p-6 shadow-panel">
          <span className="brand-soft grid h-11 w-11 place-items-center rounded-xl"><ShieldAlert size={20} /></span>
          <h1 className="mt-4 text-2xl font-semibold tracking-tight text-ink">You do not have access to this area</h1>
          <p className="mt-2 text-sm text-slate-600">
            Your account{user?.role ? ` (${user.role})` : ''} is signed in, but this module is not available to your role.
            Ask an administrator if you need additional access.
          </p>
          <div className="mt-6 flex flex-wrap gap-2">
            <Link to="/" className="ui-button ui-button-primary inline-flex items-center rounded-lg px-4 py-2.5 text-sm font-semibold">Back to dashboard</Link>
            <button type="button" onClick={async () => { await revokeSession(); window.location.assign('/login'); }} className="ui-button ui-button-secondary inline-flex items-center rounded-lg px-4 py-2.5 text-sm font-semibold">Sign out</button>
          </div>
        </div>
        <p className="mt-4 text-xs text-slate-500">{branding.legalCopyright}</p>
      </div>
    </div>
  );
}
