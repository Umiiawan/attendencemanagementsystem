import { NavLink } from 'react-router-dom';
import {
  Activity, AlarmClock, CalendarCheck2, CalendarDays, ChevronLeft, ChevronRight, Clock3, DoorOpen, FileText,
  Fingerprint, Gauge, KeyRound, LayoutDashboard, RadioTower, Rocket, ScrollText, Settings, ShieldCheck, Users, X
} from 'lucide-react';
import type { ReactNode } from 'react';
import { useDialogFocus } from '../ui/useDialogFocus';
import { Tooltip } from '../ui/primitives';
import { useAuthStore } from '../../lib/auth';
import { BrandLogo, BrandLockup } from '../ui/Branding';
import { branding } from '../../lib/branding';
import { appVersion } from '../../lib/version';
import { isAdminRole, userHasAnyPermission } from '../../lib/permissions';

interface Item { to: string; label: string; icon: ReactNode; adminOnly?: boolean; anyOf?: string[] }
interface Group { title: string; items: Item[] }

const DEVICE_VIEWS = ['devices.view', 'devices.sync', 'devices.discovery', 'devices.mapping'];
const ATTENDANCE_VIEWS = ['attendance.daily.view', 'attendance.monthly.view', 'attendance.raw.view', 'attendance.quarantine.view'];

const groups: Group[] = [
  { title: 'Overview', items: [
    { to: '/', label: 'Dashboard', icon: <LayoutDashboard size={17} />, anyOf: ['dashboard.view'] },
    { to: '/live', label: 'Live monitoring', icon: <Activity size={17} />, anyOf: ['live.view'] }
  ] },
  { title: 'Workforce', items: [
    { to: '/employees', label: 'Employees', icon: <Fingerprint size={17} />, anyOf: ['employees.view'] },
    { to: '/departments', label: 'Departments', icon: <Users size={17} />, anyOf: ['departments.view'] },
    { to: '/shifts', label: 'Shifts', icon: <Clock3 size={17} />, anyOf: ['shifts.view'] },
    { to: '/attendance', label: 'Attendance', icon: <CalendarCheck2 size={17} />, anyOf: ATTENDANCE_VIEWS },
    { to: '/punch-policies', label: 'Punch policies', icon: <Gauge size={17} />, anyOf: ['punch-policies.view'] },
    { to: '/holiday-calendars', label: 'Holiday calendars', icon: <CalendarDays size={17} />, anyOf: ['holiday-calendars.view'] }
  ] },
  { title: 'Access control', items: [
    { to: '/devices', label: 'Devices', icon: <RadioTower size={17} />, anyOf: DEVICE_VIEWS },
    { to: '/device-control', label: 'Device control', icon: <Activity size={17} />, anyOf: DEVICE_VIEWS },
    { to: '/doors', label: 'Doors', icon: <DoorOpen size={17} />, adminOnly: true },
    { to: '/access-levels', label: 'Access levels', icon: <KeyRound size={17} />, adminOnly: true },
    { to: '/time-zones', label: 'Access time zones', icon: <Clock3 size={17} />, adminOnly: true },
    { to: '/overrides', label: 'Employee overrides', icon: <ShieldCheck size={17} />, adminOnly: true },
    { to: '/alarms', label: 'Security alarms', icon: <AlarmClock size={17} />, adminOnly: true }
  ] },
  { title: 'Analytics', items: [
    { to: '/reports', label: 'Reports', icon: <FileText size={17} />, anyOf: ['reports.view', 'reports.export'] },
    { to: '/audit', label: 'Audit logs', icon: <ScrollText size={17} />, adminOnly: true }
  ] },
  { title: 'Administration', items: [
    { to: '/users', label: 'Users and roles', icon: <Users size={17} />, adminOnly: true },
    { to: '/settings', label: 'System settings', icon: <Settings size={17} />, adminOnly: true },
    { to: '/license', label: 'License', icon: <ShieldCheck size={17} />, adminOnly: true },
    { to: '/diagnostics', label: 'Diagnostics', icon: <Gauge size={17} />, adminOnly: true },
    { to: '/network-discovery', label: 'Network discovery', icon: <RadioTower size={17} />, anyOf: ['devices.discovery'] },
    { to: '/setup', label: 'First-run setup', icon: <Rocket size={17} />, adminOnly: true }
  ] }
];

export function Sidebar({ collapsed, mobileOpen, onToggle, onCloseMobile }: {
  collapsed: boolean; mobileOpen: boolean; onToggle: () => void; onCloseMobile: () => void;
}) {
  const mobilePanel = useDialogFocus<HTMLElement>(mobileOpen, onCloseMobile);
  const user = useAuthStore((state) => state.user);
  const admin = isAdminRole(user?.role);
  const visible = groups
    .map((group) => ({ ...group, items: group.items.filter((item) => admin || (!item.adminOnly && (!item.anyOf || userHasAnyPermission(user, item.anyOf)))) }))
    .filter((group) => group.items.length > 0);

  const content = (collapsed: boolean) => (
    <>
      <div className={`flex h-[76px] items-center gap-3 border-b border-white/10 px-4 ${collapsed ? 'justify-center px-2' : ''}`}>
        {collapsed ? <BrandLogo size={48} /> : <BrandLockup size={48} tone="dark" />}
        <button onClick={onCloseMobile} className="ml-auto rounded-lg p-1.5 text-slate-400 hover:bg-white/10 lg:hidden" aria-label="Close navigation">
          <X size={16} />
        </button>
      </div>
      <nav className="flex-1 overflow-y-auto px-2 py-4" aria-label="Main navigation">
        {visible.map((group) => (
          <div key={group.title} role="group" aria-label={group.title} className="mb-4">
            {!collapsed && <p className="px-3 pb-1.5 text-[11px] font-semibold uppercase tracking-[.10em] text-slate-400">{group.title}</p>}
            <div className="space-y-0.5">
              {group.items.map((item) => {
                const link = (
                  <NavLink to={item.to} end={item.to === '/'} onClick={onCloseMobile}
                    aria-label={item.label}
                    className={({ isActive }) => `flex items-center gap-3 rounded-lg px-3 py-2 text-[13px] font-medium transition ${isActive ? 'nav-active text-white' : 'text-slate-400 hover:bg-white/5 hover:text-white'} ${collapsed ? 'w-full justify-center px-2' : ''}`}>
                    {item.icon}{!collapsed && <span className="truncate">{item.label}</span>}
                  </NavLink>
                );
                return collapsed
                  ? <Tooltip key={item.to} text={item.label} className="w-full">{link}</Tooltip>
                  : <span key={item.to} className="block">{link}</span>;
              })}
            </div>
          </div>
        ))}
      </nav>
      <div className="border-t border-white/10 p-3">
        <button onClick={onToggle} aria-label={collapsed ? 'Expand sidebar' : 'Collapse sidebar'}
          className="hidden w-full items-center justify-center gap-2 rounded-lg px-2 py-2 text-xs text-slate-400 hover:bg-white/5 hover:text-white lg:flex">
          {collapsed ? <ChevronRight size={15} /> : <><ChevronLeft size={15} />Collapse</>}
        </button>
        {!collapsed && <p className="mt-1 text-center text-[10px] text-slate-500">{branding.shortName} v{appVersion}</p>}
      </div>
    </>
  );

  return (
    <>
      <aside className={`app-sidebar hidden h-full shrink-0 flex-col transition-[width] duration-200 lg:flex ${collapsed ? 'w-[68px]' : 'w-[248px]'}`}>{content(collapsed)}</aside>
      {mobileOpen && (
        <div className="fixed inset-0 z-50 lg:hidden">
          <div className="absolute inset-0 bg-slate-950/50" onClick={onCloseMobile} />
          <aside ref={mobilePanel} role="dialog" aria-modal="true" aria-label="Navigation" tabIndex={-1} className="app-sidebar mobile-nav absolute inset-y-0 left-0 flex w-72 flex-col shadow-2xl">{content(false)}</aside>
        </div>
      )}
    </>
  );
}
