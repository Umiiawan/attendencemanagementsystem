import { useEffect, useState } from 'react';
import { Outlet, useLocation } from 'react-router-dom';
import { Sidebar } from './Sidebar';
import { TopBar } from './TopBar';
import { RestrictedModeBanner } from '../../features/license/components/RestrictedModeBanner';
import { SubscriptionBanner } from '../../features/license/components/SubscriptionBanner';
import { LicenseGate } from '../LicenseGate';

export function AppShell() {
  const [collapsed, setCollapsed] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);
  const location = useLocation();
  useEffect(() => { setMobileOpen(false); window.scrollTo({ top: 0 }); }, [location.pathname]);
  return (
    <div className="flex h-screen min-h-[600px] overflow-hidden bg-mist">
      <Sidebar collapsed={collapsed} mobileOpen={mobileOpen} onToggle={() => setCollapsed((value) => !value)} onCloseMobile={() => setMobileOpen(false)} />
      <div className="flex min-w-0 flex-1 flex-col">
        <TopBar onOpenMobile={() => setMobileOpen(true)} />
        <main className="flex-1 overflow-y-auto px-4 py-5 sm:px-6 lg:px-8">
          <div className="mx-auto max-w-[1500px] space-y-5">
            <SubscriptionBanner />
            <RestrictedModeBanner />
            <LicenseGate><Outlet /></LicenseGate>
          </div>
        </main>
      </div>
    </div>
  );
}
