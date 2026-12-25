import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { EmployeeAvatar } from '../components/ui/EmployeeAvatar';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { Activity, DoorOpen, RadioTower, ShieldAlert } from 'lucide-react';
import { api, getErrorMessage } from '../lib/api';
import { useHub } from '../lib/hooks/useHub';
import { formatDateTime, formatTime, statusLabel } from '../lib/format';
import { Card } from '../components/ui/Card';
import { Button } from '../components/ui/Button';
import { Input } from '../components/ui/Input';
import { PageHeader } from '../components/ui/PageHeader';
import { Select } from '../components/ui/forms';
import { StatusBadge } from '../components/ui/StatusBadge';
import { EmptyState, ErrorState } from '../components/ui/primitives';
import { Pagination, Toolbar } from '../components/ui/DataTable';
import type { AttendanceLog, DeviceRow, Door, DoorEvent, Page } from '../lib/types';

export function LiveMonitoringPage() {
  const queryClient = useQueryClient();
  const [punches, setPunches] = useState<AttendanceLog[]>([]);
  const [events, setEvents] = useState<DoorEvent[]>([]);
  const [result, setResult] = useState('');
  const [doorId, setDoorId] = useState('');
  const [date, setDate] = useState('');
  const [page, setPage] = useState(1);

  const attendanceHub = useHub<AttendanceLog>('/ws/attendance', {
    PunchReceived: (event) => {
      setPunches((current) => (current.some((item) => item.id === event.id) ? current : [event, ...current].slice(0, 25)));
      void queryClient.invalidateQueries({ queryKey: ['live', 'logs'] });
    }
  });
  const doorHub = useHub<DoorEvent>('/ws/doors', {
    DoorEventReceived: (event) => {
      setEvents((current) => (current.some((item) => item.id === event.id) ? current : [event, ...current].slice(0, 25)));
      void queryClient.invalidateQueries({ queryKey: ['live', 'events'] });
    }
  });
  const deviceHub = useHub<{ deviceId: string; status: string }>('/ws/devices', {
    DeviceStatusChanged: () => void queryClient.invalidateQueries({ queryKey: ['live', 'devices'] })
  });

  const doors = useQuery({ queryKey: ['live', 'doors'], queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const devices = useQuery({ queryKey: ['live', 'devices'], queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const history = useQuery({
    queryKey: ['live', 'events', result, doorId, date, page],
    queryFn: async () => (await api.get<Page<DoorEvent>>('/door-events', { params: { result: result || undefined, doorId: doorId || undefined, from: date ? `${date}T00:00:00Z` : undefined, to: date ? `${date}T23:59:59Z` : undefined, page, pageSize: 20 } })).data
  });
  const punchesQuery = useQuery({ queryKey: ['live', 'logs', date, page], queryFn: async () => (await api.get<Page<AttendanceLog>>('/attendance/logs', { params: { date: date || undefined, page, pageSize: 20 } })).data });

  const stream = useMemo(() => [...punches].sort((a, b) => +new Date(b.punchTime) - +new Date(a.punchTime)), [punches]);
  const deviceList = devices.data?.items ?? [];
  const online = deviceList.filter((device) => device.status === 'online').length;

  return (
    <div className="space-y-5">
      <PageHeader title="Live monitoring" description="Real-time attendance and access events relayed through the server outbox."
        actions={<Button variant="secondary" onClick={() => { setPunches([]); setEvents([]); }}>Clear live buffers</Button>} />
      <div className="grid gap-3 sm:grid-cols-3">
        <Card className="flex items-center gap-3 p-3"><Activity size={16} className={attendanceHub === 'connected' ? 'text-emerald-600' : 'text-amber-600'} />
          <div><p className="text-xs text-slate-500">Attendance stream</p><p className="text-sm font-semibold text-ink">{attendanceHub}</p></div></Card>
        <Card className="flex items-center gap-3 p-3"><DoorOpen size={16} className={doorHub === 'connected' ? 'text-emerald-600' : 'text-amber-600'} />
          <div><p className="text-xs text-slate-500">Access stream</p><p className="text-sm font-semibold text-ink">{doorHub}</p></div></Card>
        <Card className="flex items-center gap-3 p-3"><RadioTower size={16} className={deviceHub === 'connected' ? 'text-emerald-600' : 'text-amber-600'} />
          <div><p className="text-xs text-slate-500">Devices online</p><p className="text-sm font-semibold text-ink">{devices.isLoading ? '—' : `${online}/${deviceList.length}`}</p></div></Card>
      </div>

      <div className="grid gap-4 xl:grid-cols-2">
        <Card>
          <div className="flex items-center justify-between border-b border-line px-4 py-3">
            <h2 className="text-sm font-semibold text-ink">Live punches</h2>
            <StatusBadge status={attendanceHub === 'connected' ? 'online' : 'offline'} label={attendanceHub === 'connected' ? 'Live' : attendanceHub} />
          </div>
          {stream.length === 0 ? <EmptyState title="Waiting for punches" description="No real event has been received since this page opened. Nothing is simulated." />
            : <ul className="max-h-80 divide-y divide-line overflow-y-auto">
              {stream.map((punch) => (
                <li key={punch.id} className="flex items-center gap-3 px-4 py-2.5">
                  <EmployeeAvatar name={punch.employeeName} code={punch.employeeCode} photoUrl={punch.employeePhotoUrl} className="h-8 w-8 text-xs" />
                  <div className="min-w-0 flex-1"><p className="truncate text-sm text-ink">{punch.employeeName ?? punch.employeeCode ?? 'Unmatched badge'}</p>
                    <p className="text-xs text-slate-500">{punch.direction} · {punch.verificationType}</p></div>
                  <Link className="text-xs font-semibold text-accent" to={`/?attendanceLog=${punch.id}`}>View record</Link><time className="text-xs text-slate-400">{formatTime(punch.punchTime)}</time>
                </li>
              ))}
            </ul>}
        </Card>
        <Card>
          <div className="flex items-center justify-between border-b border-line px-4 py-3">
            <h2 className="text-sm font-semibold text-ink">Live access events</h2>
            <StatusBadge status={doorHub === 'connected' ? 'online' : 'offline'} label={doorHub === 'connected' ? 'Live' : doorHub} />
          </div>
          {events.length === 0 ? <EmptyState title="Waiting for access events" description="Events are persisted by the worker before they reach this stream." />
            : <ul className="max-h-80 divide-y divide-line overflow-y-auto">
              {events.map((event) => (
                <li key={event.id} className="flex items-center gap-3 px-4 py-2.5">
                  {['forced', 'held_open'].includes(event.result) ? <ShieldAlert size={15} className="text-rose-600" /> : <DoorOpen size={15} className={event.result === 'granted' ? 'text-emerald-600' : 'text-slate-400'} />}
                  <div className="min-w-0 flex-1"><p className="truncate text-sm text-ink">{event.doorName ?? 'Door'} · {event.employeeName ?? 'Unknown badge'}</p>
                    <p className="text-xs text-slate-500">{statusLabel(event.result)}{event.reason ? ` · ${event.reason}` : ''}</p></div>
                  <time className="text-xs text-slate-400">{formatTime(event.eventTime)}</time>
                </li>
              ))}
            </ul>}
        </Card>
      </div>

      <Toolbar>
        <div className="min-w-44 flex-1"><Input label="Date" type="date" value={date} onChange={(event) => { setDate(event.target.value); setPage(1); }} /></div>
        <div className="min-w-40"><Select label="Result" value={result} onChange={(event) => { setResult(event.target.value); setPage(1); }}>
          <option value="">All results</option><option value="granted">Granted</option><option value="denied">Denied</option>
          <option value="forced">Forced open</option><option value="held_open">Held open</option><option value="opened">Opened</option><option value="closed">Closed</option>
        </Select></div>
        <div className="min-w-44"><Select label="Door" value={doorId} onChange={(event) => { setDoorId(event.target.value); setPage(1); }}>
          <option value="">All doors</option>{(doors.data ?? []).map((door) => <option key={door.id} value={door.id}>{door.name}</option>)}
        </Select></div>
      </Toolbar>

      <Card className="overflow-hidden">
        <div className="border-b border-line px-4 py-3"><h2 className="text-sm font-semibold text-ink">Historical access events</h2></div>
        {history.isLoading ? <p className="p-6 text-sm text-slate-500">Loading access history…</p>
          : history.isError ? <div className="p-4"><ErrorState message={getErrorMessage(history.error)} onRetry={() => void history.refetch()} /></div>
          : (history.data?.items.length ?? 0) === 0 ? <EmptyState title="No access events match" description="Try a different date, result or door." />
          : <div className="overflow-x-auto"><table className="w-full min-w-[720px] text-left text-sm">
            <thead><tr className="border-b border-line bg-slate-50/70 text-[11px] uppercase text-slate-500">
              <th className="px-4 py-2">Time</th><th className="px-4 py-2">Result</th><th className="px-4 py-2">Employee</th><th className="px-4 py-2">Door</th><th className="px-4 py-2">Device</th><th className="px-4 py-2">Reason</th></tr></thead>
            <tbody className="divide-y divide-line">{history.data!.items.map((event) => (
              <tr key={event.id}><td className="whitespace-nowrap px-4 py-2.5">{formatDateTime(event.eventTime)}</td>
                <td className="px-4 py-2.5"><StatusBadge status={event.result} /></td>
                <td className="px-4 py-2.5">{event.employeeName ?? '—'}</td><td className="px-4 py-2.5">{event.doorName ?? '—'}</td>
                <td className="px-4 py-2.5">{event.deviceName ?? '—'}</td><td className="max-w-64 truncate px-4 py-2.5 text-slate-500">{event.reason ?? '—'}</td></tr>
            ))}</tbody></table></div>}
        {history.data && <div className="border-t border-line p-3"><Pagination page={page} pageSize={20} total={history.data.total} onPage={setPage} /></div>}
      </Card>

      <Card className="overflow-hidden">
        <div className="border-b border-line px-4 py-3"><h2 className="text-sm font-semibold text-ink">Recent raw punches</h2></div>
        {punchesQuery.isLoading ? <p className="p-6 text-sm text-slate-500">Loading punches…</p>
          : punchesQuery.isError ? <div className="p-4"><ErrorState message={getErrorMessage(punchesQuery.error)} /></div>
          : (punchesQuery.data?.items.length ?? 0) === 0 ? <EmptyState title="No punches for the selected date" />
          : <div className="overflow-x-auto"><table className="w-full min-w-[640px] text-left text-sm">
            <thead><tr className="border-b border-line bg-slate-50/70 text-[11px] uppercase text-slate-500">
              <th className="px-4 py-2">Punch time</th><th className="px-4 py-2">Employee</th><th className="px-4 py-2">Direction</th><th className="px-4 py-2">Verification</th><th className="px-4 py-2">Processed</th></tr></thead>
            <tbody className="divide-y divide-line">{punchesQuery.data!.items.map((log) => (
              <tr key={log.id}><td className="whitespace-nowrap px-4 py-2.5">{formatDateTime(log.punchTime)}</td>
                <td className="px-4 py-2.5">{log.employeeName ?? log.employeeCode ?? '—'}</td><td className="px-4 py-2.5">{log.direction}</td>
                <td className="px-4 py-2.5">{log.verificationType}</td><td className="px-4 py-2.5"><StatusBadge status={log.isProcessed ? 'processed' : 'pending'} /></td></tr>
            ))}</tbody></table></div>}
      </Card>
    </div>
  );
}
