import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DoorOpen, LockKeyhole, Plus } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { PageHeader } from '../../components/ui/PageHeader';
import { Select } from '../../components/ui/forms';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { EmptyState, ErrorState } from '../../components/ui/primitives';
import type { Door } from '../../lib/types';

export function DoorsPage() {
  const admin = useAuthStore((state) => state.hasRole('admin'));
  const canOperate = useAuthStore((state) => state.hasRole('admin', 'guard'));
  const toast = useToast();
  const queryClient = useQueryClient();
  const [name, setName] = useState('');
  const [lockType, setLockType] = useState('fail_secure');
  const [pending, setPending] = useState<{ door: Door; action: 'unlock' | 'lock' } | null>(null);
  const [deleting, setDeleting] = useState<Door | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');

  const doors = useQuery({ queryKey: ['doors'], queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const create = useMutation({
    mutationFn: async () => (await api.post<Door>('/doors', { name: name.trim(), lockType })).data,
    onSuccess: () => { toast('Door created'); setName(''); void queryClient.invalidateQueries({ queryKey: ['doors'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const remove = useMutation({
    mutationFn: async (id: string) => api.delete(`/doors/${id}`),
    onSuccess: () => { toast('Door deleted'); setDeleting(null); void queryClient.invalidateQueries({ queryKey: ['doors'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  async function operate(door: Door, action: 'unlock' | 'lock', reason: string) {
    setBusy(true);
    try {
      const response = await api.post<{ succeeded: boolean; message: string }>(`/doors/${door.id}/${action}`, { reason, confirm: true });
      toast(response.data.succeeded ? `Door ${action} completed` : response.data.message, response.data.succeeded ? 'success' : 'error');
      void queryClient.invalidateQueries({ queryKey: ['doors'] });
    } catch (operationError) {
      toast(getErrorMessage(operationError), 'error');
    } finally {
      setBusy(false);
      setPending(null);
    }
  }

  return (
    <div className="space-y-5">
      <PageHeader title="Doors" description="A door maps one or more devices. It carries no access rule of its own: access is through levels and time zones." />
      {admin && (
        <Card className="flex flex-wrap items-end gap-3 p-4">
          <div className="min-w-52 flex-1"><Input label="Door name" value={name} maxLength={100} onChange={(event) => setName(event.target.value)} /></div>
          <div className="min-w-40"><Select label="Lock type" value={lockType} onChange={(event) => setLockType(event.target.value)}>
            <option value="fail_secure">Fail secure</option><option value="fail_safe">Fail safe</option>
          </Select></div>
          <Button onClick={() => create.mutate()} loading={create.isPending} disabled={!name.trim()}><Plus size={15} />Add door</Button>
          {error && <p role="alert" className="w-full text-sm text-rose-700">{error}</p>}
        </Card>
      )}
      {doors.isLoading ? <Card className="p-6 text-sm text-slate-500">Loading doors…</Card>
        : doors.isError ? <ErrorState message={getErrorMessage(doors.error)} onRetry={() => void doors.refetch()} />
        : (doors.data ?? []).length === 0 ? <Card><EmptyState title="No doors registered" description="Create a door, then link devices from the device page." /></Card>
        : <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
          {(doors.data ?? []).map((door) => (
            <Card key={door.id} className="flex flex-col gap-3 p-5">
              <div className="flex items-start justify-between gap-2">
                <div className="flex items-center gap-2"><span className="grid h-9 w-9 place-items-center rounded-xl bg-blue-50 text-accent"><DoorOpen size={17} /></span>
                  <div><h2 className="font-semibold text-ink">{door.name}</h2><p className="text-xs capitalize text-slate-500">{door.lockType.replace('_', ' ')} · {door.deviceIds.length} devices</p></div></div>
                <StatusBadge status={door.status} />
              </div>
              <p className="text-xs text-slate-500">{door.deviceIds.length === 0 ? 'No device linked, so remote control cannot work.' : 'Remote control requires a device that reports door-control capability.'}</p>
              <div className="mt-auto flex flex-wrap gap-2">
                {canOperate && <>
                  <Button variant="secondary" className="px-3 py-1.5 text-xs" disabled={door.deviceIds.length === 0} onClick={() => setPending({ door, action: 'unlock' })}><LockKeyhole size={14} />Unlock</Button>
                  <Button variant="secondary" className="px-3 py-1.5 text-xs" disabled={door.deviceIds.length === 0} onClick={() => setPending({ door, action: 'lock' })}>Lock</Button>
                </>}
                {admin && <Button variant="ghost" className="px-3 py-1.5 text-xs text-rose-700" onClick={() => setDeleting(door)}>Delete</Button>}
              </div>
            </Card>
          ))}
        </div>}
      <Card className="p-4 text-xs text-slate-600">
        <p className="font-semibold text-slate-700">Configured access vs hardware enforcement</p>
        <p className="mt-1">Access levels, time zones and overrides are evaluated by the application and are the source of truth for reports. Whether a device physically enforces the same rule depends on device-side synchronization, which is reported per device and is not claimed when unverified.</p>
      </Card>

      <ConfirmDialog open={Boolean(pending)} busy={busy} confirmLabel={pending?.action === 'unlock' ? 'Unlock door' : 'Lock door'}
        title={pending?.action === 'unlock' ? 'Unlock door' : 'Lock door'}
        description={`${pending?.door.name ?? 'This door'}: the command is sent to every linked device and audited with your reason. Use only with a proper operational reason.`}
        onCancel={() => setPending(null)}
        onConfirm={(reason) => { if (pending) void operate(pending.door, pending.action, reason); }} />
      <ConfirmDialog open={Boolean(deleting)} title="Delete door" confirmLabel="Delete" requireReason={false}
        description={`Delete ${deleting?.name ?? 'this door'}? Access-level links are removed; doors with active alarms or access history may remain referenced in reports.`}
        busy={remove.isPending} onCancel={() => setDeleting(null)} onConfirm={() => deleting && remove.mutate(deleting.id)} />
    </div>
  );
}
