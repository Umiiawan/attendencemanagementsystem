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
import { Select, Checkbox } from '../../components/ui/forms';
import { ConfirmDialog } from '../../components/ui/ConfirmDialog';
import { DataTable, Pagination, Toolbar, type Column } from '../../components/ui/DataTable';
import type { Department, Page, PunchPolicy } from '../../lib/types';

export function DepartmentsPage() {
  const hasPermission = useAuthStore((state) => state.hasPermission);
  const canCreate = hasPermission('departments.create');
  const canEdit = hasPermission('departments.edit');
  const canDelete = hasPermission('departments.delete');
  const toast = useToast();
  const queryClient = useQueryClient();
  const [search, setSearch] = useState('');
  const [active, setActive] = useState('');
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState<Department | null>(null);
  const [open, setOpen] = useState(false);
  const [form, setForm] = useState({ name: '', defaultPunchPolicyId: '', isActive: true });
  const [deleting, setDeleting] = useState<Department | null>(null);
  const [error, setError] = useState('');

  const departments = useQuery({
    queryKey: ['departments', page, search, active],
    queryFn: async () => (await api.get<Page<Department>>('/departments', { params: { page, pageSize: 15, search: search || undefined, active: active === '' ? undefined : active === 'true' } })).data
  });
  const policies = useQuery({ queryKey: ['policies', 'options'], queryFn: async () => (await api.get<PunchPolicy[]>('/punch-policies')).data });

  const save = useMutation({
    mutationFn: async () => {
      const payload = { name: form.name.trim(), defaultPunchPolicyId: form.defaultPunchPolicyId || null, isActive: form.isActive };
      return editing ? api.put(`/departments/${editing.id}`, payload) : api.post('/departments', payload);
    },
    onSuccess: () => { toast(editing ? 'Department updated' : 'Department created'); setOpen(false); void queryClient.invalidateQueries({ queryKey: ['departments'] }); },
    onError: (mutationError) => setError(getErrorMessage(mutationError))
  });
  const action = useMutation({
    mutationFn: async (input: { path: string; method: 'post' | 'delete' }) => input.method === 'post' ? api.post(input.path) : api.delete(input.path),
    onSuccess: () => { toast('Department updated'); setDeleting(null); void queryClient.invalidateQueries({ queryKey: ['departments'] }); },
    onError: (mutationError) => toast(getErrorMessage(mutationError), 'error')
  });

  function startCreate() { setEditing(null); setForm({ name: '', defaultPunchPolicyId: '', isActive: true }); setError(''); setOpen(true); }
  function startEdit(department: Department) { setEditing(department); setForm({ name: department.name, defaultPunchPolicyId: department.defaultPunchPolicyId ?? '', isActive: department.isActive }); setError(''); setOpen(true); }

  const columns: Column<Department>[] = [
    { key: 'name', header: 'Department', render: (row) => <div><p className="font-medium text-ink">{row.name}</p><p className="text-xs text-slate-500">{row.employeeCount} employees</p></div> },
    { key: 'policy', header: 'Default punch policy', render: (row) => policies.data?.find((policy) => policy.id === row.defaultPunchPolicyId)?.name ?? 'Global default' },
    { key: 'state', header: 'Status', render: (row) => <StatusBadge status={row.isActive ? 'active' : 'disabled'} /> },
    { key: 'actions', header: '', align: 'right', render: (row) => (canEdit || canDelete) ? (
      <div className="flex justify-end gap-2">
        {canEdit && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => startEdit(row)}>Edit</Button>}
        {canEdit && <Button variant="secondary" className="px-2.5 py-1.5 text-xs" onClick={() => action.mutate({ path: `/departments/${row.id}/${row.isActive ? 'deactivate' : 'activate'}`, method: 'post' })}>{row.isActive ? 'Deactivate' : 'Activate'}</Button>}
        {canDelete && <Button variant="ghost" className="px-2.5 py-1.5 text-xs text-rose-700" onClick={() => setDeleting(row)}>Delete</Button>}
      </div>
    ) : <span className="text-xs text-slate-400">Read only</span> }
  ];

  return (
    <div className="space-y-5">
      <PageHeader title="Departments" description="Group employees for policy and reporting. Departments can hold a default punch policy."
        actions={canCreate ? <Button onClick={startCreate}><Plus size={16} />New department</Button> : undefined} />
      <Toolbar>
        <div className="min-w-56 flex-1"><Input label="Search" value={search} onChange={(event) => { setSearch(event.target.value); setPage(1); }} placeholder="Department name" /></div>
        <div className="min-w-36"><Select label="Status" value={active} onChange={(event) => { setActive(event.target.value); setPage(1); }}>
          <option value="">All</option><option value="true">Active</option><option value="false">Inactive</option>
        </Select></div>
      </Toolbar>
      <DataTable columns={columns} rows={departments.data?.items ?? []} rowKey={(row) => row.id} loading={departments.isLoading}
        error={departments.isError ? getErrorMessage(departments.error) : null} onRetry={() => void departments.refetch()}
        empty={<Card className="p-10 text-center text-sm text-slate-500">No departments yet. Create one to group employees.</Card>} />
      {departments.data && <Pagination page={page} pageSize={15} total={departments.data.total} onPage={setPage} />}

      <Modal open={open} onClose={() => setOpen(false)} title={editing ? 'Edit department' : 'New department'}>
        <form className="space-y-4" onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
          <Input label="Name" required maxLength={100} value={form.name} onChange={(event) => setForm({ ...form, name: event.target.value })} />
          <Select label="Default punch policy" value={form.defaultPunchPolicyId} onChange={(event) => setForm({ ...form, defaultPunchPolicyId: event.target.value })}>
            <option value="">Use global default</option>
            {(policies.data ?? []).map((policy) => <option key={policy.id} value={policy.id}>{policy.name} ({policy.type.replace('_', ' ')})</option>)}
          </Select>
          <Checkbox label="Active" checked={form.isActive} onChange={(value) => setForm({ ...form, isActive: value })} />
          {error && <p role="alert" className="text-sm text-rose-700">{error}</p>}
          <div className="flex justify-end gap-2"><Button type="button" variant="secondary" onClick={() => setOpen(false)}>Cancel</Button>
            <Button type="submit" loading={save.isPending} disabled={!form.name.trim()}>{editing ? 'Save changes' : 'Create department'}</Button></div>
        </form>
      </Modal>
      <ConfirmDialog open={Boolean(deleting)} title="Delete department" requireReason={false} confirmLabel="Delete"
        description={`Delete ${deleting?.name ?? ''}? Deletion is refused if employees are still assigned; deactivate instead.`}
        busy={action.isPending} onCancel={() => setDeleting(null)} onConfirm={() => deleting && action.mutate({ path: `/departments/${deleting.id}`, method: 'delete' })} />
    </div>
  );
}
