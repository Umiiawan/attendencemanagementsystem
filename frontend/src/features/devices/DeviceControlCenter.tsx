import { useEffect, useState } from 'react';
import { DeviceDonut } from '../../pages/DashboardCharts';
import { fleetDistribution } from '../../pages/dashboardMetrics';

import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Activity, AlertTriangle, CheckCircle, Cpu, Plus, RotateCcw, Wifi, XCircle } from 'lucide-react';
import { Link } from 'react-router-dom';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useSignalRStore } from '../../lib/signalr';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Drawer } from '../../components/ui/Drawer';
import { PageHeader } from '../../components/ui/PageHeader';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { Kpi } from '../../components/ui/Kpi';
import { DataTable, Pagination } from '../../components/ui/DataTable';
import { Tabs } from '../../components/ui/Tabs';
import { EmptyState, ErrorState, Skeleton } from '../../components/ui/primitives';
import { formatDateTime } from '../../lib/format';
import { NotificationFeed } from '../notifications/components/NotificationFeed';
import { NetworkDiscoveryPage } from '../network-discovery/NetworkDiscoveryPage';

type TabId = 'overview' | 'devices' | 'discovery' | 'network' | 'sync-history' | 'notifications' | 'settings';
type Distribution = { Name: string; Count: number };
interface Dashboard {
  TotalDevices: number; OnlineDevices: number; OfflineDevices: number; ErrorDevices: number; AuthenticationFailedDevices: number;
  DisabledDevices: number; ActiveSyncs: number; PendingSyncs: number; PendingRecovery: number; InterruptedSyncs: number; SyncToday: number;
  FailedSyncsWeek: number; QuarantinedToday: number; LastConnection: string | null; LastAttendanceSync: string | null;
  VendorDistribution: Distribution[]; ProtocolDistribution: Distribution[];
  RecentErrors: { Id: string; Name: string; Code: string; Recovery: string }[];
}
interface Device {
  Id: string; Name: string; Brand: string; Model: string | null; SerialNumber: string | null; FirmwareVersion: string | null;
  IpAddress: string; Port: number; Protocol: string; IsEnabled: boolean; Status: string; SyncIntervalSeconds: number;
  ScheduledSyncEnabled: boolean; LastSeenAt: string | null; LastConnectedAt: string | null; LastSyncAt: string | null;
  LastAttendanceSyncAt: string | null; ConnectionLatencyMs: number | null; LastError: string | null; LastErrorCode: string | null;
  ConsecutiveFailures: number; NextAttemptAt: string | null; Capabilities: string; CredentialsEncrypted: boolean;
  NetworkReachability: string; ProtocolConnectivity: string; Authentication: string; MiddlewareStatus: string;
  MiddlewareDependent: boolean; CanTest: boolean; CanSync: boolean; Busy: boolean; SyncStage: string | null; ActiveRunId: string | null; CancelRequested: boolean; CheckpointPresent: boolean;
}
interface SyncRun {
  Id: string; DeviceId: string; DeviceName?: string; Stage: string; Code: string | null; AttendanceStored: number | null; AccessStored: number | null;
  StartedAt: string | null; CompletedAt: string | null; DurationMs: number | null;
}
interface Page<T> { items: T[]; total: number }
interface Detail { Device: Device; SyncHistory: SyncRun[]; HealthHistory: { Id: string; Action: string; CreatedAt: string; Outcome: string }[] }
const date = (value: string | null) => value ? formatDateTime(value) : 'Not recorded';
const stage = (value: string) => value.replace(/-/g, ' ');
const statusTone = (value: string) => value === 'auth-failed' ? 'error' : value === 'degraded' ? 'warning' : value;
const pageSize = 25;
const selectStyle = 'rounded-xl border border-line bg-white px-3 py-2 text-sm text-ink';
const inputStyle = 'rounded-xl border border-line bg-white px-3 py-2 text-sm text-ink';
const historyColumns = [
  { key: 'stage', header: 'Result / stage', render: (r: SyncRun) => <StatusBadge status={r.Stage === 'completed' ? 'online' : r.Stage === 'failed' ? 'error' : 'warning'} label={stage(r.Stage)} /> },
  { key: 'code', header: 'Outcome', render: (r: SyncRun) => r.Code ?? '—' },
  { key: 'counts', header: 'New records', render: (r: SyncRun) => `Attendance: ${r.AttendanceStored ?? '—'} · Access: ${r.AccessStored ?? '—'}` },
  { key: 'start', header: 'Started', render: (r: SyncRun) => date(r.StartedAt) },
  { key: 'end', header: 'Completed', render: (r: SyncRun) => date(r.CompletedAt) },
  { key: 'duration', header: 'Duration', render: (r: SyncRun) => r.DurationMs == null ? '—' : `${Math.round(r.DurationMs / 1000)} s` },
];
function HealthBadge({ device }: { device: Device }) { return <StatusBadge status={statusTone(device.Status)} label={stage(device.Status)} />; }

export function DeviceControlCenter() {
  const admin = useAuthStore(s => s.hasRole('admin'));
  const hasPermission = useAuthStore(s => s.hasPermission);
  const canSync = hasPermission('devices.sync');
  const canDiscover = hasPermission('devices.discovery');
  const canNotify = hasPermission('notifications.view');
  const signalR = useSignalRStore();
  const queryClient = useQueryClient();
  const toast = useToast();
  const [tab, setTab] = useState<TabId>('overview');
  const [search, setSearch] = useState('');
  const [brand, setBrand] = useState('');
  const [status, setStatus] = useState('');
  const [protocol, setProtocol] = useState('');
  const [page, setPage] = useState(1);
  const [historyPage, setHistoryPage] = useState(1);
  const [historyFilter, setHistoryFilter] = useState('');
  const [legacyHistory, setLegacyHistory] = useState(false);
  const [view, setView] = useState<'table' | 'cards'>('table');
  const [selected, setSelected] = useState<string | null>(null);
  const refresh = () => { void queryClient.invalidateQueries({ queryKey: ['fleet'] }); };
  const dashboard = useQuery({ queryKey: ['fleet', 'dashboard'], queryFn: async () => (await api.get<Dashboard>('/device-control/dashboard')).data, refetchInterval: 10000 });
  const devices = useQuery({ queryKey: ['fleet', 'devices', page, search, brand, status, protocol], queryFn: async () => (await api.get<Page<Device>>('/device-control/devices', { params: { page, pageSize, search, brand, status, protocol } })).data, refetchInterval: 5000 });
  const history = useQuery({ queryKey: ['fleet', 'history', historyPage, historyFilter, legacyHistory], queryFn: async () => (await api.get<Page<SyncRun>>(legacyHistory ? '/device-control/legacy-sync-history' : '/device-control/sync-history', { params: { page: historyPage, pageSize, succeeded: !legacyHistory ? historyFilter || undefined : undefined } })).data, enabled: tab === 'sync-history', refetchInterval: 5000 });
  const detail = useQuery({ queryKey: ['fleet', 'detail', selected], queryFn: async () => (await api.get<Detail>(`/device-control/devices/${selected}`)).data, enabled: !!selected, refetchInterval: 3000 });
  const protocols = useQuery({ queryKey: ['fleet', 'protocols'], queryFn: async () => (await api.get<{ Id: string; Name: string; Description: string; Capabilities: string[] }[]>('/device-control/supported-protocols')).data, enabled: tab === 'settings' });
  const action = useMutation({
    mutationFn: async ({ id, operation }: { id: string; operation: string }) => {
      if (operation === 'diagnostics') return (await api.get(`/devices/${id}/diagnostics`)).data as { connected?: boolean; message?: string };
      return (await api.post(`/device-control/devices/${id}/${operation}`)).data as { Succeeded?: boolean; Connected?: boolean; Message?: string };
    },
    onSuccess: result => {
      const outcome = result as { Succeeded?: boolean; Connected?: boolean; connected?: boolean; Message?: string; message?: string };
      const failed = outcome.Succeeded === false || outcome.Connected === false || outcome.connected === false;
      toast(outcome.Message ?? outcome.message ?? 'Device operation completed', failed ? 'error' : 'success');
      refresh();
    }, onError: err => { toast(getErrorMessage(err), 'error'); refresh(); }
  });
  const cancel = useMutation({
    mutationFn: async ({ id, runId }: { id: string; runId: string }) => api.post(`/device-control/devices/${id}/sync-runs/${runId}/cancel`),
    onSuccess: () => { toast('Cancellation requested; previously stored records are retained.'); refresh(); },
    onError: err => { toast(getErrorMessage(err), 'error'); refresh(); }
  });
  const schedule = useMutation({
    mutationFn: async ({ id, enabled, intervalSeconds }: { id: string; enabled: boolean; intervalSeconds: number }) => api.put(`/device-control/devices/${id}/schedule`, { enabled, intervalSeconds }),
    onSuccess: () => { toast('Schedule saved'); refresh(); }, onError: err => toast(getErrorMessage(err), 'error')
  });
  useEffect(() => { void signalR.start(); }, [signalR.start]);
  useEffect(() => {
    const connection = signalR.connection;
    if (!connection || !signalR.isConnected) return;
    void signalR.subscribeToNotifications().catch(() => {});
    const update = () => { void queryClient.invalidateQueries({ queryKey: ['fleet'] }); };
    const events = ['DeviceStatusChanged', 'DeviceHealthUpdated', 'DeviceSynchronizationStarted', 'DeviceSynchronizationCompleted', 'DeviceSynchronizationFailed', 'DeviceSynchronizationProgress'];
    events.forEach(event => connection.on(event, update));
    update();
    return () => events.forEach(event => connection.off(event, update));
  }, [signalR.connection, signalR.isConnected, signalR.subscribeToNotifications, queryClient, canNotify]);

  const d = dashboard.data;
  const tabs: { id: TabId; label: string }[] = [{ id: 'overview', label: 'Overview' }, { id: 'devices', label: 'Devices' },
    ...(canDiscover ? [{ id: 'discovery' as const, label: 'Discover' }] : []), ...(admin ? [{ id: 'network' as const, label: 'Network' }] : []),
    { id: 'sync-history', label: 'Sync History' }, ...(canNotify ? [{ id: 'notifications' as const, label: 'Notifications' }] : []), { id: 'settings', label: 'Settings' }];
  const busy = (row: Device) => row.Busy || (action.isPending && action.variables?.id === row.Id) || schedule.isPending;
  const run = (row: Device, operation: string) => action.mutate({ id: row.Id, operation });
  const actions = (row: Device) => <div className="flex flex-wrap gap-2">
    <Button variant="secondary" onClick={() => setSelected(row.Id)}>Details</Button>
    {canSync && row.CanSync && row.IsEnabled && <Button variant="secondary" disabled={busy(row)} onClick={() => run(row, 'sync')}>{row.LastError ? 'Retry sync' : 'Sync now'}</Button>}
  </div>;
  const deviceCols = [
    { key: 'name', header: 'Device', render: (row: Device) => <div><strong>{row.Name}</strong><p className="text-xs text-slate-500">{row.Model ?? row.Brand} · {row.MiddlewareDependent ? 'Local middleware' : 'Direct LAN'}</p></div> },
    { key: 'endpoint', header: 'Endpoint', render: (row: Device) => <div>{row.IpAddress}:{row.Port}<p className="text-xs text-slate-500">{row.Protocol.toUpperCase()}</p></div> },
    { key: 'health', header: 'Health', render: (row: Device) => <HealthBadge device={row} /> },
    { key: 'sync', header: 'Synchronization', render: (row: Device) => <div>{row.SyncStage ? stage(row.SyncStage) : row.ScheduledSyncEnabled ? 'Scheduled' : 'Manual only'}<p className="text-xs text-slate-500">{date(row.LastSyncAt)}</p></div> },
    { key: 'latency', header: 'Last probe', render: (row: Device) => row.ConnectionLatencyMs == null ? '—' : `${row.ConnectionLatencyMs} ms` },
    { key: 'actions', header: 'Actions', render: actions }
  ];
  return <div className="fleet-center space-y-4">
    <PageHeader title="Device Control Center" description="Offline-first fleet monitoring, diagnostics and synchronization" actions={<div className="flex flex-wrap gap-2"><Button variant="secondary" onClick={refresh}><RotateCcw size={16}/> Refresh</Button>{admin && <Button onClick={() => setTab('discovery')}><Plus size={16}/> Add Device</Button>}</div>}/>
    <div role="status" className="flex items-center gap-2 rounded-xl border border-line bg-white p-3 text-sm text-ink"><span className={`h-2 w-2 rounded-full ${signalR.isConnected ? 'bg-emerald-500' : 'bg-amber-500'}`}/>{signalR.isConnected ? 'Real-time: Live' : 'Real-time unavailable · local polling active'}</div>
    <Tabs items={tabs} active={tab} onChange={value => setTab(value as TabId)}/>
    {tab === 'overview' && (dashboard.isLoading ? <Skeleton rows={5}/> : dashboard.isError ? <ErrorState message={getErrorMessage(dashboard.error)} onRetry={() => void dashboard.refetch()}/> : d && <>
      <div className="dashboard-kpis grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Kpi label="Registered" value={d.TotalDevices} icon={<Cpu size={18}/>}/><Kpi label="Online" value={d.OnlineDevices} icon={<CheckCircle size={18}/>} tone="green"/>
        <Kpi label="Offline" value={d.OfflineDevices} icon={<XCircle size={18}/>} tone="red"/><Kpi label="Degraded" value={d.ErrorDevices} icon={<AlertTriangle size={18}/>} tone="amber"/>
      </div>
      <div className="grid gap-4 xl:grid-cols-[1fr_1.5fr]">
        <Card><div className="border-b border-line px-4 py-3"><h3 className="font-semibold text-ink">Fleet availability</h3></div><DeviceDonut {...fleetDistribution(d)}/><div className="grid grid-cols-2 gap-3 border-t border-line p-4 text-sm"><div><p className="text-xs text-slate-500">Auth failed</p><strong className="text-rose-700">{d.AuthenticationFailedDevices}</strong></div><div><p className="text-xs text-slate-500">Disabled</p><strong>{d.DisabledDevices}</strong></div></div></Card>
        <Card><div className="flex items-center gap-2 border-b border-line px-4 py-3"><Activity size={17} className="text-accent"/><h3 className="font-semibold text-ink">Synchronization activity</h3></div>
          <div className="grid grid-cols-2 gap-3 p-4 sm:grid-cols-3">{[
            ['Active syncs', d.ActiveSyncs], ['Pending recovery', d.PendingRecovery], ['Due for sync', d.PendingSyncs], ['Interrupted syncs', d.InterruptedSyncs],
            ['Completed today (UTC)', d.SyncToday], ['Failed syncs · 7 days', d.FailedSyncsWeek], ['Quarantined today (UTC)', d.QuarantinedToday]
          ].map(([label,count]) => <div key={label} className="rounded-lg border border-line p-3"><p className="text-xs text-slate-500">{label}</p><p className="mt-1 text-lg font-semibold tabular-nums text-ink">{count}</p></div>)}</div>
        </Card>
      </div>
      <Card className="grid gap-4 p-4 sm:grid-cols-2"><div><p className="text-xs text-slate-500">Latest successful connection</p><strong>{date(d.LastConnection)}</strong></div><div><p className="text-xs text-slate-500">Latest confirmed attendance sync</p><strong>{date(d.LastAttendanceSync)}</strong></div></Card>
      <div className="grid gap-4 md:grid-cols-2">{[{ name: 'Vendor distribution', data: d.VendorDistribution }, { name: 'Protocol distribution', data: d.ProtocolDistribution }].map(group => <Card className="p-4" key={group.name}><h3 className="mb-3 font-semibold">{group.name}</h3>{!group.data.length && <p className="text-sm text-slate-500">No devices registered.</p>}{group.data.map(item => <div key={item.Name} className="mb-3"><div className="flex justify-between text-sm"><span>{item.Name}</span><strong>{item.Count}</strong></div><div className="mt-1 h-2 overflow-hidden rounded-full bg-slate-100"><div className="h-full rounded-full bg-accent" style={{ width: `${item.Count / Math.max(1, d.TotalDevices) * 100}%` }}/></div></div>)}</Card>)}</div>
      <Card className="p-4"><h3 className="mb-3 font-semibold">Recent device errors</h3>{!d.RecentErrors.length ? <p className="text-sm text-slate-500">No recorded errors.</p> : d.RecentErrors.map(error => <button key={error.Id} onClick={() => setSelected(error.Id)} className="block w-full border-b border-line p-3 text-left"><strong>{error.Name} · {error.Code}</strong><p className="text-sm text-slate-500">{error.Recovery}</p></button>)}</Card>
      <div className="flex flex-wrap gap-2"><Button onClick={() => setTab('devices')}>Manage fleet</Button>{admin && <Button variant="secondary" onClick={() => setTab('network')}><Wifi size={16}/> Network diagnostics</Button>}</div>
    </>)}
    {tab === 'devices' && <Card className="space-y-4 p-4">
      <div className="flex flex-wrap gap-2">
        <input aria-label="Search devices" placeholder="Name, IP, model or serial" value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} className={`${inputStyle} min-w-48 flex-1`}/>
        <select aria-label="Vendor" className={selectStyle} value={brand} onChange={e => { setBrand(e.target.value); setPage(1); }}><option value="">All vendors</option>{d?.VendorDistribution.map(x => <option key={x.Name}>{x.Name}</option>)}</select>
        <select aria-label="Connection status" className={selectStyle} value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="">All statuses</option>{['online','offline','degraded','auth-failed','disabled'].map(x => <option key={x} value={x}>{stage(x)}</option>)}</select>
        <select aria-label="Protocol" className={selectStyle} value={protocol} onChange={e => { setProtocol(e.target.value); setPage(1); }}><option value="">All protocols</option>{d?.ProtocolDistribution.map(x => <option key={x.Name}>{x.Name}</option>)}</select>
        <Button variant={view === 'table' ? 'primary' : 'secondary'} onClick={() => setView('table')} aria-pressed={view === 'table'}>Table</Button><Button variant={view === 'cards' ? 'primary' : 'secondary'} onClick={() => setView('cards')} aria-pressed={view === 'cards'}>Cards</Button>
      </div>
      {devices.isLoading ? <Skeleton rows={5}/> : devices.isError ? <ErrorState message={getErrorMessage(devices.error)} onRetry={() => void devices.refetch()}/> : !devices.data?.items.length ? <EmptyState title="No devices found" description="Adjust filters or register a device."/> : <>
        {view === 'table' ? <DataTable rows={devices.data.items} columns={deviceCols} rowKey={r => r.Id}/> : <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-3">{devices.data.items.map(row => <Card key={row.Id} className="space-y-3 p-4"><div className="flex justify-between gap-2"><strong>{row.Name}</strong><HealthBadge device={row}/></div><p className="text-sm text-slate-500">{row.Model ?? row.Brand} · {row.IpAddress}:{row.Port}</p><p className="text-sm">{row.MiddlewareDependent ? 'Local middleware' : 'Direct LAN'} · {row.SyncStage ? stage(row.SyncStage) : row.ScheduledSyncEnabled ? 'Scheduled' : 'Manual only'}</p>{actions(row)}</Card>)}</div>}
        <Pagination page={page} pageSize={pageSize} total={devices.data.total} onPage={setPage}/>
      </>}
    </Card>}
    {(tab === 'discovery' || tab === 'network') && admin && <NetworkDiscoveryPage embedded/>}
    {tab === 'sync-history' && <Card className="space-y-3 p-4"><div className="flex flex-wrap gap-2"><Button variant={!legacyHistory ? 'primary' : 'secondary'} onClick={() => { setLegacyHistory(false); setHistoryPage(1); }}>Fleet history</Button><Button variant={legacyHistory ? 'primary' : 'secondary'} onClick={() => { setLegacyHistory(true); setHistoryPage(1); }}>Previous history</Button></div>{legacyHistory ? <p className="text-sm text-slate-500">Historical outbox outcomes retained before fleet tracking began. Record counts are unavailable.</p> : <select aria-label="Sync result" className={selectStyle} value={historyFilter} onChange={e => { setHistoryFilter(e.target.value); setHistoryPage(1); }}><option value="">All results</option><option value="true">Completed</option><option value="false">Failed</option></select>}
      {history.isLoading ? <Skeleton rows={5}/> : history.isError ? <ErrorState message={getErrorMessage(history.error)} onRetry={() => void history.refetch()}/> : !history.data?.items.length ? <EmptyState title="No fleet sync history" description="New synchronization runs will be recorded here."/> : <><DataTable rows={history.data.items} rowKey={r => r.Id} columns={[{ key: 'device', header: 'Device', render: r => <button className="text-accent" onClick={() => setSelected(r.DeviceId)}>{r.DeviceName ?? r.DeviceId}</button> }, ...historyColumns]}/><Pagination page={historyPage} pageSize={pageSize} total={history.data.total} onPage={setHistoryPage}/></>}
    </Card>}
    {tab === 'notifications' && canNotify && <NotificationFeed/>}
    {tab === 'settings' && <Card className="space-y-4 p-4"><h3 className="font-semibold">Supported adapters</h3>{protocols.isError ? <ErrorState message={getErrorMessage(protocols.error)} onRetry={() => void protocols.refetch()}/> : protocols.isLoading ? <Skeleton rows={3}/> : <div className="grid gap-3 md:grid-cols-2">{protocols.data?.map(p => <Card key={p.Id} className="p-4"><strong>{p.Name}</strong><p className="text-sm text-slate-500">{p.Description}</p><p className="mt-2 text-sm">{p.Capabilities.join(' · ')}</p></Card>)}</div>}<p className="text-sm text-slate-500">eSSL, Realtime, Nitgen and unidentified OEM: pending validated protocol or SDK. Adapter availability does not confirm hardware compatibility.</p></Card>}
    <Drawer open={!!selected} onClose={() => setSelected(null)} title={detail.data?.Device.Name ?? 'Device details'} subtitle="Health, controls and local synchronization">
      {detail.isLoading ? <Skeleton rows={4}/> : detail.isError ? <ErrorState message={getErrorMessage(detail.error)} onRetry={() => void detail.refetch()}/> : detail.data && <DeviceDetails key={detail.data.Device.Id} detail={detail.data} admin={admin} busy={busy(detail.data.Device)} run={operation => run(detail.data!.Device, operation)} cancelSync={() => { const row = detail.data!.Device; if (row.ActiveRunId) cancel.mutate({ id: row.Id, runId: row.ActiveRunId }); }} cancelPending={cancel.isPending} saveSchedule={(enabled, intervalSeconds) => schedule.mutate({ id: detail.data!.Device.Id, enabled, intervalSeconds })}/>}
    </Drawer>
  </div>;
}

function DeviceDetails({ detail, admin, busy, run, saveSchedule, cancelSync, cancelPending }: { detail: Detail; admin: boolean; busy: boolean; run: (operation: string) => void; saveSchedule: (enabled: boolean, interval: number) => void; cancelSync: () => void; cancelPending: boolean }) {
  const canSync = useAuthStore(s => s.hasPermission('devices.sync'));
  const row = detail.Device;
  const [enabled, setEnabled] = useState(row.ScheduledSyncEnabled);
  const [interval, setInterval] = useState(row.SyncIntervalSeconds);
  const toast = useToast();
  const info = [
    ['Endpoint', `${row.IpAddress}:${row.Port}`], ['Transport', row.MiddlewareDependent ? 'Local middleware' : 'Direct LAN'],
    ['Protocol', row.Protocol], ['Model', row.Model ?? 'Unknown'], ['Serial', row.SerialNumber ?? 'Unknown'], ['Firmware', row.FirmwareVersion ?? 'Not retrieved'],
    ['Last connection', date(row.LastConnectedAt)], ['Last communication', date(row.LastSeenAt)], ['Last event sync', date(row.LastSyncAt)],
    ['Last attendance sync', date(row.LastAttendanceSyncAt)], ['Last successful probe latency', row.ConnectionLatencyMs == null ? 'Not measured' : `${row.ConnectionLatencyMs} ms`],
    ['Consecutive failures', row.ConsecutiveFailures], ['Retry after', date(row.NextAttemptAt)], ['Checkpoint', row.CheckpointPresent ? 'Stored' : 'None'],
    ['Credentials', row.CredentialsEncrypted ? 'Protected credentials stored' : 'No stored credentials'],
    ['Network', row.NetworkReachability], ['Protocol health', row.ProtocolConnectivity], ['Authentication', row.Authentication], ['Middleware', row.MiddlewareStatus]
  ];
  async function exportDiagnostics() {
    try {
      const response = await api.get(`/device-control/devices/${row.Id}/diagnostic-export`);
      const url = URL.createObjectURL(new Blob([JSON.stringify(response.data, null, 2)], { type: 'application/json' }));
      const a = document.createElement('a'); a.href = url; a.download = 'device-diagnostics.json'; a.click(); URL.revokeObjectURL(url);
    } catch (error) { toast(getErrorMessage(error), 'error'); }
  }
  return <div className="space-y-5">
    <div className="flex flex-wrap items-center gap-2"><HealthBadge device={row}/>{row.SyncStage && <StatusBadge status="warning" label={stage(row.SyncStage)}/>} {busy && <span role="status" className="text-sm">Operation in progress…</span>}</div>
    {row.LastError && <Card className="border-amber-400 p-3"><strong>{row.LastErrorCode}</strong><p className="text-sm">{row.LastError}</p></Card>}
    <dl className="grid grid-cols-2 gap-3 text-sm">{info.map(([key, val]) => <div key={key}><dt className="text-slate-500">{key}</dt><dd className="break-words font-medium">{val}</dd></div>)}</dl>
    <Card className="p-3"><strong>Adapter capabilities</strong><p className="mt-1 text-sm">{row.Capabilities}</p><p className="mt-2 text-xs text-slate-500">Capability is adapter-level, not proof of physical compatibility. Cancellation stops the local sync job where possible; committed records remain. No physical disconnect command is issued.</p></Card>
    {(admin || canSync) && <><div className="flex flex-wrap gap-2">
      {admin && row.CanTest && <><Button disabled={busy} variant="secondary" onClick={() => run('test')}>Test connection</Button>{!row.IsEnabled && <Button disabled={busy} variant="secondary" onClick={() => run('connect')}>Connect and enable</Button>}<Button disabled={busy || !row.IsEnabled} variant="secondary" onClick={() => run('reconnect')}>Reconnect (probe)</Button><Button disabled={busy} variant="secondary" onClick={() => run('diagnostics')}>Refresh diagnostics</Button></>}
      {canSync && row.ActiveRunId && <Button variant="secondary" disabled={row.CancelRequested || cancelPending} onClick={cancelSync}>{row.CancelRequested ? "Cancellation requested" : "Cancel synchronization"}</Button>}
      {canSync && row.CanSync && <Button disabled={busy || !row.IsEnabled} onClick={() => run('sync')}>{row.LastError ? 'Retry synchronization' : 'Sync now'}</Button>}
      {admin && <Button disabled={busy} variant="secondary" onClick={() => run(row.IsEnabled ? 'disconnect' : 'resume')}>{row.IsEnabled ? 'Disconnect collection' : 'Enable device'}</Button>}
      {admin && <Button variant="secondary" onClick={exportDiagnostics}>Export diagnostics</Button>}
      {admin && !busy && <Link className="inline-flex items-center rounded-xl border border-line px-4 py-2 text-sm font-semibold text-accent" to={`/devices?edit=${row.Id}`}>Edit configuration</Link>}
    </div>{canSync && row.CanSync && <form className="space-y-3 rounded-xl border border-line p-4" onSubmit={e => { e.preventDefault(); saveSchedule(enabled, interval); }}><h3 className="font-semibold">Synchronization schedule</h3><label className="flex gap-2"><input type="checkbox" checked={enabled} onChange={e => setEnabled(e.target.checked)}/> Enable scheduled synchronization</label><label className="block text-sm">Polling interval (seconds)<input className={`ml-2 ${inputStyle} w-24`} type="number" min={1} max={3600} required value={interval} onChange={e => setInterval(Number(e.target.value))}/></label><Button type="submit" disabled={busy || interval < 1 || interval > 3600}>Save schedule</Button></form>}</>}
    <h3 className="font-semibold">Recent connection probes</h3>{detail.HealthHistory.length ? <ul className="divide-y divide-line rounded-xl border border-line">{detail.HealthHistory.map(x => <li key={x.Id} className="flex flex-wrap justify-between gap-2 p-3 text-sm"><span>{x.Action === 'device.diagnostics' ? 'Diagnostics' : x.Action === 'device.connect' ? 'Connect' : x.Action === 'device.reconnect' ? 'Reconnect' : 'Connection test'} · {x.Outcome}</span><span className="text-slate-500">{date(x.CreatedAt)}</span></li>)}</ul> : <p className="text-sm text-slate-500">No recent probes recorded.</p>}
    <h3 className="font-semibold">Recent synchronization history</h3>{detail.SyncHistory.length ? <DataTable rows={detail.SyncHistory} columns={historyColumns} rowKey={r => r.Id}/> : <EmptyState title="No sync runs" description="History begins with the next synchronization."/>}
  </div>;
}
