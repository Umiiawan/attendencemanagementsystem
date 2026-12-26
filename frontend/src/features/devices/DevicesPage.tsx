import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plug, Plus, RadioTower, RefreshCw, Users } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { errorCodeText, formatDateTime } from '../../lib/format';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Drawer } from '../../components/ui/Drawer';
import { Tabs } from '../../components/ui/Tabs';
import { Checkbox, FormGrid, Select } from '../../components/ui/forms';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { DataTable, Pagination, Toolbar } from '../../components/ui/DataTable';
import { Modal } from '../../components/ui/Modal';
import { discoveryPrefill } from './discoveryPrefill';
import { EmptyState, ErrorState } from '../../components/ui/primitives';
import type { DeviceRow, DeviceSyncStatus, DoorEvent, EmployeeSyncStatus, Page } from '../../lib/types';

interface DeviceForm {
  name: string; brand: string; model: string; serialNumber: string; ipAddress: string; port: number; protocol: string;
  timeZone: string; timeoutSeconds: number; syncIntervalSeconds: number; isEnabled: boolean;
  username: string; password: string; communicationKey: string;
}
const emptyForm: DeviceForm = {
  name: '', brand: 'hikvision', model: '', serialNumber: '', ipAddress: '', port: 80, protocol: 'http',
  timeZone: 'Asia/Karachi', timeoutSeconds: 5, syncIntervalSeconds: 30, isEnabled: true,
  username: '', password: '', communicationKey: ''
};
type TabId = 'configuration' | 'credentials' | 'capabilities' | 'diagnostics' | 'sync' | 'employees' | 'events';

export function DevicesPage() {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canSync = hasPermission('devices.sync');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<DeviceRow | null>(null);
  const [selected, setSelected] = useState<DeviceRow | null>(null);
  const [form, setForm] = useState<DeviceForm>(emptyForm);
  const [error, setError] = useState('');
  const [inferred, setInferred] = useState(false);
  const [syncing, setSyncing] = useState<DeviceRow | null>(null);
  const [deleting, setDeleting] = useState<DeviceRow | null>(null);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const editId = params.get('edit');
    if (editId && admin) {
      void api.get<DeviceRow>(`/devices/${editId}`).then(result => startEdit(result.data)).catch(error => toast(getErrorMessage(error), 'error'));
      return;
    }
    const ip = params.get('ip');
    if (!ip) return;
    setEditing(null);
    setInferred(true);
    setForm({ ...emptyForm, ...discoveryPrefill(params) });
    setError('');
    setOpen(true);
  }, []);

  const devices = useQuery({
    queryKey: ['devices', page, search, status],
    queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page, pageSize: 12, search: search || undefined, status: status || undefined } })).data
  });

  const save = useMutation({
    mutationFn: async () => {
      const payload = {
        name: form.name.trim(), brand: form.brand, model: form.model || null, serialNumber: form.serialNumber || null,
        ipAddress: form.ipAddress.trim(), port: form.port, protocol: form.protocol, timeZone: form.timeZone || null,
        timeoutSeconds: form.timeoutSeconds, syncIntervalSeconds: form.syncIntervalSeconds, isEnabled: form.isEnabled,
        credentials: form.username || form.password || form.communicationKey
          ? { username: form.username || null, password: form.password || null, communicationKey: form.communicationKey || null }
          : undefined
      };
      return editing ? api.put(`/devices/${editing.id}`, payload) : api.post('/devices', payload);
    },
    onSuccess: () => {
      toast(editing ? 'Device updated' : 'Device created');
      setOpen(false);
      setEditing(null);
      void queryClient.invalidateQueries({ queryKey: ['devices'] });
      if (selected) void api.get<DeviceRow>(`/devices/${selected.id}`).then((response) => setSelected(response.data)).catch(() => setSelected(null));
    },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const remove = useMutation({
    mutationFn: async (id: string) => api.delete(`/devices/${id}`),
    onSuccess: () => { toast('Device deleted'); setDeleting(null); void queryClient.invalidateQueries({ queryKey: ['devices'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  function startCreate() { setInferred(false); setEditing(null); setForm(emptyForm); setError(''); setOpen(true); }
  function startEdit(device: DeviceRow) {
    setInferred(false);
    setEditing(device);
    setError('');
    setForm({
      name: device.name, brand: device.brand, model: device.model ?? '', serialNumber: device.serialNumber ?? '',
      ipAddress: device.ipAddress, port: device.port, protocol: device.protocol, timeZone: device.timeZone ?? '',
      timeoutSeconds: device.timeoutSeconds, syncIntervalSeconds: device.syncIntervalSeconds, isEnabled: device.isEnabled,
      username: '', password: '', communicationKey: ''
    });
    setSelected(null);
    setOpen(true);
  }
  const deviceItems = devices.data?.items ?? [];

  return (
    <div className="space-y-5">
      <PageHeader title="Devices" description="Readers, controllers and their synchronization state."
        actions={admin ? <Button onClick={startCreate}><Plus size={16} />Add device</Button> : undefined} />
      <Toolbar>
        <div className="min-w-56 flex-1"><Input label="Search" value={search} onChange={(event) => { setSearch(event.target.value); setPage(1); }} placeholder="Name, model, address" /></div>
        <div className="min-w-36"><Select label="Status" value={status} onChange={(event) => { setStatus(event.target.value); setPage(1); }}>
          <option value="">All</option><option value="online">Online</option><option value="offline">Offline</option><option value="error">Error</option><option value="disabled">Disabled</option>
        </Select></div>
      </Toolbar>
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
        {deviceItems.map((device) => (
          <Card key={device.id} className="flex flex-col gap-3 p-5">
            <div className="flex items-start justify-between gap-2">
              <div className="flex items-center gap-2"><span className="brand-soft grid h-9 w-9 place-items-center rounded-xl"><RadioTower size={17} /></span>
                <div><h2 className="font-semibold text-ink">{device.name}</h2><p className="text-xs capitalize text-slate-500">{device.brand}{device.model ? ` · ${device.model}` : ''}</p></div></div>
              <StatusBadge status={device.isEnabled ? device.status : 'disabled'} />
            </div>
            <p className="font-mono text-xs text-slate-600">{device.ipAddress}:{device.port} · {device.protocol}</p>
            <p className="text-xs text-slate-500">{device.lastSyncAt ? `Last sync ${formatDateTime(device.lastSyncAt)}` : 'Never synchronized'}{device.lastError ? ` · ${errorCodeText(device.lastError)}` : ''}</p>
            <div className="mt-auto flex flex-wrap gap-2">
              <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => setSelected(device)}>Manage</Button>
              {admin && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(device)}>Edit</Button>}
              {canSync && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => setSyncing(device)}>Sync</Button>}
            </div>
          </Card>
        ))}
      </div>
      {devices.isLoading && <Card className="p-6 text-sm text-slate-500">Loading devices…</Card>}
      {devices.isError && <ErrorState message={getErrorMessage(devices.error)} onRetry={() => void devices.refetch()} />}
      {!devices.isLoading && !devices.isError && deviceItems.length === 0 && <Card><EmptyState title="No devices configured" description="Add a Hikvision ISAPI or ZKTeco TCP/IP device. ZKTeco supports read-only attendance pull." /></Card>}
      {devices.data && deviceItems.length > 0 && <Pagination page={page} pageSize={12} total={devices.data.total} onPage={setPage} />}

      <Drawer open={Boolean(selected)} title={selected?.name ?? 'Device'} subtitle={selected ? `${selected.brand} · ${selected.ipAddress}:${selected.port}` : ''} onClose={() => setSelected(null)} width="max-w-3xl">
        {selected && <DeviceDetail device={selected} onEdit={() => startEdit(selected)} onChanged={() => { void devices.refetch(); if (selected) void api.get<DeviceRow>(`/devices/${selected.id}`).then((response) => setSelected(response.data)); }} />}
      </Drawer>

      <ModalForm open={open} title={editing ? 'Edit device' : 'Add device'} onClose={() => setOpen(false)}>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
          {inferred && <p className="rounded-xl border border-line p-3 text-sm">Manufacturer and transport are inferred from network hints, not verified. Use discovery’s Verify TCP/UDP workflow first. Manual registration does not verify compatibility; collection is disabled by default.</p>}
          <FormGrid>
            <Input label="Device name" required maxLength={100} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
            <Select label="Manufacturer" value={form.brand} onChange={(event) => setForm({ ...form, brand: event.target.value, protocol: event.target.value === 'zkteco' ? 'tcp' : ['anviz-local','suprema-biostar2'].includes(event.target.value) ? 'https' : 'http', port: event.target.value === 'zkteco' ? 4370 : event.target.value === 'anviz-local' ? 5011 : event.target.value === 'suprema-biostar2' ? 443 : 80 })}>
              <option value="hikvision">Hikvision (ISAPI)</option><option value="zkteco">ZKTeco (TCP/IP)</option><option value="dahua">Dahua CGI (access events only)</option><option value="anviz-local">Anviz Local Web API (local SDK service)</option><option value="suprema-biostar2">Suprema BioStar 2 (access only)</option><optgroup label="Unavailable — vendor SDK/documentation required">{['essl', 'realtime', 'nitgen', 'am/oem'].map(v => <option key={v} value={v} disabled>{v}</option>)}</optgroup>
            </Select>
          </FormGrid>
          <FormGrid>
            <Input label="Model" maxLength={50} value={form.model} onChange={(event) => setForm({ ...form, model: event.target.value })} />
            <Input label={['anviz-local','suprema-biostar2'].includes(form.brand) ? "Middleware terminal ID" : "Serial number"} required={['anviz-local','suprema-biostar2'].includes(form.brand)} maxLength={100} value={form.serialNumber} onChange={(event) => setForm({ ...form, serialNumber: event.target.value })} />
          </FormGrid>
          <FormGrid columns={3}>
            <Input label={['anviz-local','suprema-biostar2'].includes(form.brand) ? "Local middleware IP" : "IP address or hostname"} required value={form.ipAddress} onChange={(event) => setForm({ ...form, ipAddress: event.target.value })} hint="Private LAN address recommended" />
            <Input label="Port" type="number" min={1} max={65535} value={form.port} onChange={(event) => setForm({ ...form, port: Number(event.target.value) })} />
            <Select label="Protocol" value={form.protocol} onChange={(event) => setForm({ ...form, protocol: event.target.value })}>
              {(['anviz-local','suprema-biostar2'].includes(form.brand) ? ['https'] : ['http', 'https', 'isapi', 'tcp', 'udp', 'sdk']).map((protocol) => <option key={protocol} value={protocol}>{protocol.toUpperCase()}</option>)}
            </Select>
          </FormGrid>
          <FormGrid columns={3}>
            <Input label="Device time zone" value={form.timeZone} onChange={(event) => setForm({ ...form, timeZone: event.target.value })} hint="IANA or Windows id" />
            <Input label="Timeout (sec)" type="number" min={1} max={120} value={form.timeoutSeconds} onChange={(event) => setForm({ ...form, timeoutSeconds: Number(event.target.value) })} />
            <Input label="Sync interval (sec)" type="number" min={1} max={3600} value={form.syncIntervalSeconds} onChange={(event) => setForm({ ...form, syncIntervalSeconds: Number(event.target.value) })} />
          </FormGrid>
          {['anviz-local','suprema-biostar2'].includes(form.brand) && <p className="rounded-xl border border-line p-3 text-sm">Configure the existing local middleware service, not the terminal IP. Use trusted HTTPS and the numeric terminal ID. One terminal per IP/port is currently supported. {form.brand === 'anviz-local' ? 'Connect the terminal in Anviz first and set its exact time zone; the local API password is required.' : 'Use a BioStar 2 local account with permission to list devices and search events. No attendance punches are imported.'}</p>}
          <Checkbox label="Device enabled (polled by the worker)" checked={form.isEnabled} onChange={(value) => setForm({ ...form, isEnabled: value })} />
          <div className="rounded-xl border border-line bg-slate-50 p-3">
            <p className="text-sm font-medium text-slate-700">Credentials {editing && <span className="font-normal text-slate-500">(leave blank to keep the stored values)</span>}</p>
            <div className="mt-2 grid gap-3 sm:grid-cols-3">
              <Input label="Username" disabled={form.brand === 'anviz-local'} autoComplete="off" value={form.username} onChange={(event) => setForm({ ...form, username: event.target.value })} />
              <Input label="Password" type="password" autoComplete="new-password" value={form.password} onChange={(event) => setForm({ ...form, password: event.target.value })} />
              <Input label="Communication key" type="password" disabled={['anviz-local','suprema-biostar2'].includes(form.brand)} autoComplete="off" value={form.communicationKey} onChange={(event) => setForm({ ...form, communicationKey: event.target.value })} />
            </div>
            <p className="mt-2 text-xs text-slate-500">Stored encrypted with the installation key. Values are write-only and never returned.</p>
          </div>
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.name.trim() || !form.ipAddress.trim()}>{editing ? 'Save changes' : 'Create device'}</Button></div>
        </form>
      </ModalForm>

      <ConfirmDialog open={Boolean(syncing)} title="Synchronize device" busy={false} confirmLabel="Synchronize"
        description={`${syncing?.name ?? 'Device'}: pulls attendance and access events now. Requires a reachable device.`}
        onCancel={() => setSyncing(null)}
        onConfirm={async (reason) => {
          if (!syncing) return;
          try {
            const response = await api.post(`/devices/${syncing.id}/sync`, { confirm: true, reason });
            const result = response.data as { succeeded: boolean; message: string; punchesStored: number; doorEventsStored: number };
            toast(result.succeeded ? `${result.punchesStored} punches, ${result.doorEventsStored} access events stored` : result.message, result.succeeded ? 'success' : 'error');
            void devices.refetch();
          } catch (mutationError) { toast(getErrorMessage(mutationError), 'error'); }
          setSyncing(null);
        }} />

      <ConfirmDialog open={Boolean(deleting)} title="Delete device" requireReason={false} confirmLabel="Delete"
        description={`Delete ${deleting?.name ?? 'this device'}? Devices with attendance or access history cannot be deleted; disable them instead.`}
        busy={remove.isPending} onCancel={() => setDeleting(null)} onConfirm={() => deleting && remove.mutate(deleting.id)} />
    </div>
  );
}

function ModalForm({ open, title, onClose, children }: { open: boolean; title: string; onClose: () => void; children: React.ReactNode }) {
  return <Modal open={open} onClose={onClose} title={title} wide>{children}</Modal>;
}

function DeviceDetail({ device, onChanged, onEdit }: { device: DeviceRow; onChanged: () => void; onEdit: () => void }) {
  const [tab, setTab] = useState<TabId>('configuration');
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canSync = hasPermission('devices.sync');
  const canMap = hasPermission('devices.mapping');
  const canEvents = hasPermission('live.view');
  const tabs: { id: TabId; label: string }[] = [
    { id: 'configuration', label: 'Configuration' },
    ...(admin ? [{ id: 'credentials' as const, label: 'Credentials' }, { id: 'diagnostics' as const, label: 'Diagnostics' }] : []),
    { id: 'capabilities', label: 'Capabilities' },
    ...(canSync ? [{ id: 'sync' as const, label: 'Synchronization' }] : []),
    ...(admin || (canMap && device.brand === 'zkteco') ? [{ id: 'employees' as const, label: 'Employees' }] : []),
    ...(canEvents ? [{ id: 'events' as const, label: 'Event history' }] : [])
  ];
  return (
    <div className="space-y-4">
      <Tabs items={tabs} active={tab} onChange={(id) => setTab(id as TabId)} />
      {tab === 'configuration' && <Configuration device={device} onChanged={onChanged} onEdit={onEdit} />}
      {tab === 'credentials' && <Credentials device={device} onChanged={onChanged} />}
      {tab === 'capabilities' && <Capabilities device={device} />}
      {tab === 'diagnostics' && <Diagnostics device={device} onChanged={onChanged} />}
      {tab === 'sync' && <SyncPanel device={device} onChanged={onChanged} />}
      {tab === 'employees' && <EmployeeSyncPanel device={device} />}
      {tab === 'events' && <EventHistory device={device} />}
    </div>
  );
}

function Configuration({ device, onChanged, onEdit }: { device: DeviceRow; onChanged: () => void; onEdit: () => void }) {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const [enabled, setEnabled] = useState(device.isEnabled);
  const toast = useToast();
  const toggle = useMutation({
    mutationFn: async (value: boolean) => api.post(`/devices/${device.id}/enabled`, { enabled: value }),
    onSuccess: () => { toast('Device state updated'); onChanged(); },
    onError: (error) => { setEnabled(device.isEnabled); toast(getErrorMessage(error), 'error'); }
  });
  return (
    <div className="space-y-4">
      <dl className="divide-y divide-line rounded-xl border border-line text-sm">
        {[['Name', device.name], ['Adapter / protocol', device.brand], ['Model', device.model ?? '—'], [( ['anviz-local','suprema-biostar2'].includes(device.brand) ? 'Middleware terminal ID' : 'Serial'), device.serialNumber ?? '—'],
          ['Address', `${device.ipAddress}:${device.port}`], ['Protocol', device.protocol.toUpperCase()], ['Time zone', device.timeZone ?? 'Server default'],
          ['Timeout', `${device.timeoutSeconds}s`], ['Sync interval', `${device.syncIntervalSeconds}s`], ['Last connected', device.lastConnectedAt ? formatDateTime(device.lastConnectedAt) : 'Never'],
          ['Last seen', device.lastSeenAt ? formatDateTime(device.lastSeenAt) : 'Never'], ['Cursor', device.syncCursor ?? 'not set']].map(([label, value]) => (
          <div key={label} className="flex justify-between gap-3 px-4 py-2.5"><dt className="text-slate-500">{label}</dt><dd className="text-right font-medium text-ink">{value}</dd></div>
        ))}
      </dl>
      <div className="flex flex-wrap items-center gap-3">
          <Checkbox label="Device enabled" checked={enabled} onChange={(value) => { setEnabled(value); toggle.mutate(value); }} disabled={!admin || toggle.isPending} />
        <span className="text-xs text-slate-500">Disabled devices are skipped by the sync worker.</span>
        {admin && <Button variant="secondary" className="ml-auto" onClick={onEdit}>Edit device</Button>}
      </div>
    </div>
  );
}

function Credentials({ device, onChanged }: { device: DeviceRow; onChanged: () => void }) {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const toast = useToast();
  const [username, setUsername] = useState('');
  const [password, setPassword] = useState('');
  const [communicationKey, setCommunicationKey] = useState('');
  const save = useMutation({
    mutationFn: async () => api.put(`/devices/${device.id}/credentials`, { username: username || null, password: password || null, communicationKey: communicationKey || null }),
    onSuccess: () => { toast('Credentials updated'); setUsername(''); setPassword(''); setCommunicationKey(''); onChanged(); },
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  return (
    <div className="space-y-4">
      <div className="rounded-xl border border-line bg-slate-50 p-3 text-xs text-slate-600">
        Credentials are write-only. {device.hasStoredCredentials ? 'Stored credentials are configured.' : 'No credentials are stored yet.'}
        {device.brand === 'zkteco' && ' ZKTeco uses the numeric communication key over TCP; username and password are not sent.'}
      </div>
      <FormGrid>
        <Input label="Username" autoComplete="off" value={username} onChange={(event) => setUsername(event.target.value)} />
        <Input label="Password" type="password" autoComplete="new-password" value={password} onChange={(event) => setPassword(event.target.value)} />
        <Input label="Communication key" autoComplete="off" value={communicationKey} onChange={(event) => setCommunicationKey(event.target.value)} />
      </FormGrid>
      <Button loading={save.isPending} disabled={!admin || (!username && !password && !communicationKey)} onClick={() => save.mutate()}>Save credentials</Button>
      <p className="text-xs text-slate-500">{admin ? 'Sending an empty field keeps the stored value. Clearing all fields would leave the device without credentials; the API only stores provided values.' : 'Only administrators can change device credentials.'}</p>
    </div>
  );
}

function Capabilities({ device }: { device: DeviceRow }) {
  const list = (device.capabilities || '').split(/[,|]/).map((item) => item.trim()).filter(Boolean);
  const known = ['ConnectionTest', 'DeviceInfo', 'AttendanceEvents', 'DoorEvents', 'EmployeeSync', 'CardCredential', 'PinCredential', 'FingerprintEnrollment', 'FaceEnrollment', 'AccessScheduleSync', 'DoorControl', 'Health'];
  return (
    <div className="space-y-3">
      <p className="text-sm text-slate-600">Capabilities are reported by the driver after a successful diagnostics run. An unsupported capability disables the matching control instead of silently failing.</p>
      <div className="grid gap-2 sm:grid-cols-2">
        {known.map((name) => {
          const supported = list.some((item) => item.toLowerCase().includes(name.toLowerCase()));
          return <div key={name} className="flex items-center justify-between rounded-lg border border-line px-3 py-2 text-sm">
            <span className="text-slate-700">{name.replace(/([A-Z])/g, ' $1').trim()}</span>
            <StatusBadge status={supported ? 'active' : 'disabled'} label={supported ? 'Supported' : 'Not supported'} /></div>;
        })}
      </div>
      {device.brand === 'zkteco' && <p className="text-xs text-slate-500">ZKTeco supports read-only attendance pull. Employee/card writes and door control are not implemented; they remain disabled and are reported as unsupported.</p>}
      {list.length === 0 && <p className="text-xs text-slate-500">No capability report stored yet — run Diagnostics.</p>}
    </div>
  );
}

function Diagnostics({ device, onChanged }: { device: DeviceRow; onChanged: () => void }) {
  const toast = useToast();
  const run = useMutation({
    mutationFn: async () => (await api.get(`/devices/${device.id}/diagnostics`)).data as { connected: boolean; code: string | number; message: string; info: { model?: string; serialNumber?: string; firmwareVersion?: string } | null; capabilities: string; checkedAt: string },
    onSuccess: () => onChanged(),
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  return (
    <div className="space-y-4">
      <Button onClick={() => run.mutate()} loading={run.isPending}><Plug size={15} />Run diagnostics</Button>
      {run.data && (
        <div className="space-y-3">
          <div className={`rounded-xl p-3 text-sm ${run.data.connected ? 'bg-emerald-50 text-emerald-800' : 'bg-rose-50 text-rose-800'}`}>
            <p className="font-semibold">{run.data.connected ? 'Connection successful' : 'Connection failed'}</p>
            <p>{run.data.message}</p>
            {run.data.code !== 'None' && run.data.code !== 0 && <p className="mt-1 text-xs">Reason: {errorCodeText(run.data.code)}</p>}
          </div>
          {run.data.info && <dl className="divide-y divide-line rounded-xl border border-line text-sm">
            {[['Model', run.data.info.model], ['Serial', run.data.info.serialNumber], ['Firmware', run.data.info.firmwareVersion], ['Checked', formatDateTime(run.data.checkedAt)]].map(([label, value]) => (
              <div key={label} className="flex justify-between px-4 py-2"><dt className="text-slate-500">{label}</dt><dd className="font-medium text-ink">{value ?? '—'}</dd></div>
            ))}
          </dl>}
        </div>
      )}
      <p className="text-xs text-slate-500">Requests are bounded by the device timeout ({device.timeoutSeconds}s). A failure is reported with a vendor-independent reason code.</p>
    </div>
  );
}

function SyncPanel({ device, onChanged }: { device: DeviceRow; onChanged: () => void }) {
  const toast = useToast();
  const [confirming, setConfirming] = useState(false);
  const status = useQuery({ queryKey: ['device-sync', device.id], queryFn: async () => (await api.get<DeviceSyncStatus>(`/devices/${device.id}/sync-status`)).data, refetchInterval: 15_000 });
  const sync = useMutation({
    mutationFn: async (reason: string) => (await api.post(`/devices/${device.id}/sync`, { confirm: true, reason })).data as { succeeded: boolean; message: string; punchesStored: number; doorEventsStored: number; quarantined: number; attendanceDuplicates?: number; pendingQuarantine?: number; recoveredQuarantine?: number },
    onSuccess: (result) => { toast(result.succeeded ? `${result.punchesStored} punches · ${result.doorEventsStored} access events · ${result.quarantined} newly quarantined · ${result.pendingQuarantine ?? 0} still quarantined · ${result.attendanceDuplicates ?? 0} duplicates` : result.message, result.succeeded ? 'success' : 'error'); setConfirming(false); void status.refetch(); onChanged(); },
    onError: (error) => { toast(getErrorMessage(error), 'error'); setConfirming(false); }
  });
  return (
    <div className="space-y-4">
      <div className="grid gap-3 sm:grid-cols-3">
        <Card className="p-3"><p className="text-xs text-slate-500">State</p><div className="mt-1"><StatusBadge status={status.data?.status ?? device.status} /></div></Card>
        <Card className="p-3"><p className="text-xs text-slate-500">Last success</p><p className="mt-1 text-sm font-semibold text-ink">{status.data?.lastSyncAt ? formatDateTime(status.data.lastSyncAt) : 'Never'}</p></Card>
        <Card className="p-3"><p className="text-xs text-slate-500">Consecutive failures</p><p className="mt-1 text-sm font-semibold text-ink">{status.data?.consecutiveFailures ?? 0}</p></Card>
      </div>
      {status.data?.lastError && <div className="rounded-xl bg-rose-50 p-3 text-sm text-rose-800"><b>Last error:</b> {status.data.lastError}{status.data.lastErrorCode ? ` (${errorCodeText(status.data.lastErrorCode)})` : ''}</div>}
      <p className="text-xs text-slate-500">Next attempt: {status.data?.nextAttemptAt ? formatDateTime(status.data.nextAttemptAt) : 'as scheduled'} · cursor {status.data?.cursor ?? 'not set'}</p>
      <Button variant="secondary" onClick={() => setConfirming(true)} disabled={!device.isEnabled}><RefreshCw size={15} />Synchronize now</Button>
      <ConfirmDialog open={confirming} title="Synchronize device" confirmLabel="Synchronize" busy={sync.isPending}
        description="Pulls attendance and access events from the device now. Requires a reachable device; failures are recorded on the device."
        onCancel={() => setConfirming(false)} onConfirm={(reason) => sync.mutate(reason)} />
    </div>
  );
}

function EmployeeSyncPanel({ device }: { device: DeviceRow }) {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const canEmployees = useAuthStore((state) => state.hasPermission('employees.view'));
  const toast = useToast();
  const [employeeId, setEmployeeId] = useState('');
  const [machineUserId, setMachineUserId] = useState('');
  const [employeeCode, setEmployeeCode] = useState('');
  const [previousMachineUserId, setPreviousMachineUserId] = useState('');
  const mapping = useMutation({
    mutationFn: async () => api.put(`/devices/${device.id}/employees/attendance-mapping`, { machineUserId, employeeCode, expectedPreviousMachineUserId: previousMachineUserId || null }),
    onSuccess: () => { toast('Local attendance mapping saved. Reprocess quarantine or synchronize to import matched punches.'); void statuses.refetch(); },
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  const [confirming, setConfirming] = useState(false);
  const employees = useQuery({ queryKey: ['device-employees'], enabled: canEmployees, queryFn: async () => (await api.get<Page<{ id: string; empCode: string; fullName: string }>>('/employees', { params: { page: 1, pageSize: 100, status: 'active' } })).data });
  const statuses = useQuery({ queryKey: ['device-employee-sync', device.id], queryFn: async () => (await api.get<EmployeeSyncStatus[]>(`/devices/${device.id}/employees/sync-status`)).data });
  const sync = useMutation({
    mutationFn: async (reason: string) => (await api.post(`/devices/${device.id}/employees/sync`, { employeeIds: employeeId ? [employeeId] : null, confirm: true, reason })).data as { succeeded: number; failed: number; items: { empCode: string; succeeded: boolean; message: string }[] },
    onSuccess: (result) => { toast(`${result.succeeded} synchronized, ${result.failed} failed`); setConfirming(false); void statuses.refetch(); },
    onError: (error) => { toast(getErrorMessage(error), 'error'); setConfirming(false); }
  });
  return (
    <div className="space-y-4">
      <div className="rounded-xl border border-line bg-slate-50 p-3 text-xs text-slate-600">
        Employee records (and card references) are pushed to the device. Biometric templates are never stored here; enrol on the device itself.
        {device.brand === 'zkteco' && ' ZKTeco employee synchronization is not implemented; attendance is mapped from device user IDs.'}
      </div>
      {device.brand === 'zkteco' ? <div className="space-y-3">
        <p className="text-sm font-medium">Local attendance identity mapping</p>
        <p className="text-xs text-slate-500">Enter exact IDs, including leading zeros. This maps existing punches locally without modifying the device.</p>
        <FormGrid>
          <Input label="Machine user ID" value={machineUserId} onChange={(event) => setMachineUserId(event.target.value)} maxLength={24} />
          <Input label="Employee code" value={employeeCode} onChange={(event) => setEmployeeCode(event.target.value)} maxLength={100} />
          <Input label="Previous machine user ID (correction only)" value={previousMachineUserId} onChange={(event) => setPreviousMachineUserId(event.target.value)} maxLength={24} />
        </FormGrid>
        <p className="text-xs text-slate-500">Correct an unused mapping only after confirming the new ID in quarantine. Existing imported attendance is never reassigned.</p>
        <Button variant="secondary" disabled={!machineUserId.trim() || !employeeCode.trim() || mapping.isPending} onClick={() => mapping.mutate()}>Save local mapping</Button>
      </div> : admin ? <FormGrid>
        <Select label="Employee (optional)" value={employeeId} onChange={(event) => setEmployeeId(event.target.value)}>
          <option value="">All active employees</option>{(employees.data?.items ?? []).map((employee) => <option key={employee.id} value={employee.id}>{employee.fullName} · {employee.empCode}</option>)}
        </Select>
        <div className="flex items-end"><Button variant="secondary" onClick={() => setConfirming(true)} disabled={['zkteco','dahua','anviz-local','suprema-biostar2'].includes(device.brand)}><Users size={15} />Synchronize employees</Button></div>
      </FormGrid> : null}
      {(statuses.data ?? []).length === 0 ? <EmptyState title="No employee sync history" description="Run a synchronization to create per-employee status." />
        : <ul className="divide-y divide-line rounded-xl border border-line">
          {statuses.data!.map((status) => <li key={status.id} className="flex items-center justify-between gap-3 px-4 py-2.5">
            <div><p className="text-sm text-ink">{employees.data?.items.find((employee) => employee.id === status.employeeId)?.fullName ?? status.employeeId}</p>
              <p className="text-xs text-slate-500">{status.lastError ?? `device user ${status.deviceUserId ?? '—'}`}</p></div>
            <StatusBadge status={status.status} />
          </li>)}
        </ul>}
      <ConfirmDialog open={confirming} title="Synchronize employees" confirmLabel="Synchronize" busy={sync.isPending}
        description="Pushes employee records to this device. Existing device users are never deleted."
        onCancel={() => setConfirming(false)} onConfirm={(reason) => sync.mutate(reason)} />
    </div>
  );
}

function EventHistory({ device }: { device: DeviceRow }) {
  const events = useQuery({
    queryKey: ['device-events', device.id],
    queryFn: async () => (await api.get<Page<DoorEvent>>('/door-events', { params: { page: 1, pageSize: 20 } })).data
  });
  const rows = (events.data?.items ?? []).filter((event) => event.deviceId === device.id);
  return (
    <div className="space-y-3">
      {events.isLoading ? <p className="text-sm text-slate-500">Loading event history…</p>
        : events.isError ? <ErrorState message={getErrorMessage(events.error)} />
        : rows.length === 0 ? <EmptyState title="No access events stored for this device" description="Events appear after the worker ingests device access events." />
        : <DataTable minWidth={560} rows={rows} rowKey={(row) => row.id} columns={[
            { key: 'time', header: 'Time', render: (row) => formatDateTime(row.eventTime) },
            { key: 'result', header: 'Result', render: (row) => <StatusBadge status={row.result} /> },
            { key: 'employee', header: 'Employee', render: (row) => row.employeeName ?? 'Unknown badge' },
            { key: 'door', header: 'Door', render: (row) => row.doorName ?? '—' },
            { key: 'reason', header: 'Reason', render: (row) => row.reason ?? '—' }
          ]} />}
      <p className="text-xs text-slate-500">Door event history is read-only and capped to the latest 20 events for this device.</p>
    </div>
  );
}

