import type { ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { branding } from '../../lib/branding';

export const routeTitles: Record<string, string> = {
  '/': 'Dashboard', '/live': 'Live monitoring', '/employees': 'Employees', '/departments': 'Departments',
  '/shifts': 'Shifts', '/attendance': 'Attendance', '/punch-policies': 'Punch policies',
  '/holiday-calendars': 'Holiday calendars', '/devices': 'Devices', '/device-control': 'Device control', '/doors': 'Doors',
  '/access-levels': 'Access levels', '/time-zones': 'Access time zones', '/overrides': 'Employee overrides',
  '/alarms': 'Security alarms', '/reports': 'Reports', '/audit': 'Audit logs', '/users': 'Users and roles',
  '/setup': 'First-run setup', '/settings': 'System settings', '/license': 'License', '/diagnostics': 'Diagnostics', '/network-discovery': 'Network discovery',
  '/login': 'Sign in', '/onboarding': 'First-run setup', '/renew': 'Subscription renewal', '/unauthorized': 'Not authorized'
};

export function Breadcrumbs() {
  const { pathname } = useLocation();
  const current = routeTitles[pathname] ?? branding.shortName;
  return (
    <nav aria-label="Breadcrumb" className="text-xs text-slate-500">
      <ol className="flex items-center gap-1.5">
        <li className="hidden sm:block">Workspace</li>
        <li aria-hidden="true" className="hidden text-slate-300 sm:block">/</li>
        <li aria-current="page" className="font-medium text-slate-700">{current}</li>
      </ol>
    </nav>
  );
}

export function PageHeader({ title, description, actions }: { title: string; description?: string; actions?: ReactNode }) {
  return (
    <header className="page-heading flex flex-wrap items-end justify-between gap-3 pb-1">
      <div className="min-w-0">
        <h1 className="text-2xl font-bold tracking-tight text-ink sm:text-[28px]">{title}</h1>
        {description && <p className="mt-1 text-sm text-slate-500">{description}</p>}
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </header>
  );
}
