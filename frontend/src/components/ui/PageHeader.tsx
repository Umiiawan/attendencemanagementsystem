import type { ReactNode } from 'react';
import { useLocation } from 'react-router-dom';

const labels: Record<string, string> = {
  '/': 'Overview', '/live': 'Live monitoring', '/employees': 'Employees', '/departments': 'Departments',
  '/shifts': 'Shifts', '/attendance': 'Attendance', '/punch-policies': 'Punch policies',
  '/holiday-calendars': 'Holiday calendars', '/devices': 'Devices', '/device-control': 'Device control', '/doors': 'Doors',
  '/access-levels': 'Access levels', '/time-zones': 'Access time zones', '/overrides': 'Employee overrides',
  '/alarms': 'Security alarms', '/reports': 'Reports', '/audit': 'Audit logs', '/users': 'Users and roles',
  '/settings': 'System settings', '/license': 'License', '/diagnostics': 'Diagnostics', '/network-discovery': 'Network discovery'
};

export function Breadcrumbs() {
  const { pathname } = useLocation();
  const current = labels[pathname] ?? 'Attendance system';
  return (
    <nav aria-label="Breadcrumb" className="text-xs text-slate-500">
      <ol className="flex items-center gap-1.5">
        <li>Control centre</li>
        <li aria-hidden="true" className="text-slate-300">/</li>
        <li aria-current="page" className="font-medium text-slate-700">{current}</li>
      </ol>
    </nav>
  );
}

export function PageHeader({ title, description, actions }: { title: string; description?: string; actions?: ReactNode }) {
  return (
    <header className="flex flex-wrap items-end justify-between gap-3 pb-1">
      <div>
        {description && <p className="text-sm text-slate-500">{description}</p>}
        <h1 className="mt-1 text-2xl font-semibold tracking-tight text-ink">{title}</h1>
      </div>
      {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
    </header>
  );
}
