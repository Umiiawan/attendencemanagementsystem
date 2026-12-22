import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { Bell, ChevronDown, LogOut, Menu, ShieldAlert, Wifi, WifiOff } from 'lucide-react';
import { useAuthStore } from '../../lib/auth';
import { useHealth } from '../../lib/hooks/useHealth';
import { useLicense } from '../../features/license/hooks/useLicense';
import { useUnreadNotificationCount } from '../../features/notifications/hooks/useNotifications';
import { NotificationFeed } from '../../features/notifications/components/NotificationFeed';
import { useSignalRStore } from '../../lib/signalr';
import { Breadcrumbs } from '../ui/PageHeader';
import { Drawer } from '../ui/Drawer';
import { StatusBadge } from '../ui/StatusBadge';

export function TopBar({ onOpenMobile }: { onOpenMobile: () => void }) {
  const user = useAuthStore((state) => state.user);
  const logout = useAuthStore((state) => state.logout);
  const health = useHealth();
  const license = useLicense();
  const queryClient = useQueryClient();
  const signalR = useSignalRStore();
  const unread = useUnreadNotificationCount();
  const [clock, setClock] = useState(() => new Date());
  const [menuOpen, setMenuOpen] = useState(false);
  const [notificationsOpen, setNotificationsOpen] = useState(false);
  const menuRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const timer = window.setInterval(() => setClock(new Date()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    void signalR.start();
  }, [signalR]);

  useEffect(() => {
    if (signalR.isConnected) void signalR.subscribeToNotifications();
  }, [signalR.isConnected, signalR]);

  useEffect(() => {
    const connection = signalR.connection;
    if (!connection) return;
    const onNotification = () => { void queryClient.invalidateQueries({ queryKey: ['notifications'] }); };
    connection.on('DeviceNotificationCreated', onNotification);
    return () => { connection.off('DeviceNotificationCreated', onNotification); };
  }, [signalR.connection, queryClient]);
  useEffect(() => {
    function onClick(event: MouseEvent) { if (menuRef.current && !menuRef.current.contains(event.target as Node)) setMenuOpen(false); }
    document.addEventListener('mousedown', onClick);
    return () => document.removeEventListener('mousedown', onClick);
  }, []);

  const restricted = license.data?.isReadOnly;
  return (
    <>
    <header className="flex h-[68px] shrink-0 items-center justify-between gap-3 border-b border-line bg-white px-4 sm:px-6">
      <div className="flex min-w-0 items-center gap-3">
        <button onClick={onOpenMobile} className="rounded-lg p-2 text-slate-600 hover:bg-mist lg:hidden" aria-label="Open navigation"><Menu size={18} /></button>
        <div className="min-w-0"><Breadcrumbs /></div>
      </div>
      <div className="flex items-center gap-2 sm:gap-3">
        <span className={`hidden items-center gap-1.5 rounded-full px-2.5 py-1 text-xs font-medium sm:flex ${health.state === 'online' ? 'bg-emerald-50 text-emerald-700' : health.state === 'offline' ? 'bg-rose-50 text-rose-700' : 'bg-slate-100 text-slate-500'}`}
          title={health.checkedAt ? `Checked ${new Date(health.checkedAt).toLocaleTimeString()}` : 'Checking backend'}>
          {health.state === 'online' ? <Wifi size={13} /> : <WifiOff size={13} />}
          {health.state === 'online' ? 'Server online' : health.state === 'offline' ? 'Server offline' : 'Checking'}
        </span>
        {license.data && (
          <Link to="/license" className="hidden sm:block" title={license.data.message ?? 'License status'}>
            <StatusBadge status={restricted ? 'expired' : license.data.status} label={
              restricted ? 'Read-only'
                : license.data.status === 'Active' ? `${license.data.daysRemaining}d licence`
                  : license.data.status === 'Grace' ? 'Grace period'
                    : license.data.status === 'NoLicense' ? 'Unactivated'
                      : license.data.status === 'ClockRollback' ? 'Clock error' : license.data.status
            } />
          </Link>
        )}
        <span className="hidden font-mono text-xs text-slate-500 md:block" aria-label="Server time zone display">{clock.toLocaleDateString()} {clock.toLocaleTimeString()}</span>
        <button onClick={() => setNotificationsOpen(true)} className="relative rounded-lg p-2 text-slate-500 hover:bg-mist" aria-label={`Notifications${unread.data ? `, ${unread.data} unread` : ''}`}>
          <Bell size={18} />
          {(unread.data ?? 0) > 0 && <span className="absolute -right-0.5 -top-0.5 grid min-h-4 min-w-4 place-items-center rounded-full bg-rose-600 px-1 text-[10px] font-bold leading-4 text-white">{Math.min(unread.data ?? 0, 99)}</span>}
        </button>
        <div className="relative" ref={menuRef}>
          <button onClick={() => setMenuOpen((value) => !value)} aria-haspopup="menu" aria-expanded={menuOpen}
            className="flex items-center gap-2 rounded-xl border border-line px-2 py-1.5 hover:bg-mist">
            <span className="grid h-7 w-7 place-items-center rounded-lg bg-blue-50 text-xs font-bold text-blue-700">{(user?.fullName ?? user?.username ?? 'U').slice(0, 1).toUpperCase()}</span>
            <span className="hidden text-left sm:block"><span className="block max-w-32 truncate text-xs font-semibold text-ink">{user?.fullName ?? user?.username}</span>
              <span className="block text-[10px] uppercase tracking-wide text-slate-500">{user?.role}</span></span>
            <ChevronDown size={14} className="text-slate-400" />
          </button>
          {menuOpen && (
            <div role="menu" className="absolute right-0 z-40 mt-2 w-52 rounded-xl border border-line bg-white p-1 shadow-xl">
              <div className="px-3 py-2 text-xs text-slate-500">Signed in as <span className="font-semibold text-ink">{user?.username}</span></div>
              {restricted && <Link to="/license" role="menuitem" className="flex items-center gap-2 rounded-lg px-3 py-2 text-sm text-amber-700 hover:bg-amber-50"><ShieldAlert size={15} />License restricted</Link>}
              <button role="menuitem" onClick={() => { logout(); window.location.assign('/login'); }}
                className="flex w-full items-center gap-2 rounded-lg px-3 py-2 text-left text-sm text-rose-700 hover:bg-rose-50"><LogOut size={15} />Sign out</button>
            </div>
          )}
        </div>
      </div>
    </header>
    <Drawer open={notificationsOpen} title="Notifications" subtitle={unread.data ? `${unread.data} unread` : 'All caught up'} onClose={() => setNotificationsOpen(false)} width="max-w-xl">
      <NotificationFeed />
    </Drawer>
    </>
  );
}
