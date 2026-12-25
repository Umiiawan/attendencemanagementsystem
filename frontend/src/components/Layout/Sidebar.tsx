import { NavLink } from 'react-router-dom';
import {
  Activity, AlarmClock, CalendarCheck2, CalendarDays, ChevronLeft, ChevronRight, Clock3, DoorOpen, FileText,
  Fingerprint, Gauge, KeyRound, LayoutDashboard, RadioTower, Rocket, ScrollText, Settings, ShieldCheck, Users, X
} from 'lucide-react';
import type { ReactNode } from 'react';
import { useDialogFocus } from '../ui/useDialogFocus';
import { useAuthStore } from '../../lib/auth';

interface Item { to: string; label: string; icon: ReactNode; roles: string[] }
interface Group { title: string; items: Item[] }

const groups: Group[] = [
  { title: 'Overview', items: [
    { to: '/', label: 'Dashboard', icon: <LayoutDashboard size={17} />, roles: ['admin', 'hr', 'guard'] },
    { to: '/live', label: 'Live monitoring', icon: <Activity size={17} />, roles: ['admin', 'hr', 'guard'] }
  ] },
  { title: 'Workforce', items: [
    { to: '/employees', label: 'Employees', icon: <Fingerprint size={17} />, roles: ['admin', 'hr'] },
    { to: '/departments', label: 'Departments', icon: <Users size={17} />, roles: ['admin', 'hr'] },
    { to: '/shifts', label: 'Shifts', icon: <Clock3 size={17} />, roles: ['admin', 'hr'] },
    { to: '/attendance', label: 'Attendance', icon: <CalendarCheck2 size={17} />, roles: ['admin', 'hr', 'guard'] },
    { to: '/punch-policies', label: 'Punch policies', icon: <Gauge size={17} />, roles: ['admin', 'hr'] },
    { to: '/holiday-calendars', label: 'Holiday calendars', icon: <CalendarDays size={17} />, roles: ['admin', 'hr'] }
  ] },
  { title: 'Access control', items: [
    { to: '/devices', label: 'Devices', icon: <RadioTower size={17} />, roles: ['admin', 'guard'] },
    { to: '/device-control', label: 'Device control', icon: <Activity size={17} />, roles: ['admin', 'guard'] },
    { to: '/doors', label: 'Doors', icon: <DoorOpen size={17} />, roles: ['admin', 'guard'] },
    { to: '/access-levels', label: 'Access levels', icon: <KeyRound size={17} />, roles: ['admin', 'hr'] },
    { to: '/time-zones', label: 'Access time zones', icon: <Clock3 size={17} />, roles: ['admin'] },
    { to: '/overrides', label: 'Employee overrides', icon: <ShieldCheck size={17} />, roles: ['admin', 'hr'] },
    { to: '/alarms', label: 'Security alarms', icon: <AlarmClock size={17} />, roles: ['admin', 'guard', 'hr'] }
  ] },
  { title: 'Analytics', items: [
    { to: '/reports', label: 'Reports', icon: <FileText size={17} />, roles: ['admin', 'hr', 'guard'] },
    { to: '/audit', label: 'Audit logs', icon: <ScrollText size={17} />, roles: ['admin'] }
  ] },
  { title: 'Administration', items: [
    { to: '/users', label: 'Users and roles', icon: <Users size={17} />, roles: ['admin'] },
    { to: '/settings', label: 'System settings', icon: <Settings size={17} />, roles: ['admin'] },
    { to: '/license', label: 'License', icon: <ShieldCheck size={17} />, roles: ['admin'] },
    { to: '/diagnostics', label: 'Diagnostics', icon: <Gauge size={17} />, roles: ['admin'] },
    { to: '/network-discovery', label: 'Network discovery', icon: <RadioTower size={17} />, roles: ['admin'] },
    { to: '/setup', label: 'First-run setup', icon: <Rocket size={17} />, roles: ['admin'] }
  ] }
];

export function Sidebar({ collapsed, mobileOpen, onToggle, onCloseMobile }: {
  collapsed: boolean; mobileOpen: boolean; onToggle: () => void; onCloseMobile: () => void;
}) {
  const mobilePanel = useDialogFocus<HTMLElement>(mobileOpen, onCloseMobile);
  const role = useAuthStore((state) => state.user?.role?.toLowerCase() ?? '');
  const visible = groups
    .map((group) => ({ ...group, items: group.items.filter((item) => item.roles.includes(role)) }))
    .filter((group) => group.items.length > 0);

  const content = (collapsed: boolean) => (
    <>
      <div className={`flex h-[68px] items-center gap-3 border-b border-white/10 px-4 ${collapsed ? 'justify-center px-2' : ''}`}>
        <div className="grid h-9 w-9 shrink-0 place-items-center rounded-xl bg-accent text-white"><ShieldCheck size={18} /></div>
        {!collapsed && <div className="min-w-0"><div className="truncate text-sm font-bold tracking-wide text-white">ATTENDANCE</div>
          <div className="mt-0.5 text-[10px] uppercase tracking-[.2em] text-slate-500">Control centre</div></div>}
        <button onClick={onCloseMobile} className="ml-auto rounded-lg p-1.5 text-slate-400 hover:bg-white/10 lg:hidden" aria-label="Close navigation">
          <X size={16} />
        </button>
      </div>
      <nav className="flex-1 overflow-y-auto px-2 py-4" aria-label="Main navigation">
        {visible.map((group) => (
          <div key={group.title} className="mb-4">
            {!collapsed && <p className="px-3 pb-1.5 text-[11px] font-semibold uppercase tracking-[.10em] text-slate-400">{group.title}</p>}
            <div className="space-y-0.5">
              {group.items.map((item) => (
                <NavLink key={item.to} to={item.to} end={item.to === '/'} onClick={onCloseMobile}
                  aria-label={item.label} title={collapsed ? item.label : undefined}
                  className={({ isActive }) => `flex items-center gap-3 rounded-lg px-3 py-2 text-[13px] font-medium transition ${isActive ? 'nav-active bg-white/10 text-white' : 'text-slate-400 hover:bg-white/5 hover:text-white'} ${collapsed ? 'justify-center px-2' : ''}`}>
                  {item.icon}{!collapsed && <span className="truncate">{item.label}</span>}
                </NavLink>
              ))}
            </div>
          </div>
        ))}
      </nav>
      <div className="border-t border-white/10 p-3">
        <button onClick={onToggle} aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
          className="hidden w-full items-center justify-center gap-2 rounded-lg px-2 py-2 text-xs text-slate-400 hover:bg-white/5 hover:text-white lg:flex">
          {collapsed ? <ChevronRight size={15} /> : <><ChevronLeft size={15} />Collapse</>}
        </button>
        {!collapsed && <p className="mt-1 text-center text-[10px] text-slate-500">Attendance System v1.0</p>}
      </div>
    </>
  );

  return (
    <>
      <aside className={`app-sidebar hidden h-full shrink-0 flex-col bg-[#101a2c] text-slate-300 transition-[width] duration-200 lg:flex ${collapsed ? 'w-[68px]' : 'w-[248px]'}`}>{content(collapsed)}</aside>
      {mobileOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <div className="absolute inset-0 bg-slate-950/50" onClick={onCloseMobile} />
          <aside ref={mobilePanel} role="dialog" aria-modal="true" aria-label="Navigation" tabIndex={-1} className="app-sidebar mobile-nav absolute inset-y-0 left-0 flex w-72 flex-col bg-[#101a2c] text-slate-300 shadow-2xl">{content(false)}</aside>
        </div>
      )}
    </>
  );
}
