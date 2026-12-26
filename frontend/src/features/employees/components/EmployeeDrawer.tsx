import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { api, getErrorMessage } from '../../../lib/api';
import { formatDate, formatDateTime, localDate, statusLabel } from '../../../lib/format';
import { useToast } from '../../../components/ui/Toast';
import { Button } from '../../../components/ui/Button';
import { Drawer } from '../../../components/ui/Drawer';
import { Input } from '../../../components/ui/Input';
import { Tabs } from '../../../components/ui/Tabs';
import { Select, Checkbox } from '../../../components/ui/forms';
import { StatusBadge } from '../../../components/ui/StatusBadge';
import { EmptyState, ErrorState, SectionTitle } from '../../../components/ui/primitives';
import { useEmployeeCredentials, useEmployeeOverrides, useEmployeePunches } from '../hooks/useEmployees';
import { useAuthStore } from '../../../lib/auth';
import { userHasPermission } from '../../../lib/permissions';
import type { DeviceRow, Door, EmployeeSyncStatus, Page } from '../../../lib/types';
import type { EmployeeDto } from '../types';

type TabId = 'profile' | 'credentials' | 'overrides' | 'attendance' | 'devices';

export function EmployeeDrawer({ employee, onClose }: { employee: EmployeeDto | null; onClose: () => void }) {
  const [tab, setTab] = useState<TabId>('profile');
  const user = useAuthStore((state) => state.user);
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const canCredentials = userHasPermission(user, 'employees.credentials');
  const canAttendanceEvidence = userHasPermission(user, 'attendance.raw.view') || userHasPermission(user, 'live.view');
  const tabs: { id: TabId; label: string }[] = [
    { id: 'profile', label: 'Profile' },
    ...(canCredentials ? [{ id: 'credentials' as const, label: 'Credentials' }] : []),
    ...(admin ? [{ id: 'overrides' as const, label: 'Access overrides' }, { id: 'devices' as const, label: 'Device sync' }] : []),
    ...(canAttendanceEvidence ? [{ id: 'attendance' as const, label: 'Attendance' }] : [])
  ];
  const activeTab = tabs.some((item) => item.id === tab) ? tab : tabs[0]?.id ?? 'profile';
  if (!employee) return null;
  return (
    <Drawer open title={employee.fullName} subtitle={`${employee.empCode} · ${statusLabel(employee.status)}`} onClose={onClose} width="max-w-3xl">
      <Tabs items={tabs} active={activeTab} onChange={(id) => setTab(id as TabId)} />
      <div className="mt-4">
        {activeTab === 'profile' && <Profile employee={employee} />}
        {activeTab === 'credentials' && <Credentials employeeId={employee.id} canManage={canCredentials} />}
        {activeTab === 'overrides' && <Overrides employeeId={employee.id} canManage={admin} />}
        {activeTab === 'attendance' && <Attendance employeeId={employee.id} />}
        {activeTab === 'devices' && <DeviceSync employeeId={employee.id} canManage={admin} />}
      </div>
    </Drawer>
  );
}

function Profile({ employee }: { employee: EmployeeDto }) {
  return (
    <dl className="divide-y divide-line rounded-xl border border-line text-sm">
      {[['Employee code', employee.empCode], ['Department', employee.departmentName ?? 'Unassigned'], ['Shift', employee.shiftName ?? 'No shift'],
        ['Access level', employee.accessLevelName ?? 'None'], ['Punch policy', employee.punchPolicyName ?? 'Inherited'], ['Status', statusLabel(employee.status)],
        ['Joined', employee.joinedAt ? formatDate(employee.joinedAt) : 'Not recorded']].map(([label, value]) => (
        <div key={label} className="flex justify-between gap-3 px-4 py-2.5"><dt className="text-slate-500">{label}</dt><dd className="text-right font-medium text-ink">{value}</dd></div>
      ))}
    </dl>
  );
}

function Credentials({ employeeId, canManage }: { employeeId: string; canManage: boolean }) {
  const toast = useToast();
  const credentials = useEmployeeCredentials(employeeId);
  const devices = useQuery({ queryKey: ['employee', 'devices'], queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const [deviceId, setDeviceId] = useState('');
  const [type, setType] = useState('card');
  const [cardNumber, setCardNumber] = useState('');

  return (
    <div className="space-y-4">
      <div className="rounded-xl border border-amber-200 bg-amber-50 p-3 text-xs text-amber-900">
        Biometric templates are never stored by this application. Card numbers are stored as a reference and pushed to the device. Fingerprint and face enrolment must be performed on the device itself.
      </div>
      {canManage && (
        <form className="grid gap-3 rounded-xl border border-line p-3 sm:grid-cols-[1fr_1fr_1fr_auto] sm:items-end"
          onSubmit={(event) => { event.preventDefault(); credentials.add.mutate({ deviceId, credentialType: type }, { onSuccess: () => { toast('Credential record added'); setCardNumber(''); }, onError: (error) => toast(getErrorMessage(error), 'error') }); }}>
          <Select label="Device" value={deviceId} onChange={(event) => setDeviceId(event.target.value)}>
            <option value="">Select device</option>{(devices.data?.items ?? []).map((device) => <option key={device.id} value={device.id}>{device.name}</option>)}
          </Select>
          <Select label="Type" value={type} onChange={(event) => setType(event.target.value)}>
            <option value="card">Card</option><option value="pin">PIN</option><option value="fingerprint">Fingerprint (device-side)</option><option value="face">Face (device-side)</option>
          </Select>
          <Input label="Card number / reference" value={cardNumber} onChange={(event) => setCardNumber(event.target.value)} hint="Optional reference only" />
          <Button type="submit" disabled={!deviceId}>Add record</Button>
        </form>
      )}
      {credentials.isLoading ? <p className="text-sm text-slate-500">Loading credentials…</p>
        : credentials.isError ? <ErrorState message={getErrorMessage(credentials.error)} />
        : (credentials.data ?? []).length === 0 ? <EmptyState title="No credentials recorded" description="Add a card reference or enrol on the device." />
        : <ul className="divide-y divide-line rounded-xl border border-line">
          {(credentials.data ?? []).map((credential) => (
            <li key={credential.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
              <div><p className="text-sm font-medium text-ink">{statusLabel(credential.credentialType)} · {credential.templateRef ?? 'no reference'}</p>
                <p className="text-xs text-slate-500">Added {formatDateTime(credential.enrolledAt)}</p></div>
              <div className="flex items-center gap-2"><StatusBadge status={credential.status} />
                {canManage && credential.credentialType !== 'card' && credential.credentialType !== 'pin' && (
                  <Button variant="secondary" className="px-2 py-1 text-xs" onClick={() => credentials.enroll.mutate(credential.id, {
                    onSuccess: (result) => toast(getErrorMessage(result) || 'Enrolment request sent'),
                    onError: (error) => toast(getErrorMessage(error), 'error')
                  })}>Enrol</Button>)}
                {canManage && <Button variant="ghost" className="px-2 py-1 text-xs text-rose-700" onClick={() => credentials.remove.mutate(credential.id)}>Remove</Button>}
              </div>
            </li>
          ))}
        </ul>}
      <p className="text-xs text-slate-500">Fingerprint/face enrolment is not implemented for either driver; enroll on the reader. ZKTeco supports read-only attendance pull only.</p>
    </div>
  );
}

function Overrides({ employeeId, canManage }: { employeeId: string; canManage: boolean }) {
  const toast = useToast();
  const overrides = useEmployeeOverrides(employeeId);
  const doors = useQuery({ queryKey: ['doors', 'options'], queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const [doorId, setDoorId] = useState('');
  const [allowed, setAllowed] = useState(true);
  const [validTo, setValidTo] = useState('');
  const [reason, setReason] = useState('');

  return (
    <div className="space-y-4">
      {canManage && (
        <form className="grid gap-3 rounded-xl border border-line p-3 sm:grid-cols-2"
          onSubmit={(event) => {
            event.preventDefault();
            overrides.create.mutate({
              doorId, allowed, validFrom: null, validTo: validTo ? new Date(`${validTo}T23:59:59`).toISOString() : null, reason: reason.trim() || null
            }, { onSuccess: () => { toast('Override saved'); setReason(''); setValidTo(''); }, onError: (error) => toast(getErrorMessage(error), 'error') });
          }}>
          <Select label="Door" value={doorId} onChange={(event) => setDoorId(event.target.value)}>
            <option value="">Select door</option>{(doors.data ?? []).map((door) => <option key={door.id} value={door.id}>{door.name}</option>)}
          </Select>
          <Input label="Expires" type="date" value={validTo} onChange={(event) => setValidTo(event.target.value)} hint="Leave blank for no expiry" />
          <Input label="Reason" value={reason} onChange={(event) => setReason(event.target.value)} maxLength={500} />
          <div className="flex items-end gap-3"><Checkbox label="Allow access" checked={allowed} onChange={setAllowed} /><Button type="submit" disabled={!doorId}>Save override</Button></div>
        </form>
      )}
      {overrides.isLoading ? <p className="text-sm text-slate-500">Loading overrides…</p>
        : overrides.isError ? <ErrorState message={getErrorMessage(overrides.error)} />
        : (overrides.data ?? []).length === 0 ? <EmptyState title="No overrides" description="Overrides temporarily allow or deny a specific door outside the access level." />
        : <ul className="divide-y divide-line rounded-xl border border-line">
          {(overrides.data ?? []).map((override) => (
            <li key={override.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
              <div><p className="text-sm font-medium text-ink">{override.doorName ?? 'Door'} · {override.allowed ? 'Allow' : 'Deny'}</p>
                <p className="text-xs text-slate-500">{override.reason ?? 'No reason'} · {override.validTo ? `expires ${formatDate(override.validTo)}` : 'no expiry'}</p></div>
              <div className="flex items-center gap-2"><StatusBadge status={override.isActive ? 'active' : 'disabled'} label={override.isActive ? 'Active' : 'Expired'} />
                {canManage && <Button variant="ghost" className="px-2 py-1 text-xs text-rose-700" onClick={() => overrides.remove.mutate(override.id)}>Remove</Button>}</div>
            </li>
          ))}
        </ul>}
    </div>
  );
}

function Attendance({ employeeId }: { employeeId: string }) {
  const [date, setDate] = useState(localDate());
  const punches = useEmployeePunches(employeeId, date);
  return (
    <div className="space-y-3">
      <Input label="Date" type="date" value={date} onChange={(event) => setDate(event.target.value)} className="max-w-48" />
      {punches.isLoading ? <p className="text-sm text-slate-500">Loading punches…</p>
        : punches.isError ? <ErrorState message={getErrorMessage(punches.error)} />
        : (punches.data?.items.length ?? 0) === 0 ? <EmptyState title="No punches for this date" />
        : <div className="overflow-x-auto rounded-xl border border-line"><table className="w-full min-w-[420px] text-left text-sm">
          <thead><tr className="border-b border-line bg-slate-50 text-[11px] uppercase text-slate-500"><th className="px-3 py-2">Time</th><th className="px-3 py-2">Direction</th><th className="px-3 py-2">Verification</th><th className="px-3 py-2">Processed</th></tr></thead>
          <tbody className="divide-y divide-line">{punches.data!.items.map((punch) => (
            <tr key={punch.id}><td className="px-3 py-2">{formatDateTime(punch.punchTime)}</td><td className="px-3 py-2">{punch.direction}</td>
              <td className="px-3 py-2">{punch.verificationType}</td><td className="px-3 py-2"><StatusBadge status={punch.isProcessed ? 'processed' : 'pending'} /></td></tr>
          ))}</tbody></table></div>}
      <p className="text-xs text-slate-500">Calculated attendance (pairs, late/early/overtime) is on the Attendance page; this list is the raw punch evidence.</p>
    </div>
  );
}

function DeviceSync({ employeeId, canManage }: { employeeId: string; canManage: boolean }) {
  const toast = useToast();
  const devices = useQuery({ queryKey: ['employee', 'sync-devices'], queryFn: async () => (await api.get<Page<DeviceRow>>('/devices', { params: { page: 1, pageSize: 100 } })).data });
  const statuses = useQuery({ queryKey: ['employee', 'sync-status', employeeId], queryFn: async () => (await api.get<EmployeeSyncStatus[]>('/devices/' + (devices.data?.items[0]?.id ?? '00000000-0000-0000-0000-000000000000') + '/employees/sync-status', { params: { employeeId } })).data, enabled: Boolean(devices.data?.items[0]) });
  const [deviceId, setDeviceId] = useState('');

  async function sync() {
    if (!deviceId) return;
    try {
      const response = await api.post(`/devices/${deviceId}/employees/sync`, { employeeIds: [employeeId], confirm: true, reason: 'Selected employee synchronization from employee profile' });
      const result = response.data as { succeeded: number; failed: number };
      toast(`${result.succeeded} synchronized, ${result.failed} failed`);
      void statuses.refetch();
    } catch (error) {
      toast(getErrorMessage(error), 'error');
    }
  }

  return (
    <div className="space-y-4">
      {canManage && (
        <form className="flex flex-wrap items-end gap-3 rounded-xl border border-line p-3" onSubmit={(event) => { event.preventDefault(); void sync(); }}>
          <div className="min-w-52 flex-1"><Select label="Target device" value={deviceId} onChange={(event) => setDeviceId(event.target.value)}>
            <option value="">Select device</option>{(devices.data?.items ?? []).map((device) => <option key={device.id} value={device.id}>{device.name} ({device.brand})</option>)}
          </Select></div>
          <Button type="submit" disabled={!deviceId}>Synchronize employee</Button>
        </form>
      )}
      <SectionTitle title="Per-device status" />
      {(statuses.data ?? []).length === 0 ? <EmptyState title="No synchronization history" description="Run a synchronization to create per-device status." />
        : <ul className="divide-y divide-line rounded-xl border border-line">
          {(statuses.data ?? []).map((status) => (
            <li key={status.id} className="flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
              <div><p className="text-sm font-medium text-ink">{devices.data?.items.find((device) => device.id === status.deviceId)?.name ?? status.deviceId}</p>
                <p className="text-xs text-slate-500">{status.lastError ?? `device user ${status.deviceUserId ?? '—'}`}</p></div>
              <StatusBadge status={status.status} />
            </li>
          ))}
        </ul>}
    </div>
  );
}
