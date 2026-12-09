import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { DoorOpen, Plus, Trash2, Users } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { PageHeader } from '../../components/ui/PageHeader';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { Modal } from '../../components/ui/Modal';
import { EmployeePicker } from '../../components/ui/EmployeePicker';
import { EmptyState, ErrorState } from '../../components/ui/primitives';
import { AccessLevelEditorModal } from './components/AccessLevelEditorModal';
import type { AccessZone, Door } from '../../lib/types';
import type { AccessLevel } from './hooks/useAccessLevels';
import type { Page } from '../../lib/types';
import type { EmployeeDto } from '../employees/types';

export function AccessLevelsPage() {
  const admin = useAuthStore((state) => state.hasRole('admin', 'hr'));
  const toast = useToast();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState<AccessLevel | null>(null);
  const [editorOpen, setEditorOpen] = useState(false);
  const [applyLevel, setApplyLevel] = useState<string | null>(null);
  const [applySelected, setApplySelected] = useState<string[]>([]);
  const [deleting, setDeleting] = useState<AccessLevel | null>(null);

  const levels = useQuery({ queryKey: ['access-levels'], queryFn: async () => (await api.get<AccessLevel[]>('/access-levels')).data });
  const doors = useQuery({ queryKey: ['doors', 'options'], queryFn: async () => (await api.get<Door[]>('/doors')).data });
  const zones = useQuery({ queryKey: ['access-zones', 'options'], queryFn: async () => (await api.get<AccessZone[]>('/time-zones')).data });
  const employees = useQuery({ queryKey: ['employees', 'access-count'], queryFn: async () => (await api.get<Page<EmployeeDto>>('/employees', { params: { page: 1, pageSize: 100 } })).data });

  const save = useMutation({
    mutationFn: async (input: { id?: string; name: string; timeZoneId: string | null }) => input.id
      ? api.put(`/access-levels/${input.id}`, { name: input.name, timeZoneId: input.timeZoneId })
      : api.post('/access-levels', { name: input.name, timeZoneId: input.timeZoneId }),
    onSuccess: () => { toast(editing ? 'Access level updated' : 'Access level created'); setEditorOpen(false); void queryClient.invalidateQueries({ queryKey: ['access-levels'] }); },
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  const action = useMutation({
    mutationFn: async (input: { path: string; method: 'post' | 'delete'; body?: unknown }) =>
      input.method === 'post' ? (await api.post(input.path, input.body ?? {})).data : api.delete(input.path),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: ['access-levels'] }),
    onError: (error) => toast(getErrorMessage(error), 'error')
  });
  const [doorPick, setDoorPick] = useState<Record<string, string>>({});

  const countFor = (level: AccessLevel) => (employees.data?.items ?? []).filter((employee) => employee.accessLevelId === level.id).length;

  return (
    <div className="space-y-5">
      <PageHeader title="Access levels" description="Door permissions assigned to employees. Access is evaluated by the application; hardware enforcement must be synchronized separately."
        actions={admin ? <Button onClick={() => { setEditing(null); setEditorOpen(true); }}><Plus size={16} />New access level</Button> : undefined} />

      {levels.isLoading ? <Card className="p-6 text-sm text-slate-500">Loading access levels…</Card>
        : levels.isError ? <ErrorState message={getErrorMessage(levels.error)} onRetry={() => void levels.refetch()} />
        : (levels.data ?? []).length === 0 ? <Card><EmptyState title="No access levels" description="Create an access level, assign doors, then assign employees." /></Card>
        : <div className="grid gap-4 lg:grid-cols-2">
          {levels.data!.map((level) => (
            <Card key={level.id} className="space-y-4 p-5">
              <div className="flex flex-wrap items-start justify-between gap-2">
                <div>
                  <h2 className="font-semibold text-ink">{level.name}</h2>
                  <p className="mt-1 text-xs text-slate-500">{level.doorIds.length} doors · {countFor(level)} employees · {level.timeZoneId ? `time zone ${zones.data?.find((zone) => zone.id === level.timeZoneId)?.name ?? ''}` : 'no schedule restriction'}</p>
                </div>
                <div className="flex items-center gap-2"><StatusBadge status="active" label="Configured" />
                  {admin && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => { setEditing(level); setEditorOpen(true); }}>Edit</Button>}
                  {admin && <Button variant="ghost" className="p-2 text-rose-700" aria-label={`Delete ${level.name}`} onClick={() => setDeleting(level)}><Trash2 size={15} /></Button>}
                </div>
              </div>
              <div className="flex flex-wrap gap-1.5">
                {level.doorIds.length === 0 ? <span className="text-xs text-slate-400">No doors assigned yet.</span>
                  : level.doorIds.map((doorId) => (
                    <span key={doorId} className="inline-flex items-center gap-1 rounded-full bg-mist px-2.5 py-1 text-xs text-slate-600">
                      <DoorOpen size={12} />{doors.data?.find((door) => door.id === doorId)?.name ?? doorId.slice(0, 8)}
                      {admin && <button aria-label="Remove door" className="text-rose-700" onClick={() => action.mutate({ path: `/access-levels/${level.id}/doors/${doorId}`, method: 'delete' })}>✕</button>}
                    </span>
                  ))}
              </div>
              {admin && (
                <div className="grid gap-3 border-t border-line pt-4 sm:grid-cols-2">
                  <div className="flex gap-2">
                    <select aria-label="Door to assign" value={doorPick[level.id] ?? ''} onChange={(event) => setDoorPick({ ...doorPick, [level.id]: event.target.value })}
                      className="min-w-0 flex-1 rounded-xl border border-line px-3 py-2 text-sm">
                      <option value="">Select door</option>
                      {(doors.data ?? []).filter((door) => !level.doorIds.includes(door.id)).map((door) => <option key={door.id} value={door.id}>{door.name}</option>)}
                    </select>
                    <Button variant="secondary" disabled={!doorPick[level.id]} onClick={() => action.mutate({ path: `/access-levels/${level.id}/doors`, method: 'post', body: { doorId: doorPick[level.id] } }, { onSuccess: () => setDoorPick({ ...doorPick, [level.id]: '' }) })}>Assign</Button>
                  </div>
                  <Button variant="secondary" onClick={() => { setApplyLevel(level.id); setApplySelected([]); }}><Users size={15} />Assign employees</Button>
                </div>
              )}
            </Card>
          ))}
        </div>}

      <AccessLevelEditorModal open={editorOpen} onClose={() => setEditorOpen(false)} item={editing}
        onSave={(data) => save.mutate({ id: editing?.id, ...data })} />

      <Modal open={Boolean(applyLevel)} onClose={() => setApplyLevel(null)} title="Assign employees to access level" wide>
        <div className="space-y-4">
          <EmployeePicker selected={applySelected} onSelect={setApplySelected} label="employees" />
          <p className="text-xs text-slate-500">Only active employees are listed. Assignment replaces the employee's current access level.</p>
          <div className="flex justify-end gap-2">
            <Button variant="secondary" onClick={() => setApplyLevel(null)}>Cancel</Button>
            <Button disabled={applySelected.length === 0} loading={action.isPending}
              onClick={() => applyLevel && action.mutate({ path: `/access-levels/${applyLevel}/apply`, method: 'post', body: { employeeIds: applySelected } }, {
                onSuccess: () => { toast(`${applySelected.length} employee(s) assigned`); setApplyLevel(null); void employees.refetch(); },
                onError: (error) => toast(getErrorMessage(error), 'error')
              })}>Assign {applySelected.length || ''}</Button>
          </div>
        </div>
      </Modal>

      <Modal open={Boolean(deleting)} onClose={() => setDeleting(null)} title="Delete access level">
        <p className="text-sm text-slate-600">Delete {deleting?.name}? Refused while employees are assigned.</p>
        <div className="mt-4 flex justify-end gap-2">
          <Button variant="secondary" onClick={() => setDeleting(null)}>Cancel</Button>
          <Button variant="danger" loading={action.isPending} onClick={() => deleting && action.mutate({ path: `/access-levels/${deleting.id}`, method: 'delete' }, { onSuccess: () => { toast('Access level deleted'); setDeleting(null); } })}>Delete</Button>
        </div>
      </Modal>
    </div>
  );
}
