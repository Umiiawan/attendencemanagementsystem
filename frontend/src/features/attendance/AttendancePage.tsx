import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { RefreshCw, ShieldAlert } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { formatDateTime, localDate, monthStart, minutesToDuration, statusLabel } from '../../lib/format';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Tabs } from '../../components/ui/Tabs';
import { Select } from '../../components/ui/forms';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { Modal } from '../../components/ui/Modal';
import { EmployeePicker } from '../../components/ui/EmployeePicker';
import { EmployeeAvatar, ProtectedImage } from '../../components/ui/EmployeeAvatar';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import { Drawer } from '../../components/ui/Drawer';
import { EmptyState, ErrorState, Skeleton } from '../../components/ui/primitives';
import { useAttendanceDetail, useDailyAttendance, useRecompute } from './hooks/useAttendance';
import type { AttendanceDaily, AttendanceLog, AttendanceMonthly, AttendanceCalendar, Department, Page, QuarantinedEvent } from '../../lib/types';
import type { EmployeeDto as EmployeeType } from '../employees/types';

type TabId = 'daily' | 'monthly' | 'raw' | 'quarantine';

const TABS: { id: TabId; label: string; permission: string }[] = [
  { id: 'daily', label: 'Daily', permission: 'attendance.daily.view' },
  { id: 'monthly', label: 'Monthly', permission: 'attendance.monthly.view' },
  { id: 'raw', label: 'Raw punches', permission: 'attendance.raw.view' },
  { id: 'quarantine', label: 'Quarantine', permission: 'attendance.quarantine.view' }
];

export function AttendancePage() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const [requestedTab, setRequestedTab] = useState<TabId>('daily');
  const tabs = TABS.filter((tab) => hasPermission(tab.permission)).map(({ id, label }) => ({ id, label }));
  const tab = tabs.some((item) => item.id === requestedTab) ? requestedTab : tabs[0]?.id ?? 'daily';
  return (
    <div className="space-y-5">
      <PageHeader title="Attendance" description="Raw device punches, calculated pairs and monthly totals from the attendance engine." />
      <Tabs items={tabs} active={tab} onChange={(id) => setRequestedTab(id as TabId)} />
      {tab === 'daily' && <DailyView />}
      {tab === 'monthly' && <MonthlyView />}
      {tab === 'raw' && <RawPunchesView />}
      {tab === 'quarantine' && <QuarantineView />}
    </div>
  );
}

function useLookups(enabled: { departments: boolean; employees: boolean }) {
  const departments = useQuery({ queryKey: ['attendance', 'departments'], enabled: enabled.departments, queryFn: async () => (await api.get<Page<Department>>('/departments', { params: { page: 1, pageSize: 100, active: true } })).data });
  const employees = useQuery({ queryKey: ['attendance', 'employees'], enabled: enabled.employees, queryFn: async () => (await api.get<Page<EmployeeType>>('/employees', { params: { page: 1, pageSize: 100, status: 'active' } })).data });
  return { departments: departments.data?.items ?? [], employees: employees.data?.items ?? [] };
}

function DailyView() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canDepartments = hasPermission('departments.view');
  const canEmployees = hasPermission('employees.view');
  const canRecompute = hasPermission('attendance.recompute');
  const lookups = useLookups({ departments: canDepartments, employees: canEmployees });
  const toast = useToast();
  const queryClient = useQueryClient();
  const [date, setDate] = useState(localDate());
  const [dept, setDept] = useState('');
  const [status, setStatus] = useState('');
  const [employeeId, setEmployeeId] = useState('');
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<AttendanceDaily | null>(null);
  const [recomputing, setRecomputing] = useState(false);
  const attendance = useDailyAttendance(date, dept, status, page, employeeId);
  const recompute = useRecompute();



  const columns: Column<AttendanceDaily>[] = [
    { key: 'employee', header: 'Employee', render: (row) => <button className="text-left flex items-center gap-2" onClick={() => setSelected(row)}>
      <EmployeeAvatar name={row.employeeName} code={row.employeeCode} photoUrl={row.employeeHasPhoto ? row.employeePhotoUrl : null} className="h-9 w-9 shrink-0 text-xs" />
      <span className="min-w-0"><span className="block font-medium text-ink hover:text-accent">{row.employeeName}</span><span className="block text-xs text-slate-500">{row.employeeCode}</span></span></button> },
    { key: 'department', header: 'Department', render: (row) => row.department ?? '—' },
    { key: 'in', header: 'First in', render: (row) => row.firstIn ? formatDateTime(row.firstIn).split(', ').pop() : '—' },
    { key: 'out', header: 'Last out', render: (row) => row.lastOut ? formatDateTime(row.lastOut).split(', ').pop() : '—' },
    { key: 'work', header: 'Work', render: (row) => minutesToDuration(row.workMinutes) },
    { key: 'break', header: 'Break', render: (row) => minutesToDuration(row.breakMinutes) },
    { key: 'late', header: 'Late / early', render: (row) => `${row.lateMinutes}m / ${row.earlyOutMinutes}m` },
    { key: 'ot', header: 'Overtime', render: (row) => minutesToDuration(row.overtimeMinutes) },
    { key: 'status', header: 'Status', render: (row) => <StatusBadge status={row.status} /> }
  ];

  return (
    <div className="space-y-4">
      <Toolbar>
        <div className="min-w-40"><Input label="Date" type="date" value={date} onChange={(event) => { setDate(event.target.value); setPage(1); }} /></div>
        {canDepartments && <div className="min-w-40"><Select label="Department" value={dept} onChange={(event) => { setDept(event.target.value); setPage(1); }}>
          <option value="">All departments</option>{lookups.departments.map((department) => <option key={department.id} value={department.id}>{department.name}</option>)}
        </Select></div>}
        <div className="min-w-36"><Select label="Status" value={status} onChange={(event) => { setStatus(event.target.value); setPage(1); }}>
          <option value="">All statuses</option>{['present', 'late', 'absent', 'incomplete', 'half_day', 'holiday'].map((value) => <option key={value} value={value}>{statusLabel(value)}</option>)}
        </Select></div>
        {canEmployees && <div className="min-w-44"><Select label="Employee" value={employeeId} onChange={(event) => { setEmployeeId(event.target.value); setPage(1); }}>
          <option value="">All employees</option>{lookups.employees.map((employee) => <option key={employee.id} value={employee.id}>{employee.fullName}</option>)}
        </Select></div>}
        {canRecompute && <Button variant="secondary" onClick={() => setRecomputing(true)}><RefreshCw size={15} />Recompute</Button>}
      </Toolbar>
      <DataTable columns={columns} rows={attendance.data?.items ?? []} rowKey={(row) => row.summaryId} loading={attendance.isLoading} minWidth={980}
        error={attendance.isError ? getErrorMessage(attendance.error) : null} onRetry={() => void attendance.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No calculated attendance for this day. Recompute after punches arrive.</Card>} />
      {attendance.data && <Pagination page={page} pageSize={20} total={attendance.data.total} onPage={setPage} />}
      <ConfirmDialog open={recomputing} title="Recompute attendance" confirmLabel="Recompute" busy={recompute.isPending}
        description={`Reprocesses raw punches for ${date}. Calculated summaries and pairs are replaced; raw punches are preserved.`}
        onCancel={() => setRecomputing(false)}
        onConfirm={async () => {
          try {
            const response = await recompute.mutateAsync({ from: date, to: date });
            toast(`${(response as { summariesProcessed?: number }).summariesProcessed ?? 0} summaries recomputed`);
            void queryClient.invalidateQueries({ queryKey: ['attendance'] });
          } catch (error) { toast(getErrorMessage(error), 'error'); }
          setRecomputing(false);
        }} />
      <DayDrawer row={selected} date={date} onClose={() => setSelected(null)} />
    </div>
  );
}

function DayDrawer({ row, date, onClose }: { row: AttendanceDaily | null; date: string; onClose: () => void }) {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canSeeSnapshots = hasPermission('attendance.snapshots.view');
  const canSeeRaw = hasPermission('attendance.raw.view') || hasPermission('live.view');
  const detail = useAttendanceDetail(row?.employeeId ?? null, date, canSeeRaw);
  const [snapshot, setSnapshot] = useState<string | null>(null);
  return (
    <Drawer open={Boolean(row)} title={row?.employeeName ?? 'Attendance detail'} subtitle={date} onClose={() => { setSnapshot(null); onClose(); }}>
      {detail.isLoading ? <Skeleton rows={5} /> : detail.isError ? <ErrorState message={getErrorMessage(detail.error)} /> : detail.data && (
        <div className="space-y-5">
          <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            {[['Work', minutesToDuration(detail.data.detail.summary.workMinutes)], ['Late', `${detail.data.detail.summary.lateMinutes} min`],
              ['Early out', `${detail.data.detail.summary.earlyOutMinutes} min`], ['Overtime', `${detail.data.detail.summary.overtimeMinutes} min`]].map(([label, value]) => (
              <div key={label} className="rounded-xl bg-mist p-3"><p className="text-xs text-slate-500">{label}</p><p className="mt-1 text-sm font-semibold text-ink">{value}</p></div>
            ))}
          </div>
          <section><h3 className="text-sm font-semibold text-ink">Calculated pairs</h3>
            {detail.data.detail.pairs.length === 0 ? <p className="mt-2 text-sm text-slate-500">No pairs recorded.</p>
              : <ul className="mt-2 divide-y divide-line rounded-xl border border-line text-sm">{detail.data.detail.pairs.map((pair) => (
                <li key={pair.index} className="flex items-center justify-between px-3 py-2">
                  <span>{pair.isBreak ? 'Break' : 'Work'} · {formatDateTime(pair.inTime).split(', ').pop()} → {pair.outTime ? formatDateTime(pair.outTime).split(', ').pop() : 'incomplete'}</span>
                  <span className="text-slate-500">{pair.durationMinutes === null ? '—' : `${pair.durationMinutes} min`}</span>
                </li>
              ))}</ul>}
          </section>
          {canSeeRaw && <section><h3 className="text-sm font-semibold text-ink">Raw punches</h3>
            {detail.data.logs.length === 0 ? <p className="mt-2 text-sm text-slate-500">No raw punches for this day.</p>
              : <ul className="mt-2 divide-y divide-line rounded-xl border border-line text-sm">{detail.data.logs.map((log) => (
                <li key={log.id} className="flex items-center justify-between px-3 py-2"><span>{formatDateTime(log.punchTime)} · {log.direction}</span>{canSeeSnapshots && log.snapshotUrl && <button className="text-xs font-semibold text-accent" onClick={() => setSnapshot(log.snapshotUrl ?? null)}>Event snapshot</button>}<StatusBadge status={log.isProcessed ? 'processed' : 'pending'} /></li>
              ))}</ul>}
          </section>}
          <Modal open={Boolean(snapshot)} title="Device-captured event snapshot" onClose={() => setSnapshot(null)}>{snapshot && <ProtectedImage src={snapshot} alt="Device-captured event snapshot" className="max-h-[60vh] w-full object-contain" />}</Modal>
        </div>
      )}
    </Drawer>
  );
}

function RawPunchesView() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canEmployees = hasPermission('employees.view');
  const lookups = useLookups({ departments: false, employees: canEmployees });
  const [date, setDate] = useState(localDate());
  const [employeeId, setEmployeeId] = useState('');
  const [page, setPage] = useState(1);
  const punches = useQuery({
    queryKey: ['attendance', 'raw-punches', date, employeeId, page],
    queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { date: date || undefined, employeeId: employeeId || undefined, page, pageSize: 20 } })).data
  });
  const columns: Column<AttendanceLog>[] = [
    { key: 'time', header: 'Punch time', render: (row) => formatDateTime(row.punchTime) },
    { key: 'employee', header: 'Employee', render: (row) => <div className="flex items-center gap-2">
      <EmployeeAvatar name={row.employeeName} code={row.employeeCode} photoUrl={row.employeeHasPhoto ? row.employeePhotoUrl : null} className="h-8 w-8 text-xs" />
      <span><span className="block font-medium text-ink">{row.employeeName ?? 'Unmatched badge'}</span><span className="text-xs text-slate-500">{row.employeeCode ?? '—'}</span></span></div> },
    { key: 'direction', header: 'Direction', render: (row) => <StatusBadge status={row.direction} /> },
    { key: 'verify', header: 'Verification', render: (row) => row.verificationType },
    { key: 'device', header: 'Device', render: (row) => row.deviceName ?? '—' },
    { key: 'processing', header: 'Processing', render: (row) => <StatusBadge status={row.isProcessed ? 'processed' : 'pending'} /> }
  ];
  return <div className="space-y-4">
    <Toolbar>
      <div className="min-w-40"><Input label="Date" type="date" value={date} onChange={(event) => { setDate(event.target.value); setPage(1); }} /></div>
      {canEmployees && <div className="min-w-44"><Select label="Employee" value={employeeId} onChange={(event) => { setEmployeeId(event.target.value); setPage(1); }}>
        <option value="">All employees</option>{lookups.employees.map((employee) => <option key={employee.id} value={employee.id}>{employee.fullName}</option>)}
      </Select></div>}
    </Toolbar>
    <DataTable columns={columns} rows={punches.data?.items ?? []} rowKey={(row) => row.id} loading={punches.isLoading} minWidth={760}
      error={punches.isError ? getErrorMessage(punches.error) : null} onRetry={() => void punches.refetch()}
      empty={<Card><EmptyState title="No raw punches" description="Punches appear here as the worker ingests them from devices." /></Card>} />
    {punches.data && <Pagination page={page} pageSize={20} total={punches.data.total} onPage={setPage} />}
  </div>;
}

function MonthlyView() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canDepartments = hasPermission('departments.view');
  const canEmployees = hasPermission('employees.view');
  const canExport = hasPermission('reports.view') && hasPermission('reports.export');
  const toast = useToast();
  const lookups = useLookups({ departments: canDepartments, employees: canEmployees });
  const [month, setMonth] = useState(monthStart().slice(0, 7));
  const [dept, setDept] = useState('');
  const [employeeId, setEmployeeId] = useState('');
  const [selected, setSelected] = useState<{ id: string; name: string } | null>(null);
  const year = Number(month.slice(0, 4));
  const monthNumber = Number(month.slice(5, 7));
  const monthly = useQuery({
    queryKey: ['attendance', 'monthly', year, monthNumber, dept, employeeId],
    queryFn: async () => (await api.get<AttendanceMonthly>('/attendance/monthly', { params: { year, month: monthNumber, dept: dept || undefined, employeeId: employeeId || undefined } })).data
  });
  const exportReport = async (format: 'xlsx' | 'pdf') => {
    try {
      const from = `${month}-01`;
      const last = new Date(year, monthNumber, 0).getDate();
      const response = await api.get(`/reports/${format === 'xlsx' ? 'monthly' : 'monthly'}`, {
        params: { from, to: `${month}-${String(last).padStart(2, '0')}`, dept: dept || undefined, employeeId: employeeId || undefined, format },
        responseType: 'blob'
      });
      const url = URL.createObjectURL(response.data as Blob);
      const link = document.createElement('a');
      link.href = url; link.download = `monthly-attendance-${month}.${format}`; document.body.append(link); link.click(); link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 1000);
      toast(`Monthly ${format.toUpperCase()} downloaded`);
    } catch (error) { toast(getErrorMessage(error), 'error'); }
  };
  const totals = (monthly.data?.rows ?? []).reduce((accumulator, row) => ({
    work: accumulator.work + row.workMinutes, overtime: accumulator.overtime + row.overtimeMinutes,
    present: accumulator.present + row.presentDays, absent: accumulator.absent + row.absentDays
  }), { work: 0, overtime: 0, present: 0, absent: 0 });

  return (
    <div className="space-y-4">
      <Toolbar>
        <div className="min-w-40"><Input label="Month" type="month" value={month} onChange={(event) => setMonth(event.target.value)} /></div>
        {canDepartments && <div className="min-w-40"><Select label="Department" value={dept} onChange={(event) => setDept(event.target.value)}>
          <option value="">All departments</option>{lookups.departments.map((department) => <option key={department.id} value={department.id}>{department.name}</option>)}
        </Select></div>}
        {canEmployees && <div className="min-w-44"><Select label="Employee" value={employeeId} onChange={(event) => setEmployeeId(event.target.value)}>
          <option value="">All employees</option>{lookups.employees.map((employee) => <option key={employee.id} value={employee.id}>{employee.fullName}</option>)}
        </Select></div>}
        {canExport && <Button variant="secondary" onClick={() => void exportReport('xlsx')}>Excel</Button>}
        {canExport && <Button variant="secondary" onClick={() => void exportReport('pdf')}>PDF</Button>}
      </Toolbar>
      <div className="grid gap-3 sm:grid-cols-4">
        <Card className="p-3"><p className="text-xs text-slate-500">Employees</p><p className="mt-1 text-lg font-semibold text-ink">{monthly.data?.rows.length ?? 0}</p></Card>
        <Card className="p-3"><p className="text-xs text-slate-500">Present days</p><p className="mt-1 text-lg font-semibold text-ink">{totals.present}</p></Card>
        <Card className="p-3"><p className="text-xs text-slate-500">Absent days</p><p className="mt-1 text-lg font-semibold text-ink">{totals.absent}</p></Card>
        <Card className="p-3"><p className="text-xs text-slate-500">Work / overtime</p><p className="mt-1 text-sm font-semibold text-ink">{minutesToDuration(totals.work)} · {minutesToDuration(totals.overtime)}</p></Card>
      </div>
      <DataTable minWidth={1080} loading={monthly.isLoading} error={monthly.isError ? getErrorMessage(monthly.error) : null} onRetry={() => void monthly.refetch()}
        rows={monthly.data?.rows ?? []} rowKey={(row) => row.employeeId}
        columns={[
          { key: 'employee', header: 'Employee', render: (row) => <button className="text-left" onClick={() => setSelected({ id: row.employeeId, name: row.employeeName })}>
            <span className="min-w-0"><span className="block font-medium text-ink hover:text-accent">{row.employeeName}</span><span className="block text-xs text-slate-500">{row.employeeCode}</span></span></button> },
          { key: 'dept', header: 'Department', render: (row) => row.department ?? '—' },
          { key: 'days', header: 'Recorded', render: (row) => row.recordedDays },
          { key: 'present', header: 'Present', render: (row) => `${row.presentDays} (${row.halfDayDays} half)` },
          { key: 'absent', header: 'Absent', render: (row) => row.absentDays },
          { key: 'late', header: 'Late', render: (row) => row.lateDays },
          { key: 'incomplete', header: 'Incomplete', render: (row) => row.incompleteDays },
          { key: 'holiday', header: 'Holiday', render: (row) => row.holidayDays },
          { key: 'work', header: 'Work', render: (row) => minutesToDuration(row.workMinutes) },
          { key: 'ot', header: 'Overtime', render: (row) => minutesToDuration(row.overtimeMinutes) }
        ]} empty={<Card className="p-10 text-center text-sm text-slate-500">No attendance summaries for this month. Recompute after punches are ingested.</Card>} />
      <p className="text-xs text-slate-500">Overtime and late totals come from the attendance engine; exports use the same filtered records as the reports API.</p>
      <CalendarDrawer employee={selected} year={year} month={monthNumber} onClose={() => setSelected(null)} />
    </div>
  );
}

function CalendarDrawer({ employee, year, month, onClose }: { employee: { id: string; name: string } | null; year: number; month: number; onClose: () => void }) {
  const calendar = useQuery({
    queryKey: ['attendance', 'calendar', employee?.id, year, month], enabled: Boolean(employee),
    queryFn: async () => (await api.get<AttendanceCalendar>(`/attendance/employee/${employee!.id}/calendar`, { params: { year, month } })).data
  });
  const daysInMonth = new Date(year, month, 0).getDate();
  const byDate = new Map((calendar.data?.days ?? []).map((day) => [day.date, day]));
  return (
    <Drawer open={Boolean(employee)} title={employee?.name ?? 'Calendar'} subtitle={`${year}-${String(month).padStart(2, '0')} attendance calendar`} onClose={onClose}>
      {calendar.isLoading ? <Skeleton rows={6} /> : calendar.isError ? <ErrorState message={getErrorMessage(calendar.error)} /> : (
        <div className="space-y-4">
          <div className="grid grid-cols-7 gap-1.5 text-center text-[10px] uppercase text-slate-400">
            {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((day) => <span key={day}>{day}</span>)}
          </div>
          <div className="grid grid-cols-7 gap-1.5">
            {Array.from({ length: (new Date(year, month - 1, 1).getDay() + 6) % 7 }, (_, index) => <span key={`empty-${index}`} />)}
            {Array.from({ length: daysInMonth }, (_, index) => {
              const day = `${year}-${String(month).padStart(2, '0')}-${String(index + 1).padStart(2, '0')}`;
              const row = byDate.get(day);
              const tone = row?.status === 'present' ? 'bg-emerald-50 text-emerald-800 border-emerald-200'
                : row?.status === 'late' ? 'bg-amber-50 text-amber-800 border-amber-200'
                : row?.status === 'absent' ? 'bg-rose-50 text-rose-800 border-rose-200'
                : row?.status === 'holiday' ? 'bg-violet-50 text-violet-800 border-violet-200'
                : row?.status === 'incomplete' ? 'bg-slate-100 text-slate-700 border-slate-200'
                : 'bg-white text-slate-400 border-line';
              return <div key={day} title={row ? `${day}: ${statusLabel(row.status)} · ${minutesToDuration(row.workMinutes)}` : day}
                className={`rounded-lg border p-1.5 text-center text-[11px] ${tone}`}>
                <span className="block font-semibold">{index + 1}</span>
                <span className="block truncate">{row ? minutesToDuration(row.workMinutes) : '—'}</span>
              </div>;
            })}
          </div>
          <div className="flex flex-wrap gap-3 text-xs text-slate-500">
            <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-emerald-400" />Present</span>
            <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-amber-400" />Late</span>
            <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-rose-400" />Absent</span>
            <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-violet-400" />Holiday</span>
            <span className="flex items-center gap-1"><span className="h-2 w-2 rounded-full bg-slate-300" />Incomplete</span>
          </div>
          <p className="text-xs text-slate-500">Days without a summary are not marked absent unless the shift schedules them; non-working days never produce an absence.</p>
        </div>
      )}
    </Drawer>
  );
}

function QuarantineView() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canManage = hasPermission('attendance.quarantine.manage');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [page, setPage] = useState(1);
  const [confirming, setConfirming] = useState(false);
  const [mapping, setMapping] = useState<QuarantinedEvent | null>(null);
  const [mapEmployee, setMapEmployee] = useState<string[]>([]);
  const quarantine = useQuery({
    queryKey: ['attendance', 'quarantine', page],
    queryFn: async () => (await api.get<Page<QuarantinedEvent>>('/attendance/quarantine', { params: { page, pageSize: 20 } })).data
  });
  const reprocess = useMutation({
    mutationFn: async () => (await api.post('/attendance/quarantine/reprocess')).data as { resolved: number },
    onSuccess: (result) => { toast(`${result.resolved} event(s) mapped to employees`); setConfirming(false); void queryClient.invalidateQueries({ queryKey: ['attendance'] }); },
    onError: (error) => { toast(getErrorMessage(error), 'error'); setConfirming(false); }
  });
  const rows = quarantine.data?.items ?? [];
  const total = quarantine.data?.total ?? 0;
  const columns: Column<QuarantinedEvent>[] = [
    { key: 'time', header: 'Event time', render: (row) => formatDateTime(row.punchTime) },
    { key: 'code', header: 'Badge code', render: (row) => <span className="font-mono text-xs">{row.employeeCode}</span> },
    { key: 'device', header: 'Device', render: (row) => <span className="font-mono text-xs">{row.deviceId.slice(0, 8)}…</span> },
    { key: 'verify', header: 'Verification', render: (row) => row.verificationType },
    { key: 'received', header: 'Received', render: (row) => formatDateTime(row.receivedAt) },
    { key: 'state', header: 'State', render: () => <StatusBadge status="pending" label="Unmatched" /> },
    { key: 'actions', header: '', align: 'right', render: (row) => canManage ? (
      <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => setMapping(row)}>Map employee</Button>
    ) : null }
  ];
  return (
    <div className="space-y-4">
      <Card className="flex flex-wrap items-center justify-between gap-3 p-4">
        <div><p className="text-sm font-semibold text-ink">{total} unmatched event(s)</p>
          <p className="text-xs text-slate-500">Events are preserved as evidence. Confirm the exact device user ID and employee mapping, then reprocess.</p></div>
        {canManage && <Button onClick={() => setConfirming(true)} disabled={total === 0}><RefreshCw size={15} />Reprocess quarantine</Button>}
      </Card>
      <DataTable columns={columns} rows={rows} rowKey={(row) => row.id} loading={quarantine.isLoading} minWidth={760}
        error={quarantine.isError ? getErrorMessage(quarantine.error) : null} onRetry={() => void quarantine.refetch()}
        empty={<Card><EmptyState title="No unmatched events" description="Punches with unknown badge codes are stored here instead of being discarded." /></Card>} />
      {quarantine.data && <Pagination page={page} pageSize={20} total={total} onPage={setPage} />}
      {!canManage && <p className="text-xs text-slate-500">Mapping and reprocessing require the quarantine-management permission.</p>}
      <Card className="p-4 text-xs text-slate-600">
        <p className="flex items-center gap-2 font-semibold text-slate-700"><ShieldAlert size={14} />What reprocessing does</p>
        <p className="mt-1">Unresolved events are checked against the exact per-device identity mapping or an unambiguous active employee code. Successfully matched records are imported once, and the affected days are recomputed. Conflicts stay in quarantine.</p>
      </Card>
      <Modal open={Boolean(mapping)} onClose={() => { setMapping(null); setMapEmployee([]); }} title="Map unmatched device event" wide>
        <div className="space-y-4">
          <div className="rounded-xl border border-line bg-slate-50 p-3 text-xs text-slate-600">
            <p><b>Vendor badge code:</b> {mapping?.employeeCode ?? ''}</p>
            <p><b>Event time:</b> {mapping ? formatDateTime(mapping?.punchTime ?? '') : ''}</p>
            <p><b>Device:</b> {(mapping?.deviceId ?? '').slice(0, 8)}… · {mapping?.verificationType}</p>
            <p className="mt-1">The original event is preserved. Mapping creates exactly one attendance punch and recalculates the day.</p>
          </div>
          <EmployeePicker selected={mapEmployee} onSelect={setMapEmployee} label="employee" />
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => { setMapping(null); setMapEmployee([]); }}>Cancel</Button>
            <Button disabled={mapEmployee.length !== 1} loading={false}
              onClick={async () => {
                if (!mapping) return;
                try {
                  const response = await api.post<{ mapped: boolean; alreadyMapped: boolean; message: string }>(`/attendance/quarantine/${mapping?.id ?? ''}/map`, { employeeId: mapEmployee[0] });
                  toast(response.data.message);
                  setMapping(null); setMapEmployee([]);
                  void queryClient.invalidateQueries({ queryKey: ['attendance'] });
                } catch (error) { toast(getErrorMessage(error), 'error'); }
              }}>Save mapping</Button>
          </div>
        </div>
      </Modal>
      <ConfirmDialog open={confirming} title="Reprocess quarantined events" confirmLabel="Reprocess" busy={reprocess.isPending}
        description="Maps unmatched device events to employees by badge code and recomputes affected days. Original events remain as evidence."
        onCancel={() => setConfirming(false)} onConfirm={() => reprocess.mutate()} />
    </div>
  );



}
