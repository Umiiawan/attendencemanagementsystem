import { useMemo } from 'react';
import { Link } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlarmClock, ArrowDownRight, ArrowUpRight, CalendarDays, MonitorSmartphone, DoorOpen, Fingerprint, RadioTower, RefreshCw, Users } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { useHub } from '../lib/hooks/useHub';
import { formatDateTime, formatTime, localDate, statusLabel } from '../lib/format';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Kpi } from '../components/ui/Kpi';
import { PageHeader } from '../components/ui/PageHeader';
import { StatusBadge } from '../components/ui/StatusBadge';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../components/ui/primitives';
import { useLicense } from '../features/license/hooks/useLicense';
import type { Alarm, AttendanceDashboard, AttendanceLog, DeviceRow, Door, DoorEvent, Page } from '../lib/types';

export function DashboardPage() {
  const role = useAuthStore((state) => state.user?.role ?? '');
  const canSeeDevices = ['admin', 'guard'].includes(role.toLowerCase());
  const queryClient = useQueryClient();
  const today = localDate();
  const days = useMemo(() => Array.from({ length: 7 }, (_, index) => {
    const date = new Date(`${today}T00:00:00`);
    date.setDate(date.getDate() - (6 - index));
    return localDate(date);
  }), [today]);

  const employees = useQuery({ queryKey: ['dash', 'employees'], queryFn: async () => (await api.get<Page<{ id: string }>>('/employees', { params: { page: 1, pageSize: 1 } })).data });
  const devices = useQuery({ queryKey: ['dash', 'devices'], queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const doors = useQuery({ queryKey: ['dash', 'doors'], queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const attendance = useQuery({
    queryKey: ['dash', 'attendance', days.join()],
    queryFn: async () => (await api.get<AttendanceDashboard>('/attendance/dashboard', { params: { from: days[0], to: today } })).data
  });
  const alarms = useQuery({ queryKey: ['dash', 'alarms'], queryFn: async () => (await api.get<Page<Alarm>>('/door-events/alarms', { params: { acknowledged: false, page: 1, pageSize: 5 } })).data });
  const events = useQuery({ queryKey: ['dash', 'events'], queryFn: async () => (await api.get<Page<DoorEvent>>('/door-events', { params: { page: 1, pageSize: 8 } })).data });
  const license = useLicense();

  const hubState = useHub<unknown>('/ws/attendance', {
    PunchReceived: () => void queryClient.invalidateQueries({ queryKey: ['dash'] }),
    SummaryUpdated: () => void queryClient.invalidateQueries({ queryKey: ['dash'] })
  });
  useHub<unknown>('/ws/doors', {
    DoorEventReceived: () => void queryClient.invalidateQueries({ queryKey: ['dash'] }),
    AlarmRaised: () => void queryClient.invalidateQueries({ queryKey: ['dash'] })
  });

  const todaySummary = attendance.data?.days.find((day) => day.date === today);
  const present = todaySummary?.present ?? 0;
  const absent = todaySummary?.absent ?? 0;
  const late = todaySummary?.late ?? 0;
  const early = todaySummary?.earlyDepartures ?? 0;
  const incomplete = todaySummary?.incomplete ?? 0;
  const deviceItems = devices.data?.items ?? [];
  const online = deviceItems.filter((device) => device.status === 'online').length;
  const offline = deviceItems.filter((device) => device.status === 'offline' || device.status === 'error').length;
  const lastSync = deviceItems.reduce<string | null>((latest, device) => {
    if (!device.lastSyncAt) return latest;
    return !latest || new Date(device.lastSyncAt) > new Date(latest) ? device.lastSyncAt : latest;
  }, null);
  const pendingAlarms = alarms.data?.total ?? 0;
  const error = attendance.error ?? devices.error ?? doors.error ?? alarms.error;
  const loading = attendance.isLoading || devices.isLoading;
  const trendRows = attendance.data?.days ?? [];
  const byDepartment = (attendance.data?.departments ?? []).slice(0, 5).map((row) => [row.department, { present: row.present, total: row.total }] as const);
  const maxTrend = Math.max(1, ...trendRows.map((day) => Math.max(day.present + day.absent, day.late)));

  return (
    <div className="space-y-5">
      <PageHeader title="Operations dashboard" description={`${today} · installation time zone ${license.data ? 'from settings' : 'unknown'}`}
        actions={<>
          <Button variant="secondary" onClick={() => { void queryClient.invalidateQueries(); }}><RefreshCw size={15} />Refresh</Button>
          <Link to="/attendance"><Button><CalendarDays size={15} />Attendance</Button></Link>
        </>} />

      {error && <ErrorState message={getErrorMessage(error)} onRetry={() => void queryClient.invalidateQueries()} />}
      {license.data?.isReadOnly && <div className="rounded-xl border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900">{license.data.message ?? 'License restricted: management actions are disabled.'}</div>}

      <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Kpi label="Employees" value={employees.data?.total ?? '—'} hint="Active directory" icon={<Users size={18} />} loading={employees.isLoading} tone="blue" />
        <Kpi label="Present today" value={present} hint={`${absent} absent · ${late} late`} icon={<Fingerprint size={18} />} loading={loading} tone="green" />
        <Kpi label="Incomplete punches" value={incomplete} hint={`${early} early departures`} icon={<AlarmClock size={18} />} loading={loading} tone="amber" />
        <Kpi label="Unresolved alarms" value={pendingAlarms} hint="Requires acknowledgement" icon={<DoorOpen size={18} />} loading={alarms.isLoading} tone={pendingAlarms > 0 ? 'red' : 'violet'} />
      </section>

      <section className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <Kpi label="Devices online" value={`${online}/${deviceItems.length}`} hint={`${offline} offline or error`} icon={<RadioTower size={18} />} loading={devices.isLoading} tone="blue" />
        <Kpi label="Doors" value={doors.data?.length ?? '—'} hint="Configured entry points" icon={<DoorOpen size={18} />} loading={doors.isLoading} tone="violet" />
        <Kpi label="Realtime" value={hubState === 'connected' ? 'Live' : hubState === 'reconnecting' ? 'Reconnecting' : 'Offline'} hint="SignalR attendance stream" icon={<MonitorSmartphone size={18} />} tone={hubState === 'connected' ? 'green' : 'amber'} />
        <Kpi label="Last device sync" value={lastSync ? formatTime(lastSync) : '—'} hint={lastSync ? formatDateTime(lastSync) : 'No successful sync recorded'} icon={<RefreshCw size={18} />} loading={devices.isLoading} tone="blue" />
      </section>

      <section className="grid gap-4 xl:grid-cols-[1.4fr_.9fr]">
        <Card>
          <SectionTitle title="Attendance trend · last 7 days" action={<Link to="/reports" className="text-xs font-semibold text-accent">Reports</Link>} />
          {attendance.isLoading ? <div className="p-4"><Skeleton rows={4} /></div>
            : attendance.isError ? <div className="p-4"><ErrorState message={getErrorMessage(attendance.error)} onRetry={() => void attendance.refetch()} /></div>
            : <div className="p-4">
              <div className="flex h-40 items-stretch gap-2">
                {trendRows.map((day) => (
                  <div key={day.date} className="flex flex-1 flex-col items-center gap-1">
                    <div className="flex w-full flex-1 flex-col justify-end gap-0.5" title={`${day.date}: ${day.present} present, ${day.absent} absent, ${day.late} late`}>
                      <div className="w-full rounded-t bg-emerald-400" style={{ height: `${(day.present / maxTrend) * 100}%` }} />
                      <div className="w-full bg-amber-300" style={{ height: `${(day.late / maxTrend) * 100}%` }} />
                      <div className="w-full bg-slate-200" style={{ height: `${(day.absent / maxTrend) * 100}%` }} />
                    </div>
                    <span className="text-[10px] text-slate-500">{day.date.slice(5)}</span>
                  </div>
                ))}
              </div>
              <div className="mt-3 flex flex-wrap gap-3 text-xs text-slate-500">
                <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-emerald-400" />Present</span>
                <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-amber-300" />Late</span>
                <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-slate-200" />Absent</span>
              </div>
            </div>}
        </Card>
        <Card>
          <SectionTitle title="Department attendance" />
          {loading ? <Skeleton rows={4} /> : byDepartment.length === 0 ? <EmptyState title="No attendance rows today" description="Rows appear once employees have a shift and punches are processed." /> : (
            <ul className="divide-y divide-line">
              {byDepartment.map(([name, value]) => (
                <li key={name} className="flex items-center justify-between gap-3 px-4 py-2.5 text-sm">
                  <span className="truncate text-slate-700">{name}</span>
                  <span className="flex items-center gap-2 text-slate-500"><span className="font-semibold text-ink">{value.present}/{value.total}</span>
                    <span className="h-1.5 w-16 overflow-hidden rounded-full bg-slate-100"><span className="block h-full bg-accent" style={{ width: `${(value.present / Math.max(1, value.total)) * 100}%` }} /></span></span>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </section>

      <section className="grid gap-4 xl:grid-cols-2">
        <Card>
          <SectionTitle title="Recent access events" action={<Link to="/live" className="text-xs font-semibold text-accent">Live monitor</Link>} />
          {events.isLoading ? <Skeleton rows={4} /> : events.isError ? <div className="p-4"><ErrorState message={getErrorMessage(events.error)} /></div>
            : (events.data?.items.length ?? 0) === 0 ? <EmptyState title="No access events yet" description="Events appear when a device reports them to the worker." /> : (
              <ul className="divide-y divide-line">
                {events.data!.items.slice(0, 6).map((event) => (
                  <li key={event.id} className="flex items-center gap-3 px-4 py-2.5">
                    <span className={`h-2 w-2 rounded-full ${event.result === 'granted' ? 'bg-emerald-500' : event.result === 'denied' ? 'bg-rose-500' : 'bg-amber-500'}`} />
                    <div className="min-w-0 flex-1"><p className="truncate text-sm text-ink">{event.employeeName ?? 'Unknown badge'} · {event.doorName ?? 'Unassigned door'}</p>
                      <p className="text-xs text-slate-500">{statusLabel(event.result)}{event.reason ? ` · ${event.reason}` : ''}</p></div>
                    <time className="text-xs text-slate-400">{formatTime(event.eventTime)}</time>
                  </li>
                ))}
              </ul>
            )}
        </Card>
        <Card>
          <SectionTitle title="Recent punches" action={<Link to="/attendance" className="text-xs font-semibold text-accent">Attendance</Link>} />
          <RecentPunches />
        </Card>
      </section>

      <section className="grid gap-4 xl:grid-cols-2">
        {canSeeDevices && (
          <Card>
            <SectionTitle title="Device health" action={<Link to="/devices" className="text-xs font-semibold text-accent">Manage</Link>} />
            {devices.isLoading ? <Skeleton rows={3} /> : deviceItems.length === 0 ? <EmptyState title="No devices configured" /> : (
              <div className="divide-y divide-line">
                {deviceItems.slice(0, 5).map((device) => (
                  <div key={device.id} className="flex items-center gap-3 px-4 py-2.5">
                    <RadioTower size={16} className={device.status === 'online' ? 'text-emerald-600' : 'text-slate-400'} />
                    <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium text-ink">{device.name}</p>
                      <p className="text-xs text-slate-500">{device.brand} · {device.ipAddress}:{device.port}{device.lastError ? ` · ${device.lastError}` : ''}</p></div>
                    <StatusBadge status={device.isEnabled ? device.status : 'disabled'} />
                  </div>
                ))}
              </div>
            )}
          </Card>
        )}
        <Card>
          <SectionTitle title="Active alarms" action={<Link to="/alarms" className="text-xs font-semibold text-accent">Open centre</Link>} />
          {alarms.isLoading ? <Skeleton rows={3} /> : (alarms.data?.items.length ?? 0) === 0 ? <EmptyState title="No unresolved alarms" description="Forced-open and held-open alarms appear here." /> : (
            <ul className="divide-y divide-line">
              {alarms.data!.items.map((alarm) => (
                <li key={alarm.id} className="flex items-center gap-3 px-4 py-2.5">
                  <ArrowUpRight size={15} className="text-rose-600" />
                  <div className="min-w-0 flex-1"><p className="truncate text-sm text-ink">{alarm.doorName ?? 'Door'} · {statusLabel(alarm.result)}</p>
                    <p className="text-xs text-slate-500">{alarm.reason ?? 'No reason recorded'} · {formatDateTime(alarm.eventTime)}</p></div>
                  <span className="rounded-full bg-rose-50 px-2 py-0.5 text-[10px] font-semibold text-rose-700">unresolved</span>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </section>

      <Card className="p-4">
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2 text-xs text-slate-500">
          <span className="font-semibold text-slate-700">Quick actions</span>
          <Link to="/attendance" className="hover:text-accent">Recompute attendance</Link>
          <Link to="/devices" className="hover:text-accent">Sync a device</Link>
          <Link to="/alarms" className="hover:text-accent">Resolve alarms</Link>
          <Link to="/reports" className="hover:text-accent">Export reports</Link>
          <span className="ml-auto flex items-center gap-1"><ArrowDownRight size={13} />Timezone comes from server settings, not the browser.</span>
        </div>
      </Card>
    </div>
  );
}

function RecentPunches() {
  const query = useQuery({ queryKey: ['dash', 'punches'], queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { page: 1, pageSize: 6 } })).data });
  if (query.isLoading) return <Skeleton rows={4} />;
  if (query.isError) return <div className="p-4"><ErrorState message={getErrorMessage(query.error)} /></div>;
  if (!query.data?.items.length) return <EmptyState title="No punches recorded" description="Ingestion appears once a device reports attendance." />;
  return (
    <ul className="divide-y divide-line">
      {query.data.items.map((log) => (
        <li key={log.id} className="flex items-center gap-3 px-4 py-2.5">
          <Fingerprint size={15} className="text-slate-400" />
          <div className="min-w-0 flex-1"><p className="truncate text-sm text-ink">{log.employeeName ?? log.employeeCode ?? 'Unmatched'}</p>
            <p className="text-xs text-slate-500">{log.direction} · {log.verificationType} · {formatDateTime(log.punchTime)}</p></div>
          <StatusBadge status={log.isProcessed ? 'processed' : 'pending'} label={log.isProcessed ? 'Processed' : 'Pending'} />
        </li>
      ))}
    </ul>
  );
}
