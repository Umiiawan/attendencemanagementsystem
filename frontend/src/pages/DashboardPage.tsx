import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { AlarmClock, ArrowDownRight, ArrowUpRight, CalendarDays, Fingerprint, RadioTower, RefreshCw, Users } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useAuthStore } from '../lib/auth';
import { useHub } from '../lib/hooks/useHub';
import { formatDateTime, formatTime, localDate, minutesToDuration, statusLabel } from '../lib/format';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Kpi } from '../components/ui/Kpi';
import { Modal } from '../components/ui/Modal';
import { PageHeader } from '../components/ui/PageHeader';
import { StatusBadge } from '../components/ui/StatusBadge';
import { EmployeeAvatar, ProtectedImage } from '../components/ui/EmployeeAvatar';
import { EmptyState, ErrorState, SectionTitle, Skeleton } from '../components/ui/primitives';
import { attendanceRate, fleetDistribution, monthlyWorkTotals } from "./dashboardMetrics";
import { isAdminRole, userHasPermission, userHasAnyPermission } from '../lib/permissions';
import { AttendanceTrend, DeviceDonut } from "./DashboardCharts";
import { useNotifications } from "../features/notifications/hooks/useNotifications";
import type { Alarm, AttendanceDashboard, AttendanceLog, AttendanceMonthly, DeviceRow, Door, DoorEvent, Page } from '../lib/types';

export function DashboardPage() {
  const user = useAuthStore((state) => state.user);
  const canSeeEmployees = userHasPermission(user, 'employees.view');
  const canSeeDevices = userHasPermission(user, 'devices.view');
  const canSeeAccess = userHasPermission(user, 'live.view');
  const canSeeRaw = userHasAnyPermission(user, ['attendance.raw.view', 'live.view']);
  const canSeeMonthly = userHasPermission(user, 'attendance.monthly.view');
  const canSeeSnapshots = userHasPermission(user, 'attendance.snapshots.view');
  const canSeeNotifications = userHasPermission(user, 'notifications.view');
  const canSeeAttendance = userHasAnyPermission(user, ['attendance.daily.view', 'attendance.monthly.view', 'attendance.raw.view', 'attendance.quarantine.view']);
  const canRecompute = userHasPermission(user, 'attendance.recompute');
  const canSyncDevices = userHasPermission(user, 'devices.sync');
  const canSeeReports = userHasAnyPermission(user, ['reports.view', 'reports.export']);
  const admin = isAdminRole(user?.role);
  const queryClient = useQueryClient();
  const today = localDate();
  const [selectedDate, setSelectedDate] = useState(today);
  const [range, setRange] = useState(7);
  const days = useMemo(() => Array.from({ length: range }, (_, index) => {
    const date = new Date(`${selectedDate}T00:00:00`);
    date.setDate(date.getDate() - (range - 1 - index));
    return localDate(date);
  }), [selectedDate, range]);

  const employees = useQuery({ queryKey: ['dash', 'employees'], enabled: canSeeEmployees, queryFn: async () => (await api.get<Page<{ id: string }>>('/employees', { params: { page: 1, pageSize: 1 } })).data });
  const devices = useQuery({ queryKey: ['dash', 'devices'], enabled: canSeeDevices, queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const doors = useQuery({ queryKey: ['dash', 'doors'], enabled: canSeeAccess, queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const attendance = useQuery({
    queryKey: ['dash', 'attendance', days.join()],
    queryFn: async () => (await api.get<AttendanceDashboard>('/attendance/dashboard', { params: { from: days[0], to: selectedDate } })).data
  });
  const alarms = useQuery({ queryKey: ['dash', 'alarms'], enabled: canSeeAccess, queryFn: async () => (await api.get<Page<Alarm>>('/door-events/alarms', { params: { acknowledged: false, page: 1, pageSize: 5 } })).data });
  const events = useQuery({ queryKey: ['dash', 'events'], enabled: canSeeAccess, queryFn: async () => (await api.get<Page<DoorEvent>>('/door-events', { params: { page: 1, pageSize: 8 } })).data });
  const latestAttendance = useQuery({
    queryKey: ['dash', 'latest-attendance', selectedDate],
    enabled: canSeeRaw,
    queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { date: selectedDate, page: 1, pageSize: 1 } })).data
  });
  const fleet = useQuery({ queryKey: ['fleet','dashboard'], enabled: canSeeDevices, refetchInterval: 10000,
    queryFn: async () => (await api.get<{ TotalDevices: number; OnlineDevices: number; OfflineDevices: number; ErrorDevices: number; AuthenticationFailedDevices: number; DisabledDevices: number; ActiveSyncs: number; PendingSyncs: number; PendingRecovery: number; FailedSyncsWeek: number; LastAttendanceSync: string | null }>('/device-control/dashboard')).data });
  const monthly = useQuery({
    queryKey: ['dash', 'monthly', selectedDate.slice(0, 7)],
    enabled: canSeeMonthly,
    queryFn: async () => (await api.get<AttendanceMonthly>('/attendance/monthly', { params: { year: Number(selectedDate.slice(0, 4)), month: Number(selectedDate.slice(5, 7)) } })).data
  });
  const notifications = useNotifications({ page: 1, pageSize: 5 }, canSeeNotifications);
  const [previewLog, setPreviewLog] = useState<AttendanceLog | null>(null);
  const [params, setParams] = useSearchParams();
  const linkedId = params.get('attendanceLog');
  const linked = useQuery({ queryKey: ['dash', 'linked-attendance', linkedId], enabled: !!linkedId,
    queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { logId: linkedId, pageSize: 1 } })).data.items[0] });
  const shownLog = linkedId ? linked.data : previewLog;

  const hubState = useHub<unknown>('/ws/attendance', {
    SnapshotAvailable: () => void queryClient.invalidateQueries({ queryKey: ['dash'] }),
    PunchReceived: () => void queryClient.invalidateQueries({ queryKey: ['dash'] }),
    SummaryUpdated: () => void queryClient.invalidateQueries({ queryKey: ['dash'] })
  }, () => void queryClient.invalidateQueries({ queryKey: ['dash'] }));
  useHub<unknown>('/ws/doors', {
    DoorEventReceived: () => void queryClient.invalidateQueries({ queryKey: ['dash'] }),
    AlarmRaised: () => void queryClient.invalidateQueries({ queryKey: ['dash'] })
  });

  const todaySummary = attendance.data?.days.find((day) => day.date === selectedDate);
  const present = todaySummary?.total ? todaySummary.present : null;
  const absent = todaySummary?.total ? todaySummary.absent : null;
  const late = todaySummary?.total ? todaySummary.late : null;
  const early = todaySummary?.total ? todaySummary.earlyDepartures : null;
  const incomplete = todaySummary?.total ? todaySummary.incomplete : null;
  const deviceItems = devices.data?.items ?? [];
  const error = attendance.error ?? (canSeeDevices ? devices.error : null) ?? (canSeeAccess ? doors.error : null) ?? (canSeeAccess ? alarms.error : null);
  const trendRows = attendance.data?.days ?? [];
  const byDepartment = (attendance.data?.departments ?? []).slice(0, 5).map((row) => [row.department, { present: row.present, total: row.total }] as const);
  const rate = attendanceRate(todaySummary);
  const monthlyTotals = monthly.data ? monthlyWorkTotals(monthly.data.rows) : null;

  return (
    <div className="space-y-5">
      <PageHeader title="Operations dashboard" description="Workforce attendance and local device operations"
        actions={<>
          <label className="flex items-center gap-2 text-xs font-medium text-slate-500">Date<input aria-label="Dashboard date" type="date" max={today} value={selectedDate} onChange={e => { if (e.target.value) setSelectedDate(e.target.value); }} className="rounded-lg border border-line px-2 py-2 text-sm" /></label>
          <Button variant="secondary" onClick={() => { void queryClient.invalidateQueries(); }}><RefreshCw size={15} />Refresh</Button>
          {canSeeAttendance && <Link to="/attendance" className="ui-button inline-flex items-center gap-2 rounded-lg bg-accent px-4 py-2.5 text-sm font-semibold text-white"><CalendarDays size={15} />Attendance</Link>}
        </>} />

      {error && <ErrorState message={getErrorMessage(error)} onRetry={() => void queryClient.invalidateQueries()} />}

      <section aria-label="Selected day attendance" className="dashboard-kpis grid gap-3 grid-cols-2 md:grid-cols-3 2xl:grid-cols-6">
        <Kpi label="Employees" value={canSeeEmployees ? (employees.data?.total ?? '—') : '—'} hint={canSeeEmployees ? "All directory records" : "Not assigned"} icon={<Users size={18} />} loading={canSeeEmployees && employees.isLoading} tone="blue" />
        <Kpi label="Present" value={present ?? '—'} hint="Includes late and half-day" icon={<Fingerprint size={18} />} loading={attendance.isLoading} tone="green" />
        <Kpi label="Absent" value={absent ?? '—'} icon={<Users size={18} />} loading={attendance.isLoading} tone="red" />
        <Kpi label="Late" value={late ?? '—'} hint="Recorded late minutes" icon={<AlarmClock size={18} />} loading={attendance.isLoading} tone="amber" />
        <Kpi label="Attendance rate" value={rate === null ? '—' : `${rate}%`} hint="Present / calculated records" tone="blue" loading={attendance.isLoading} />
        <Kpi label="Early departures" value={early ?? '—'} hint="Recorded early-outs on selected day" icon={<ArrowDownRight size={18} />} loading={attendance.isLoading} tone="slate" />
      </section>
      <section className="grid gap-4 xl:grid-cols-[1.5fr_1fr]">
        <Card>
          <SectionTitle title="Daily attendance trend" action={<label className="text-xs text-slate-500"><span className="sr-only">Trend period</span><select value={range} onChange={e => setRange(Number(e.target.value))} className="rounded-lg border border-line px-2 py-1.5"><option value={7}>7 days</option><option value={14}>14 days</option><option value={30}>30 days</option></select></label>} />
          {attendance.isLoading ? <Skeleton rows={4} /> : attendance.isError ? <ErrorState message={getErrorMessage(attendance.error)} /> : <AttendanceTrend days={trendRows} />}
        </Card>
        <Card>
          <SectionTitle title="Department attendance" action={<span className="text-xs text-slate-500">{selectedDate}</span>} />
          {attendance.isLoading ? <Skeleton rows={4} /> : attendance.isError ? <ErrorState message={getErrorMessage(attendance.error)} /> : byDepartment.length === 0 ? <EmptyState title="No calculated attendance" /> : <ul className="space-y-4 p-4">{byDepartment.map(([name, value]) => <li key={name}><div className="mb-1.5 flex justify-between gap-2 text-sm"><span className="truncate">{name}</span><span className="font-semibold tabular-nums">{value.present}/{value.total}</span></div><div className="h-2 overflow-hidden rounded-full bg-slate-100"><div className="h-full rounded-full bg-accent" style={{ width: `${value.present / Math.max(1, value.total) * 100}%` }} /></div></li>)}</ul>}
        </Card>
      </section>
      <section className="grid gap-4 xl:grid-cols-[1fr_1.5fr]">
        {canSeeDevices && <Card>
          <SectionTitle title="Device availability" action={<Link to="/device-control" className="text-xs font-semibold text-accent">Fleet control</Link>} />
          {fleet.isLoading ? <Skeleton rows={3} /> : fleet.isError || !fleet.data ? <ErrorState message="Fleet metrics unavailable." onRetry={() => void fleet.refetch()} /> : <DeviceDonut {...fleetDistribution(fleet.data)} />}
        </Card>}
        <Card>
          <SectionTitle title="Operational health" action={<span className="text-xs text-slate-500">Current status</span>} />
          <div className="grid grid-cols-2 gap-3 p-4 sm:grid-cols-3">
            {[
              ['Incomplete punches', incomplete ?? '—'], ['Calculated records', todaySummary?.total ?? '—'], ['Unresolved alarms', alarms.data?.total ?? '—'],
              ['Active syncs', canSeeDevices ? (fleet.data?.ActiveSyncs ?? '—') : '—'], ['Pending recovery', canSeeDevices ? (fleet.data?.PendingRecovery ?? '—') : '—'], ['Failed syncs · 7d', canSeeDevices ? (fleet.data?.FailedSyncsWeek ?? '—') : '—'],
              ['Doors', canSeeAccess ? (doors.data?.length ?? '—') : '—'], ['Realtime', hubState === 'connected' ? 'Live' : hubState === 'reconnecting' ? 'Reconnecting' : 'Offline'], ['Last attendance sync', canSeeDevices && fleet.data?.LastAttendanceSync ? formatTime(fleet.data.LastAttendanceSync) : '—'],
              ['Hours logged · month', !canSeeMonthly ? '—' : monthly.isError ? 'Unavailable' : monthlyTotals ? minutesToDuration(monthlyTotals.workMinutes) : '—'],
              ['Overtime · month', !canSeeMonthly ? '—' : monthly.isError ? 'Unavailable' : monthlyTotals ? minutesToDuration(monthlyTotals.overtimeMinutes) : '—']
            ].map(([label, value]) => <div key={label} className="rounded-lg border border-line p-3"><p className="text-xs text-slate-500">{label}</p><p className="mt-1 text-base font-semibold text-ink tabular-nums">{value}</p></div>)}
          </div>
          {canSeeMonthly && monthly.isError && <p className="px-4 pb-4 text-xs text-slate-500">Monthly working-hours summaries are unavailable right now; attendance counts above are unaffected.</p>}
        </Card>
      </section>

      {canSeeRaw && <Card className="overflow-hidden">
        <SectionTitle title="Latest attendance" action={<span className="text-xs text-slate-500">Latest accepted punch on selected date</span>} />
        {latestAttendance.isLoading ? <div className="p-4"><Skeleton rows={2} /></div>
          : latestAttendance.isError ? <div className="p-4"><ErrorState message={getErrorMessage(latestAttendance.error)} /></div>
          : !latestAttendance.data?.items.length ? <EmptyState title="No attendance on this date" description="The latest accepted punch appears here automatically." />
          : (() => {
            const log = latestAttendance.data.items[0];
            return (
              <div className="flex flex-col gap-4 p-4 sm:flex-row sm:items-center">
                <EmployeeAvatar name={log.employeeName} code={log.employeeCode} photoUrl={log.employeeHasPhoto ? log.employeePhotoUrl : null}
                  className="h-20 w-20 shrink-0 text-2xl" title="Open attendance photo preview" onClick={() => setPreviewLog(log)} />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <h3 className="text-lg font-semibold text-ink">{log.employeeName ?? 'Unmatched employee'}</h3>
                    {log.attendanceStatus && <StatusBadge status={log.attendanceStatus} label={statusLabel(log.attendanceStatus)} />}
                    <StatusBadge status={log.direction} label={directionLabel(log.direction)} />
                  </div>
                  <p className="text-sm text-slate-600">{log.employeeCode ?? 'No code'} · {log.departmentName ?? 'Unassigned department'}</p>
                  <dl className="mt-2 grid gap-x-6 gap-y-1 text-xs text-slate-500 sm:grid-cols-2">
                    <div><dt className="inline font-medium text-slate-600">Attendance time: </dt><dd className="inline">{formatDateTime(log.punchTime)}</dd></div>
                    <div><dt className="inline font-medium text-slate-600">Verification: </dt><dd className="inline">{verificationLabel(log.verificationType)}</dd></div>
                    <div><dt className="inline font-medium text-slate-600">Device: </dt><dd className="inline">{log.deviceName ?? 'Unknown device'}</dd></div>
                    <div><dt className="inline font-medium text-slate-600">Status: </dt><dd className="inline">{log.attendanceStatus ? statusLabel(log.attendanceStatus) : 'Awaiting summary'}</dd></div>
                  </dl>
                </div>
              </div>
            );
          })()}
      </Card>}

      <section className="grid gap-4 xl:grid-cols-2">
        {canSeeAccess && <Card>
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
        </Card>}
        {canSeeRaw && <Card>
          <SectionTitle title="Recent punches" action={<Link to="/attendance" className="text-xs font-semibold text-accent">Attendance</Link>} />
          <RecentPunches date={selectedDate} onPreview={setPreviewLog} canSeeSnapshots={canSeeSnapshots} />
        </Card>}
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
        {canSeeAccess && <Card>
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
        </Card>}
      </section>

      {canSeeNotifications && <Card>
        <SectionTitle title="Recent notifications" action={<span className="text-xs text-slate-500">Latest system and device alerts</span>} />
        {notifications.isLoading ? <Skeleton rows={3} /> : notifications.isError ? <ErrorState message={getErrorMessage(notifications.error)} /> : !notifications.data?.items.length ? <EmptyState title="No recent notifications" /> : <ul className="divide-y divide-line">{notifications.data.items.map(item => <li key={item.id} className="flex items-start gap-3 p-4"><StatusBadge status={item.severity === 'critical' ? 'error' : item.severity === 'warning' ? 'warning' : 'info'} label={item.severity} /><div className="min-w-0 flex-1"><p className="font-medium text-ink">{item.title}</p><p className="break-words text-xs text-slate-500">{item.message}</p></div><time className="shrink-0 text-xs text-slate-500">{formatTime(item.createdAt)}</time></li>)}</ul>}
      </Card>}
      <Card className="p-4">
        <div className="flex flex-wrap items-center gap-x-6 gap-y-2 text-xs text-slate-500">
          <span className="font-semibold text-slate-700">Quick actions</span>
          {canRecompute && <Link to="/attendance" className="hover:text-accent">Recompute attendance</Link>}
          {canSyncDevices && <Link to="/device-control" className="hover:text-accent">Sync a device</Link>}
          {admin && <Link to="/alarms" className="hover:text-accent">Resolve alarms</Link>}
          {canSeeReports && <Link to="/reports" className="hover:text-accent">Export reports</Link>}
          <span className="ml-auto flex items-center gap-1"><ArrowDownRight size={13} />Attendance calculations follow installation settings.</span>
        </div>
      </Card>

      <Modal open={Boolean(shownLog || linkedId)} onClose={() => { setPreviewLog(null); setParams({}); }} title="Attendance photo preview" wide>
        {linkedId && !shownLog && (linked.isLoading ? <Skeleton rows={2} /> : <ErrorState message="Attendance record is unavailable." />)}
        {shownLog && (
          <div className="grid gap-5 sm:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] sm:items-start">
            <div className="space-y-3 rounded-xl bg-slate-100 p-3"><p className="text-xs font-semibold">Employee profile photo</p>
              {shownLog.employeeHasPhoto && shownLog.employeePhotoUrl
                ? <ProtectedImage src={shownLog.employeePhotoUrl} alt={shownLog.employeeName ?? 'Employee'} className="max-h-80 w-full rounded-lg object-contain" />
                : <EmployeeAvatar name={shownLog.employeeName} code={shownLog.employeeCode} className="h-32 w-32 text-3xl" />}
            {shownLog.snapshotUrl && canSeeSnapshots && <div><p className="text-xs font-semibold">Device-captured event snapshot</p><ProtectedImage src={shownLog.snapshotUrl} alt="Device-captured event snapshot" className="max-h-80 w-full rounded-lg object-contain" /></div>}
            </div>
            <dl className="space-y-2 text-sm">
              <div><dt className="text-xs text-slate-500">Employee</dt><dd className="font-medium text-ink">{shownLog.employeeName ?? 'Unmatched employee'}</dd></div>
              <div><dt className="text-xs text-slate-500">Employee code</dt><dd className="font-medium text-ink">{shownLog.employeeCode ?? '—'}</dd></div>
              <div><dt className="text-xs text-slate-500">Attendance time</dt><dd className="font-medium text-ink">{formatDateTime(shownLog.punchTime)}</dd></div>
              <div><dt className="text-xs text-slate-500">Device</dt><dd className="font-medium text-ink">{shownLog.deviceName ?? 'Unknown device'}</dd></div>
              <div><dt className="text-xs text-slate-500">Verification method</dt><dd className="font-medium text-ink">{verificationLabel(shownLog.verificationType)}</dd></div>
              <div><dt className="text-xs text-slate-500">Image source</dt><dd className="font-medium text-ink">Employee profile photo</dd></div>
              <p className="rounded-lg border border-amber-200 bg-amber-50 p-2 text-xs text-amber-900">{shownLog.snapshotUrl && canSeeSnapshots ? "Device snapshot is separate from the profile image; physical device compatibility may vary." : "No authorized device-captured image is available. The profile photo is not event evidence."}</p>
            </dl>
          </div>
        )}
      </Modal>
    </div>
  );
}

function verificationLabel(value: string): string {
  const labels: Record<string, string> = { face: 'Face', fingerprint: 'Fingerprint', card: 'Card', password: 'Password', pin: 'PIN', unknown: 'Unknown' };
  return labels[value?.toLowerCase()] ?? value ?? 'Unknown';
}

function directionLabel(value: string): string {
  const labels: Record<string, string> = { in: 'Check-in', out: 'Check-out', unknown: 'Unclassified' };
  return labels[value?.toLowerCase()] ?? value ?? 'Unclassified';
}

function RecentPunches({ date: today, onPreview, canSeeSnapshots }: { date: string; onPreview: (log: AttendanceLog) => void; canSeeSnapshots: boolean }) {
  const query = useQuery({
    queryKey: ['dash', 'punches', today],
    queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { date: today, page: 1, pageSize: 6 } })).data
  });
  if (query.isLoading) return <Skeleton rows={4} />;
  if (query.isError) return <div className="p-4"><ErrorState message={getErrorMessage(query.error)} /></div>;
  if (!query.data?.items.length) return <EmptyState title="No punches recorded on this date" description="Ingestion appears once a device reports attendance." />;
  return (
    <ul className="divide-y divide-line">
      {query.data.items.map((log) => (
        <li key={log.id} className="flex items-center gap-3 px-4 py-2.5">
          <EmployeeAvatar name={log.employeeName} code={log.employeeCode} photoUrl={log.employeeHasPhoto ? log.employeePhotoUrl : null}
            className="h-9 w-9 text-xs" title="Open attendance photo preview" onClick={() => onPreview(log)} />
          <div className="min-w-0 flex-1"><p className="truncate text-sm font-medium text-ink">{log.employeeName ?? log.employeeCode ?? 'Unmatched'}</p>
            <p className="truncate text-xs text-slate-500">{log.employeeCode ?? 'No code'} · {log.departmentName ?? 'Unassigned'}
              {log.attendanceStatus ? ` · ${statusLabel(log.attendanceStatus)}` : ''}</p>
            <p className="truncate text-xs text-slate-500">{formatDateTime(log.punchTime)} · {verificationLabel(log.verificationType)} · {log.deviceName ?? 'Unknown device'}</p></div>
          <div className="flex shrink-0 flex-col items-end gap-1">
            {canSeeSnapshots && log.snapshotUrl && <button className="text-xs font-semibold text-accent" onClick={() => onPreview(log)}>Event snapshot</button>}
            <StatusBadge status={log.direction} label={directionLabel(log.direction)} />
            <StatusBadge status={log.isProcessed ? 'processed' : 'pending'} label={log.isProcessed ? 'Processed' : 'Pending'} />
          </div>
        </li>
      ))}
    </ul>
  );
}
