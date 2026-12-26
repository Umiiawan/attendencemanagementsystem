import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Plus } from 'lucide-react';
import { api, getErrorMessage } from '../../lib/api';
import { useAuthStore } from '../../lib/auth';
import { useToast } from '../../components/ui/Toast';
import { Button } from '../../components/ui/Button';
import { Card } from '../../components/ui/Card';
import { Input } from '../../components/ui/Input';
import { Modal } from '../../components/ui/Modal';
import { PageHeader } from '../../components/ui/PageHeader';
import { StatusBadge } from '../../components/ui/StatusBadge';
import { Checkbox, FormGrid, Select } from '../../components/ui/forms';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { DataTable, type Column } from '../../components/ui/DataTable';
import type { PunchPolicy } from '../../lib/types';

const TYPES = [
  { value: 'two_punch', label: 'Two punch', hint: 'First punch is IN, last punch is OUT. Intermediate punches are ignored.' },
  { value: 'four_punch', label: 'Four punch', hint: 'IN, break-out, break-in, OUT. A fourth punch is required for breaks; fewer falls back to two-punch.' },
  { value: 'infinite', label: 'Infinite punch', hint: 'Punches are paired sequentially as alternating IN/OUT segments.' }
];
const empty = { name: '', type: 'two_punch', duplicateWindowSec: 60, maxPunchesPerDay: '', incompleteHandling: 'mark_incomplete', breakDeductionMin: 0, isDefault: false };

export function PunchPoliciesPage() {
  const canManage = useAuthStore((state) => state.hasPermission('punch-policies.manage'));
  const toast = useToast();
  const queryClient = useQueryClient();
  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState<PunchPolicy | null>(null);
  const [form, setForm] = useState(empty);
  const [error, setError] = useState('');
  const [deleting, setDeleting] = useState<PunchPolicy | null>(null);

  const policies = useQuery({ queryKey: ['policies'], queryFn: async () => (await api.get<PunchPolicy[]>('/punch-policies')).data });
  const save = useMutation({
    mutationFn: async () => {
      const payload = {
        name: form.name.trim(), type: form.type, duplicateWindowSec: form.duplicateWindowSec,
        maxPunchesPerDay: form.maxPunchesPerDay === '' ? null : Number(form.maxPunchesPerDay),
        incompleteHandling: form.incompleteHandling, breakDeductionMin: form.breakDeductionMin, isDefault: form.isDefault
      };
      return editing ? api.put(`/punch-policies/${editing.id}`, payload) : api.post('/punch-policies', payload);
    },
    onSuccess: () => { toast(editing ? 'Policy updated' : 'Policy created'); setOpen(false); void queryClient.invalidateQueries({ queryKey: ['policies'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const action = useMutation({
    mutationFn: async (input: { path: string; method: 'post' | 'delete' }) => input.method === 'post' ? api.post(input.path) : api.delete(input.path),
    onSuccess: () => { toast('Policy updated'); setDeleting(null); void queryClient.invalidateQueries({ queryKey: ['policies'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  function startCreate() { setEditing(null); setForm(empty); setError(''); setOpen(true); }
  function startEdit(policy: PunchPolicy) {
    setEditing(policy);
    setForm({ name: policy.name, type: policy.type, duplicateWindowSec: policy.duplicateWindowSec, maxPunchesPerDay: policy.maxPunchesPerDay?.toString() ?? '', incompleteHandling: policy.incompleteHandling, breakDeductionMin: policy.breakDeductionMin, isDefault: policy.isDefault });
    setError(''); setOpen(true);
  }

  const columns: Column<PunchPolicy>[] = [
    { key: 'name', header: 'Policy', render: (row) => <div><p className="font-medium text-ink">{row.name}</p><p className="text-xs text-slate-500">{TYPES.find((type) => type.value === row.type)?.label ?? row.type}</p></div> },
    { key: 'dup', header: 'Duplicate window', render: (row) => `${row.duplicateWindowSec}s` },
    { key: 'max', header: 'Max punches', render: (row) => row.maxPunchesPerDay ?? 'Unlimited' },
    { key: 'incomplete', header: 'Missing punch', render: (row) => row.incompleteHandling.replace('_', ' ') },
    { key: 'break', header: 'Break deduction', render: (row) => `${row.breakDeductionMin} min` },
    { key: 'default', header: 'Scope', render: (row) => row.isDefault ? <StatusBadge status="active" label="Default" /> : <span className="text-xs text-slate-500">Optional</span> },
    { key: 'actions', header: '', align: 'right', render: (row) => canManage ? (
      <div className="flex justify-end gap-2">
        <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>
        {!row.isDefault && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => action.mutate({ path: `/punch-policies/${row.id}/set-default`, method: 'post' })}>Set default</Button>}
        <Button variant="ghost" className="px-2.5 py-1.5 text-xs text-rose-700" onClick={() => setDeleting(row)}>Delete</Button>
      </div>
    ) : null }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Punch policies" description="Policies decide how raw punches become work pairs. Assignment order: employee → department → global default."
        actions={canManage ? <Button onClick={startCreate}><Plus size={16} />New policy</Button> : undefined} />
      <Card className="p-4 text-xs text-slate-600">
        <p className="font-semibold text-slate-700">How the current rules affect results</p>
        <ul className="mt-2 grid gap-1 sm:grid-cols-3">
          {TYPES.map((type) => <li key={type.value}><b>{type.label}:</b> {type.hint}</li>)}
        </ul>
        <p className="mt-2">Duplicate window drops repeated reads of the same badge. Missing-punch handling either marks the day incomplete, treats it as absent, or closes the pair at shift end. Break deduction is removed from worked minutes when no break pair was detected.</p>
      </Card>
      <DataTable columns={columns} rows={policies.data ?? []} rowKey={(row) => row.id} loading={policies.isLoading} minWidth={900}
        error={policies.isError ? getErrorMessage(policies.error) : null} onRetry={() => void policies.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No punch policies. Run the setup configuration or create one.</Card>} />

      <Modal open={open} onClose={() => setOpen(false)} title={editing ? 'Edit punch policy' : 'New punch policy'} wide>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
          <FormGrid>
            <Input label="Policy name" required maxLength={100} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
            <Select label="Policy type" value={form.type} onChange={(event) => setForm({ ...form, type: event.target.value })}>
              {TYPES.map((type) => <option key={type.value} value={type.value}>{type.label}</option>)}
            </Select>
          </FormGrid>
          <FormGrid columns={3}>
            <Input label="Duplicate window (sec)" type="number" min={0} max={3600} value={form.duplicateWindowSec} onChange={(event) => setForm({ ...form, duplicateWindowSec: Number(event.target.value) })} />
            <Input label="Max punches per day" type="number" min={1} max={100} hint="Blank = unlimited" value={form.maxPunchesPerDay} onChange={(event) => setForm({ ...form, maxPunchesPerDay: event.target.value })} />
            <Input label="Break deduction (min)" type="number" min={0} max={1440} value={form.breakDeductionMin} onChange={(event) => setForm({ ...form, breakDeductionMin: Number(event.target.value) })} />
          </FormGrid>
          <Select label="Missing punch handling" value={form.incompleteHandling} onChange={(event) => setForm({ ...form, incompleteHandling: event.target.value })}>
            <option value="mark_incomplete">Mark day incomplete</option>
            <option value="use_shift_end">Close missing punch at shift boundary</option>
            <option value="treat_absent">Treat as absent</option>
          </Select>
          <Checkbox label="Make this the global default policy" checked={form.isDefault} onChange={(value) => setForm({ ...form, isDefault: value })} />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.name.trim()}>{editing ? 'Save changes' : 'Create policy'}</Button></div>
        </form>
      </Modal>
      <ConfirmDialog open={Boolean(deleting)} title="Delete punch policy" requireReason={false} confirmLabel="Delete"
        description={`Delete ${deleting?.name ?? ''}? Employees and departments using it fall back to the global default.`}
        busy={action.isPending} onCancel={() => setDeleting(null)} onConfirm={() => deleting && action.mutate({ path: `/punch-policies/${deleting.id}`, method: 'delete' })} />
    </div>
  );
}
