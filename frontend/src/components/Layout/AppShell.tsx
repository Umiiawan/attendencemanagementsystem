import { Suspense, useEffect, useRef, useState } from 'react';
import { Outlet, useLocation } from 'react-router-dom';
import { Sidebar } from './Sidebar';
import { TopBar } from './TopBar';
import { RestrictedModeBanner } from '../../features/license/components/RestrictedModeBanner';
import { SubscriptionBanner } from '../../features/license/components/SubscriptionBanner';
import { LicenseGate } from '../LicenseGate';
import { Spinner } from '../ui/primitives';

const collapseKey = 'attendance.sidebar.collapsed';

export function AppShell() {
  const [collapsed, setCollapsed] = useState(() => {
    try { return localStorage.getItem(collapseKey) === '1'; } catch { return false; }
  });
  const [mobileOpen, setMobileOpen] = useState(false);
  const mainRef = useRef<HTMLElement>(null);
  const location = useLocation();
  useEffect(() => { setMobileOpen(false); mainRef.current?.scrollTo({ top: 0 }); }, [location.pathname]);
  function toggleSidebar() {
    setCollapsed((value) => {
      const next = !value;
      try { localStorage.setItem(collapseKey, next ? '1' : '0'); } catch { /* preference still applies for this session */ }
      return next;
    });
  }
  return (
    <div className="app-shell flex h-dvh overflow-hidden bg-mist">
      <a className="skip-link" href="#main-content">Skip to content</a>
      <Sidebar collapsed={collapsed} mobileOpen={mobileOpen} onToggle={toggleSidebar} onCloseMobile={() => setMobileOpen(false)} />
      <div className="flex min-w-0 flex-1 flex-col">
        <TopBar onOpenMobile={() => setMobileOpen(true)} />
        <main id="main-content" tabIndex={-1} ref={mainRef} className="min-w-0 flex-1 overflow-y-auto overflow-x-hidden px-4 py-5 sm:px-6 lg:px-8">
          <div className="mx-auto max-w-[1600px] space-y-5">
            <SubscriptionBanner />
            <RestrictedModeBanner />
            <LicenseGate><Suspense fallback={<div role="status" className="flex min-h-48 items-center justify-center"><Spinner label="Loading page" /></div>}><Outlet /></Suspense></LicenseGate>
          </div>
        </main>
      </div>
    </div>
  );
}
