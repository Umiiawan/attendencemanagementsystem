import { signOut as revokeSession } from '../../lib/api';
import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { Bell, ChevronDown, LogOut, Menu, Moon, Sun, ShieldAlert, Wifi, WifiOff } from 'lucide-react';
import { useAuthStore } from '../../lib/auth';
import { useHealth } from '../../lib/hooks/useHealth';
import { useLicense } from '../../features/license/hooks/useLicense';
import { useUnreadNotificationCount } from '../../features/notifications/hooks/useNotifications';
import { NotificationFeed } from '../../features/notifications/components/NotificationFeed';
import { useSignalRStore } from '../../lib/signalr';
import { Breadcrumbs } from '../ui/PageHeader';
import { Drawer } from '../ui/Drawer';
import { useTheme } from '../../lib/theme';
import { StatusBadge } from '../ui/StatusBadge';
import { BrandLogo } from '../ui/Branding';
import { branding } from '../../lib/branding';
import { isAdminRole, userHasPermission } from '../../lib/permissions';

export function TopBar({ onOpenMobile }: { onOpenMobile: () => void }) {
  const { theme, toggle } = useTheme();
  const user = useAuthStore((state) => state.user);
  const health = useHealth();
  const admin = isAdminRole(user?.role);
  const canViewNotifications = userHasPermission(user, 'notifications.view');
  const license = useLicense(admin);
  const queryClient = useQueryClient();
  const signalR = useSignalRStore();
  const unread = useUnreadNotificationCount(canViewNotifications);
  const [clock, setClock] = useState(() => new Date());
  const [menuOpen, setMenuOpen] = useState(false);
  const [notificationsOpen, setNotificationsOpen] = useState(false);
  const menuRef = useRef<HTMLDivElement>(null);
  const menuButton = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const timer = window.setInterval(() => setClock(new Date()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    void signalR.start();
  }, [signalR]);

  useEffect(() => {
    if (signalR.isConnected && canViewNotifications) void signalR.subscribeToNotifications();
  }, [signalR.isConnected, signalR, canViewNotifications]);

  useEffect(() => {
    const connection = signalR.connection;
    if (!connection) return;
    const onNotification = () => { void queryClient.invalidateQueries({ queryKey: ['notifications'] }); };
    connection.on('DeviceNotificationCreated', onNotification);
    return () => { connection.off('DeviceNotificationCreated', onNotification); };
  }, [signalR.connection, queryClient]);
  useEffect(() => {
    function onClick(event: MouseEvent) { if (menuRef.current && !menuRef.current.contains(event.target as Node)) setMenuOpen(false); }
    function onKey(event: KeyboardEvent) { if (event.key === 'Escape' && menuRef.current?.contains(document.activeElement)) { setMenuOpen(false); menuButton.current?.focus(); } }
    document.addEventListener('keydown', onKey);
    document.addEventListener('mousedown', onClick);
    return () => { document.removeEventListener('mousedown', onClick); document.removeEventListener('keydown', onKey); };
  }, []);

  const restricted = admin && license.data?.isReadOnly;
  return (
    <>
    <header className="app-topbar flex h-[64px] shrink-0 items-center justify-between gap-3 border-b border-line bg-white px-4 sm:px-6">
      <div className="flex min-w-0 items-center gap-3">
        <button onClick={onOpenMobile} className="rounded-lg p-2 text-slate-600 hover:bg-mist lg:hidden" aria-label="Open navigation"><Menu size={18} /></button>
        <Link to="/" aria-label={`${branding.productName} home`} className="flex shrink-0 items-center gap-2 rounded-lg p-1 lg:hidden">
          <BrandLogo size={30} decorative />
          <span className="hidden text-xs font-semibold text-ink sm:block">{branding.shortName}</span>
        </Link>
        <div className="min-w-0"><Breadcrumbs /></div>
      </div>
      <div className="flex items-center gap-2 sm:gap-3">
        <span className={`hidden items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-medium sm:flex ${health.state === 'online' ? 'bg-emerald-50 text-emerald-700' : health.state === 'offline' ? 'bg-rose-50 text-rose-700' : 'bg-slate-100 text-slate-500'}`}
          title={health.checkedAt ? `Checked ${new Date(health.checkedAt).toLocaleTimeString()}` : 'Checking backend'}>
          {health.state === 'online' ? <Wifi size={13} /> : <WifiOff size={13} />}
          {health.state === 'online' ? 'Server online' : health.state === 'offline' ? 'Server offline' : 'Checking'}
        </span>
        {admin && license.data && (
          <Link to="/license" className="hidden xl:block" title={license.data.message ?? 'License status'}>
            <StatusBadge status={restricted ? 'expired' : license.data.status} label={
              restricted ? 'Read-only'
                : license.data.status === 'Active' ? `${license.data.daysRemaining}d licence`
                  : license.data.status === 'Grace' ? 'Grace period'
                    : license.data.status === 'NoLicense' ? 'Unactivated'
                      : license.data.status === 'ClockRollback' ? 'Clock error' : license.data.status
            } />
          </Link>
        )}
        <span className="hidden font-mono text-xs text-slate-500 2xl:block" aria-label="Local time">{clock.toLocaleDateString()} {clock.toLocaleTimeString()}</span>
        <button type="button" onClick={toggle} aria-label={theme === 'dark' ? 'Switch to light theme' : 'Switch to dark theme'} className="rounded-lg p-2 text-slate-600 hover:bg-mist">{theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}</button>
        {canViewNotifications && <button onClick={() => setNotificationsOpen(true)} className="relative rounded-lg p-2 text-slate-500 hover:bg-mist" aria-label={`Notifications${unread.data ? `, ${unread.data} unread` : ''}`}>
          <Bell size={18} />
          {(unread.data ?? 0) > 0 && <span className="absolute -right-0.5 -top-0.5 grid min-h-4 min-w-4 place-items-center rounded-full bg-rose-600 px-1 text-[10px] font-bold leading-4 text-white">{Math.min(unread.data ?? 0, 99)}</span>}
        </button>}
        <div className="relative" ref={menuRef}>
          <button ref={menuButton} onClick={() => setMenuOpen((value) => !value)} aria-label="User account" aria-expanded={menuOpen}
            className="flex items-center gap-2 rounded-xl border border-line px-2 py-1.5 hover:bg-mist">
            <span className="brand-soft grid h-7 w-7 place-items-center rounded-lg text-xs font-bold">{(user?.fullName ?? user?.username ?? 'U').slice(0, 1).toUpperCase()}</span>
            <span className="hidden text-left sm:block"><span className="block max-w-32 truncate text-xs font-semibold text-ink">{user?.fullName ?? user?.username}</span>
              <span className="block text-[10px] uppercase tracking-wide text-slate-500">{user?.role}</span></span>
            <ChevronDown size={14} className="text-slate-400" />
          </button>
          {menuOpen && (
            <div role="group" aria-label="Account actions" className="menu-enter absolute right-0 z-40 mt-2 w-52 rounded-xl border border-line bg-white p-1 shadow-xl">
              <div className="px-3 py-2 text-xs text-slate-500">Signed in as <span className="font-semibold text-ink">{user?.username}</span></div>
              {restricted && <Link to="/renew" className="flex items-center gap-2 rounded-lg px-3 py-2 text-sm text-amber-700 hover:bg-amber-50"><ShieldAlert size={15} />License restricted</Link>}
              <button type="button" onClick={async () => { await revokeSession(); window.location.assign('/login'); }}
                className="flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm text-rose-700 hover:bg-rose-50"><LogOut size={15} />Sign out</button>
            </div>
          )}
        </div>
      </div>
    </header>
    {canViewNotifications && <Drawer open={notificationsOpen} title="Notifications" subtitle={unread.data ? `${unread.data} unread` : 'All caught up'} onClose={() => setNotificationsOpen(false)} width="max-w-xl">
      <NotificationFeed />
    </Drawer>}
    </>
  );
}
